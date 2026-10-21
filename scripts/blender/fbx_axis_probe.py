"""Determine the correct axis convention for the export by testing against the known-good original.

The problem: my exported FBX reads in Blender as (1.58, 0.289, 1.70) - height on Z - while the original
asset reads as (0.867, 1.713, 0.378) - height on Y. Same character, different orientation. Unity
interprets an FBX as Y-up, so only the original is guaranteed to arrive upright.

Blender's own importer hides this, because it applies its own Y-up -> Z-up conversion on the way in. So
"it looks right when I re-import it into Blender" proves nothing about what Unity will do. This script
instead reads the FBX FILE directly (the ASCII FBX node transforms and the mesh vertex extents), so the
comparison is made in the file's own terms rather than through Blender's conversion.

Usage: blender -b --factory-startup --python fbx_axis_probe.py -- <file.fbx> [label]
"""
import os
import re
import struct
import sys
import zlib

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.fbx> [label]")
PATH = args[0]
LABEL = args[1] if len(args) > 1 else os.path.basename(PATH)


def log(m):
    print("[axis] %s" % m, flush=True)


def read_binary_fbx_vertices(path):
    """Pull the raw vertex array out of a binary FBX 'Vertices' property.

    Binary FBX stores geometry in a 'Geometry' node with a 'Vertices' array of doubles. Reading it
    directly gives the coordinate frame the FILE uses, with no importer conversion applied.
    """
    with open(path, "rb") as fh:
        data = fh.read()
    if not data.startswith(b"Kaydara FBX Binary"):
        return None, data

    # Walk the node tree shallowly looking for the Vertices array.
    def u32(off):
        return struct.unpack_from("<I", data, off)[0]

    def read_node(off, depth=0):
        if depth > 24 or off >= len(data) - 13:
            return None, off
        end = u32(off)
        if end == 0:
            return None, off + 13
        num_props = u32(off + 4)
        prop_len = u32(off + 8)
        pos = off + 13
        name_len = data[pos]
        name = data[pos + 1:pos + 1 + name_len].decode("utf-8", "replace")
        pos += 1 + name_len
        props = []
        for _ in range(num_props):
            code = chr(data[pos])
            pos += 1
            if code == "Y":
                props.append(struct.unpack_from("<h", data, pos)[0]); pos += 2
            elif code == "C":
                props.append(data[pos]); pos += 1
            elif code == "I":
                props.append(struct.unpack_from("<i", data, pos)[0]); pos += 4
            elif code == "F":
                props.append(struct.unpack_from("<f", data, pos)[0]); pos += 4
            elif code == "D":
                props.append(struct.unpack_from("<d", data, pos)[0]); pos += 8
            elif code == "L":
                props.append(struct.unpack_from("<q", data, pos)[0]); pos += 8
            elif code in "SR":
                ln = struct.unpack_from("<I", data, pos)[0]
                pos += 4
                props.append(data[pos:pos + ln])
                pos += ln
            elif code in "fdlib":
                array_len, encoding, comp_len = struct.unpack_from("<III", data, pos)
                pos += 12
                raw = data[pos:pos + comp_len]
                pos += comp_len
                if encoding == 1:
                    raw = zlib.decompress(raw)
                fmt = {"f": "<f", "d": "<d", "l": "<q", "i": "<i", "b": "<b"}[code]
                size = struct.calcsize(fmt)
                props.append(list(struct.unpack_from("<%d%s" % (array_len, fmt[1]), raw, 0)))
            else:
                return None, end
        if name == "Vertices" and props and isinstance(props[0], list):
            return props[0], end
        child = pos
        while child < end:
            got, child = read_node(child, depth + 1)
            if got is not None:
                return got, end
        return None, end

    got, _ = read_node(0)
    return got, data


verts, raw = read_binary_fbx_vertices(PATH)
log("%s  %s" % (LABEL, PATH))
log("  file size %.2f MB  %s" % (len(raw) / 1024 / 1024,
                                 "binary FBX" if raw.startswith(b"Kaydara") else "not binary FBX"))

if not verts:
    log("  could not locate the Vertices array - skipping raw extent measurement")
else:
    n = len(verts) // 3
    xs = verts[0::3]
    ys = verts[1::3]
    zs = verts[2::3]
    ext = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
    log("  %d vertices" % n)
    log("  RAW extents (as stored in the file): X %.3f  Y %.3f  Z %.3f" % ext)
    axis = "XYZ"[ext.index(max(ext))]
    log("  longest axis = %s  ->  this is the CHARACTER HEIGHT axis" % axis)
    log("  Unity is Y-up, so the height axis should be Y to arrive upright.")
