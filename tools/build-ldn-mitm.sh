#!/bin/bash
# Builds ldn_mitm (github.com/spacemeowx2/ldn_mitm, GPL-2.0) for an Atmosphere release the official builds don't cover yet,
# into ShinyForge/Assets/Switch/ldn_mitm/<atmosphere version>/ (exefs.nsp + toolbox.json, and its on/off switch: the
# ldnmitm_config overlay and Homebrew Menu app, which talk to that same build).
#
# Run in WSL with devkitPro's switch-dev and switch-libjpeg-turbo installed:
#   bash tools/build-ldn-mitm.sh 1.12.2 75c688910baf76c0f5e62a3a7fe90bc0dc7f70a1 b156b4774fb2df7b93402169509266da7547fc4c
#   args: <atmosphere version> <Atmosphere-libs commit of that release> <libnx commit it needs> [repo] [branch] [out name]
#   e.g. Lusamine's SysBot.NET build (older ldn_mitm base, made for sys-botbase in Sword/Shield):
#   bash tools/build-ldn-mitm.sh 1.12.3 6a7cd000308f1db6598363505531c480d179b184 b156b4774fb2df7b93402169509266da7547fc4c \
#        https://github.com/Lusamine/ldn_mitm.git for_sbnet 1.12.3-sbnet
#
# Two changes to ldn_mitm 1.25.1: Atmosphere-libs moved to the given commit, and the system HID service (0100000000000013)
# is never mitm'd - doing so crashes HOS 22.5.0 and newer (0x10801). The libnx it needs is built and staged under the work
# folder only; the system libnx is left alone.
set -euo pipefail
AMS="$1"; LIBS="$2"; NX="$3"; REPO="${4:-https://github.com/spacemeowx2/ldn_mitm.git}"; BRANCH="${5:-master}"
OUT="$(cd "$(dirname "$0")/.." && pwd)/ShinyForge/Assets/Switch/ldn_mitm/${6:-$AMS}"
WORK="$HOME/ldnbuild"
export DEVKITPRO=/opt/devkitpro

rm -rf "$WORK"; mkdir -p "$WORK"; cd "$WORK"
git clone -q -b "$BRANCH" "$REPO" ldn_mitm
git init -q libnx
(cd libnx && git remote add origin https://github.com/switchbrew/libnx.git && git fetch -q --depth 1 origin "$NX" && git checkout -q FETCH_HEAD)
make -C libnx/nx -j8 > libnx.log
make -C libnx/nx install DESTDIR="$WORK/stage" > /dev/null
export LIBNX="$WORK/stage/opt/devkitpro/libnx"

cd ldn_mitm
git submodule update --init --recursive -q
(cd Atmosphere-libs && git fetch -q origin "$LIBS" && git checkout -q "$LIBS")
python3 - <<'EOF'
p = "ldn_mitm/source/ldnmitm_service.hpp"
s = open(p).read()
import re
m = re.search(r"client_info\.process_id, client_info\.program_id\);\n(\s*)return true;", s)
assert m, "ldn_mitm source changed - check the patch"
old = m.group(0)
new = """client_info.process_id, client_info.program_id);
                /* Leave the system HID service (0100000000000013) alone: mitming it crashes HOS 22.5.0+ (0x10801). */
                if (client_info.program_id.value == 0x0100000000000013ULL) {
                    return false;
                }
                return true;"""
open(p, "w").write(s.replace(old, new))
EOF
make -j8 > "$WORK/build.log" 2>&1 || { tail -20 "$WORK/build.log"; exit 1; }

mkdir -p "$OUT"
cp out/sd/atmosphere/contents/4200000000000010/exefs.nsp out/sd/atmosphere/contents/4200000000000010/toolbox.json "$OUT/"
cp out/sd/switch/.overlays/ldnmitm_config.ovl out/sd/switch/ldnmitm_config/ldnmitm_config.nro "$OUT/"
sha256sum "$OUT/exefs.nsp"
