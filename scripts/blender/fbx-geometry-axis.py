"""Decode an FBX's raw vertex array and report which axis the geometry is actually tall along.

THE DISTINCTION THAT MATTERS. A file's declared UpAxis and the actual layout of its vertex data are two
separate things, and they must agree:

  * UpAxis=1 (Y) + geometry tall along Y  -> consistent, Unity reads it upright
  * UpAxis=2 (Z) + geometry tall along Z  -> consistent, Unity rotates it upright on import
  * geometry tall along Y but declared Z-up (or the reverse) -> Unity applies a rotation the data did not
    need, and the model arrives ROTATED - on its back, or upside down

Blender cannot tell us this by re-importing, because its FBX importer applies its own Y-up -> Z-up
conversion, which makes every file look upright on the way back in. That is the trap that let an
upside-down export ship. So this decodes the file directly: it walks the binary node tree, finds the
Geometry node's Vertices array (a compressed 'd' array of x,y,z triples) and reports the bounds.

Usage: python fbx-geometry-axis.py <file.fbx> [more.fbx ...]
"""
import os
import struct
import sys
import zlib

AXIS = ("X", "Y", "Z")


class Reader:
    def __init__(self, data):
        self.d = data

    def prop(self, pos):
        code = chr(self.d[pos])
        pos += 1
        if code == "Y":
            return struct.unpack_from("<h", self.d, pos)[0], pos + 2
        if code == "C":
            return self.d[pos], pos + 1
        if code == "I":
            return struct.unpack_from("<i", self.d, pos)[0], pos + 4
        if code == "F":
            return struct.unpack_from("<f", self.d, pos)[0], pos + 4
        if code == "D":
            return struct.unpack_from("<d", self.d, pos)[0], pos + 8
        if code == "L":
            return struct.unpack_from("<q", self.d, pos)[0], pos + 8
        if code in "fdlib":
            alen, enc, clen = struct.unpack_from("<III", self.d, pos)
            pos += 12
            payload = self.d[pos:pos + clen]
            pos += clen
            if enc == 1:
                try:
                    payload = zlib.decompress(payload)
                except Exception:  # noqa: BLE001
                    return None, pos
            fmt = {"f": "<%df", "d": "<%dd", "l": "<%dq", "i": "<%di", "b": "<%db"}[code]
            try:
                vals = struct.unpack_from(fmt % alen, payload, 0)
            except struct.error:
                return None, pos
            return vals, pos
        if code in "SR":
            slen = struct.unpack_from("<I", self.d, pos)[0]
            pos += 4
            raw = self.d[pos:pos + slen]
            pos += slen
            return (raw.decode("utf-8", "replace") if code == "S" else None), pos
        raise ValueError("bad property code %r" % code)


def collect_vertices(path):
    """Return (verts, upaxis, unitscalefactor) from the first Geometry/Mesh node found."""
    with open(path, "rb") as fh:
        data = fh.read()
    if not data.startswith(b"Kaydara FBX Binary"):
        return None, None, None
    r = Reader(data)
    found = {"verts": None, "up": None, "unit": None}

    def walk(pos, end, in_geometry, depth=0):
        while pos < end:
            if pos + 13 > len(data):
                return end
            end_offset, num_props, prop_len = struct.unpack_from("<III", data, pos)
            if end_offset == 0:
                return pos + 13
            name_len = data[pos + 12]
            name = data[pos + 13:pos + 13 + name_len].decode("utf-8", "replace")
            p = pos + 13 + name_len
            props = []
            for _ in range(num_props):
                try:
                    v, p = r.prop(p)
                except Exception:  # noqa: BLE001
                    break
                props.append(v)

            if name == "P" and len(props) >= 5 and props[0] in ("UpAxis", "UnitScaleFactor"):
                found["up" if props[0] == "UpAxis" else "unit"] = props[4]

            geo = in_geometry or name == "Geometry"
            if name == "Vertices" and props and isinstance(props[0], tuple):
                if found["verts"] is None:
                    found["verts"] = props[0]

            if end_offset > p:
                walk(p, end_offset, geo, depth + 1)
            pos = end_offset
        return pos

    walk(27, len(data), False)
    return found["verts"], found["up"], found["unit"]


def main():
    for path in sys.argv[1:]:
        if not os.path.isfile(path):
            print("MISSING  %s" % path)
            continue
        verts, up, unit = collect_vertices(path)
        print("=== %s" % os.path.basename(path))
        if verts is None:
            print("    no vertex array found")
            continue
        xs = verts[0::3]
        ys = verts[1::3]
        zs = verts[2::3]
        spans = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
        tall = AXIS[spans.index(max(spans))]
        print("    vertices=%d   spans X=%.3f Y=%.3f Z=%.3f   TALL ALONG %s"
              % (len(xs), spans[0], spans[1], spans[2], tall))
        print("    raw ranges: X %.3f..%.3f  Y %.3f..%.3f  Z %.3f..%.3f"
              % (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)))
        print("    declared UpAxis=%s (%s)   UnitScaleFactor=%s"
              % (up, {0: "X", 1: "Y", 2: "Z"}.get(up, "?"), unit))
        # The verdict, which is the whole point of this script.
        if up == 1 and tall == "Y":
            print("    -> CONSISTENT: Y-up declared, Y-up geometry. Unity reads it upright.")
        elif up == 2 and tall == "Z":
            print("    -> CONSISTENT: Z-up declared, Z-up geometry. Unity rotates it upright on import.")
        elif up == 1 and tall == "Z":
            print("    -> MISMATCH: declared Y-up but the geometry is Z-up. Unity will NOT correct it "
                  "-> the model arrives lying down / rotated.")
        elif up == 2 and tall == "Y":
            print("    -> MISMATCH: declared Z-up but the geometry is Y-up. Unity applies an extra "
                  "rotation -> the model arrives ROTATED (this is the upside-down case).")
        else:
            print("    -> undetermined (UpAxis=%s tall=%s)" % (up, tall))


main()
