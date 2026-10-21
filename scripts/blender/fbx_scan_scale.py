"""Find where a x100 scale is written into an exported FBX, by scanning for scale-like double values.

Unity reported the placed model at localScale (100,100,100) on both the Armature and the mesh node, yet
Blender's own view of the same rig is metres with identity transforms. Rather than keep theorising, this
scans the file for the tell-tale numbers.

In binary FBX a numeric property is stored as: <nodeTypeByte> <arrayLen> <encoding> <compressedLen>
<data>, and array data is usually zlib-compressed. Both the raw bytes and the decompressed arrays are
checked for 100.0 / 0.01 / 1.0 doubles, and every node-name occurrence is reported with its context.

Usage: python fbx_scan_scale.py <file.fbx>
"""
import os
import struct
import sys
import zlib

TARGETS = {
    "100.0 (x100)": struct.pack("<d", 100.0),
    "0.01  (/100)": struct.pack("<d", 0.01),
    "1.0   (unit)": struct.pack("<d", 1.0),
}
FLOATS = {
    "100.0f": struct.pack("<f", 100.0),
    "0.01f": struct.pack("<f", 0.01),
}

NAMES = [b"Armature", b"Nurse", b"Lcl Scaling", b"Lcl Translation", b"GeometricScaling",
         b"InheritType", b"UnitScaleFactor", b"GlobalSettings", b"Model", b"Limits"]


def scan(path):
    data = open(path, "rb").read()
    print("=== %s  (%.2f MB)" % (os.path.basename(path), len(data) / 1024 / 1024))

    for label, pat in TARGETS.items():
        n, offs = 0, []
        start = 0
        while True:
            i = data.find(pat, start)
            if i < 0:
                break
            n += 1
            if len(offs) < 6:
                offs.append(i)
            start = i + 1
        print("    doubles %-14s count=%-4d at %s" % (label, n, offs))

    for label, pat in FLOATS.items():
        n = data.count(pat)
        print("    floats  %-14s count=%d" % (label, n))

    print("    --- node/property names ---")
    for name in NAMES:
        i = data.find(name)
        if i < 0:
            print("      %-18s not found" % name.decode())
            continue
        seg = data[max(0, i - 8):i + 48]
        print("      %-18s at %-8d %s" % (name.decode(), i,
              " ".join("%02x" % c for c in seg)))

    # Look inside the compressed arrays too - Blender writes doubles as a compressed "d" array.
    print("    --- decompressed arrays containing 100.0 ---")
    found = 0
    for i in range(len(data) - 12):
        if data[i:i + 1] not in (b"d", b"f"):
            continue
        array_len, encoding, comp_len = struct.unpack_from("<III", data, i + 1)
        if array_len == 0 or array_len > 2_000_000 or comp_len == 0 or comp_len > len(data) - i - 13:
            continue
        if encoding != 1:
            continue
        try:
            raw = zlib.decompress(data[i + 13:i + 13 + comp_len])
        except Exception:  # noqa: BLE001
            continue
        if len(raw) < array_len * 8:
            continue
        vals = struct.unpack_from("<%dd" % array_len, raw, 0)
        hits = [v for v in vals if abs(abs(v) - 100.0) < 1e-6 or abs(abs(v) - 0.01) < 1e-9]
        if hits:
            found += 1
            print("      array at %-8d len=%-5d hits=%s" % (i, array_len, hits[:6]))
            if found > 12:
                print("      ... more suppressed")
                break
    if found == 0:
        print("      none")


scan(sys.argv[1])
