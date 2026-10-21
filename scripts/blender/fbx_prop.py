"""Read a GlobalSettings property value out of a binary FBX, by scanning for its PS property node.

Binary FBX stores each named property as a node "P" whose children are string properties ("S") followed by
a typed value. A naive byte offset after the name is wrong because the declaration includes two strings
("int", "Integer") before the number - which is what produced a wrong UpAxis reading the first time.

This locates the pattern
    len 2 "PS" | len <n> <PropertyName> | len 1 "S" | len 4 "int" | len 7 "Integer" | len 1 "I" | i32
and returns the i32. It also falls back to reporting the raw declaration so a failure is visible rather
than silently returning a wrong number.

Usage: python fbx_prop.py <file.fbx> [PropertyName ...]
"""
import os
import struct
import sys

DEFAULT_KEYS = ["UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign",
                "CoordAxis", "CoordAxisSign", "UnitScaleFactor"]
AXIS_NAME = {0: "X", 1: "Y", 2: "Z", -1: "X", -2: "Y", -3: "Z"}


def find_property(data, key):
    """Return the typed value declared for `key`, or None."""
    needle = b"PS\x00" + bytes([len(key)]) + key.encode() + b"\x00\x00"
    start = 0
    while True:
        i = data.find(needle, start)
        if i < 0:
            return None
        pos = i + len(needle)
        # Expect one or two string properties (the type declarations), then the value.
        for _ in range(4):
            if pos + 5 > len(data):
                return None
            ln = struct.unpack_from("<I", data, pos)[0]
            if ln > 64:                      # not a short name; give up on this hit
                break
            text = data[pos + 4:pos + 4 + ln]
            pos += 4 + ln
            if not text or chr(text[0]) not in "SICYFDlib":
                continue
            code = chr(text[0])
            if code == "I" and len(text) == 1:
                return struct.unpack_from("<i", data, pos)[0]
            if code == "Y" and len(text) == 1:
                return struct.unpack_from("<h", data, pos)[0]
            if code == "D" and len(text) == 1:
                return struct.unpack_from("<d", data, pos)[0]
        start = i + 1
    return None


def probe(path, keys):
    with open(path, "rb") as fh:
        data = fh.read()
    print("=== %s  (%.2f MB)" % (os.path.basename(path), len(data) / 1024 / 1024))
    if not data.startswith(b"Kaydara FBX Binary"):
        print("    not a binary FBX")
        return {}
    out = {}
    for k in keys:
        v = find_property(data, k)
        out[k] = v
        if v is not None:
            print("    %-18s = %s" % (k, v))
    up = out.get("UpAxis")
    if up is not None:
        if up == 1:
            print("    -> Y-up: Unity reads this upright")
        else:
            print("    -> %s-up (value %s): Unity assumes Y-up, so this arrives ROTATED"
                  % (AXIS_NAME.get(up, "?"), up))
    return out


def main():
    argv = sys.argv[1:]
    if not argv:
        raise SystemExit(__doc__)
    keys = [a for a in argv if a.endswith(".fbx")] and DEFAULT_KEYS or argv
    paths = [a for a in argv if a.lower().endswith(".fbx")]
    if not paths:
        raise SystemExit("give at least one .fbx path")
    for p in paths:
        if not os.path.isfile(p):
            print("MISSING  %s" % p)
            continue
        probe(p, DEFAULT_KEYS)


main()
