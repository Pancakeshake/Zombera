"""Locate a GlobalSettings property in a binary FBX and print the bytes, to get the layout right.

The earlier attempts assumed a byte layout for the property node and got it wrong, which produced both a
wrong UpAxis reading and then no reading at all. Rather than guess again, this dumps the literal bytes
following the property name so the real structure is visible.
"""
import os
import sys

KEYS = ["UpAxis", "UpAxisSign", "UnitScaleFactor", "CoordAxis"]

for path in [a for a in sys.argv[1:] if a.lower().endswith(".fbx")]:
    if not os.path.isfile(path):
        print("MISSING  %s" % path)
        continue
    data = open(path, "rb").read()
    print("=== %s  (%.2f MB)" % (os.path.basename(path), len(data) / 1024 / 1024))
    for key in KEYS:
        i = data.find(key.encode())
        if i < 0:
            print("    %-18s NOT FOUND" % key)
            continue
        seg = data[i:i + 40]
        print("    %-18s at %-8d hex: %s" % (key, i, " ".join("%02x" % c for c in seg)))
        print("    %-18s          txt: %s" % ("", "".join(
            chr(c) if 32 <= c < 127 else "." for c in seg)))
