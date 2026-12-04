#!/usr/bin/env python3
"""Sets a CXI's title id after makerom (which always ends a Base title's id in 01).

Luma3DS's pm panics (an "undefined instruction" crash in pm) when it is asked to launch a 0004013x sysmodule whose
title id doesn't end in the NATIVE_FIRM core version, 02. makerom ignores TitleInfo/Variation for Base titles, so the
id is rewritten here: the NCCH partition/program id, every copy in the exheader (ACI, access descriptor, jump id), then
the exheader SHA-256 in the NCCH header. Signatures aren't checked on Luma, so nothing else needs to change.

Usage: set_title_id.py file.cxi 000401300F5F0102
"""
import hashlib, struct, sys

path, new_hex = sys.argv[1], sys.argv[2]
new = int(new_hex, 16)
d = bytearray(open(path, "rb").read())
assert d[0x100:0x104] == b"NCCH", "not an NCCH"
old = struct.unpack_from("<Q", d, 0x118)[0]
if old != new:
    exh_size = struct.unpack_from("<I", d, 0x180)[0]          # hashed exheader size (0x400)
    old_b, new_b = struct.pack("<Q", old), struct.pack("<Q", new)
    struct.pack_into("<Q", d, 0x108, new)                      # partition id
    struct.pack_into("<Q", d, 0x118, new)                      # program id
    exh = d[0x200:0xA00]                                       # full exheader + access descriptor
    count = exh.count(old_b)
    exh = exh.replace(old_b, new_b)
    d[0x200:0xA00] = exh
    d[0x160:0x180] = hashlib.sha256(d[0x200:0x200 + exh_size]).digest()
    open(path, "wb").write(d)
    print(f"title id {old:016X} -> {new:016X} ({count} copies in the exheader)")
else:
    print(f"title id already {new:016X}")
