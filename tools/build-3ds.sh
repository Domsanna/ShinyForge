#!/bin/bash
# Builds the ShinyForge Link 3DS sysmodule (000401300F5F0102.cxi, for /luma/sysmodules) and its launcher (ShinyForge-Link.3dsx) into Assets/ThreeDS.
# Run in WSL with devkitARM + libctru in /opt/devkitpro and makerom on PATH (or in /opt/3dsextra).
set -e
export DEVKITPRO=${DEVKITPRO:-/opt/devkitpro}
export DEVKITARM=${DEVKITARM:-$DEVKITPRO/devkitARM}
export PATH="$DEVKITARM/bin:$DEVKITPRO/tools/bin:/opt/3dsextra:$PATH"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/ShinyForge/Assets/ThreeDS"
mkdir -p "$OUT"
make -C "$ROOT/ThreeDS/sflink" clean all
make -C "$ROOT/ThreeDS/launcher" clean all
rm -f "$OUT/sflink.cia"
cp "$ROOT/ThreeDS/sflink/sflink.cxi" "$OUT/000401300F5F0102.cxi"
cp "$ROOT/ThreeDS/launcher/ShinyForge-Link.3dsx" "$OUT/ShinyForge-Link.3dsx"
ls -l "$OUT"
