"""Report the GlobalSettings unit/axis properties stored in each FBX.

Binary FBX stores a named property node as: node "P" containing string properties (the type
declarations, e.g. "int" and "Integer") followed by the typed value. Reading a fixed byte offset after the
name is wrong; this walks the declarations then reads the value.

UnitScaleFactor is centimetres per unit. A file whose geometry is metres but whose factor says 100 will be
interpreted 100x too large by a consumer that applies it - which is exactly the trap this checks for.
"""
import os
import struct
import sys


def find_prop(data, key):
    needle = b"PS\x00" + bytes([len(key)]) + key.encode() + b"\x00\x00"
    start = 0
    while True:
        i = data.find(needle, start)
        if i < 0:
            return None
        p = i + len(needle)
        for _ in range(6):
            if p + 4 > len(data):
                break
            ln = int.from_bytes(data[p:p + 4], "little")
            if ln > 64:
                break
            txt = data[p + 4:p + 4 + ln]
            p += 4 + ln
            if not txt:
                continue
            c = chr(txt[0])
            if c == "I" and len(txt) == 1:
                return int.from_bytes(data[p:p + 4], "little", signed=True)
            if c == "Y" and len(txt) == 1:
                return int.from_bytes(data[p:p + 2], "little", signed=True)
            if c == "D" and len(txt) == 1:
                return struct.unpack("<d", data[p:p + 8])[0]
            if c == "F" and len(txt) == 1:
                return struct.unpack("<f", data[p:p + 4])[0]
        start = i + 1


KEYS = ["UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign", "CoordAxis",
        "CoordAxisSign", "UnitScaleFactor", "OriginalUnitScaleFactor"]


def main():
    paths = [a for a in sys.argv[1:] if a.lower().endswith(".fbx")]
    if not paths:
        print("usage: python fbx_units.py <a.fbx> [b.fbx ...]")
        return
    for path in paths:
        if not os.path.isfile(path):
            print("MISSING  %s" % path)
            continue
        data = open(path, "rb").read()
        print("=== %s  (%.2f MB)" % (os.path.basename(path), len(data) / 1024 / 1024))
        vals = {}
        for k in KEYS:
            v = find_prop(data, k)
            vals[k] = v
            if v is not None:
                print("    %-22s = %s" % (k, v))
        unit = vals.get("UnitScaleFactor")
        if unit is not None:
            if unit == 1:
                print("    -> geometry is in METRES (factor 1)")
            elif unit == 100:
                print("    -> factor says CENTIMETRES: a consumer applying it sees 100x")
            else:
                print("    -> factor %s" % unit)


main()
