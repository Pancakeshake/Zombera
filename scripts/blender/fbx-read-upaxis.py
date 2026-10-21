"""Read GlobalSettings (UpAxis etc.) from a binary FBX, with a reader that matches the real layout.

WHY A REWRITE. The existing `fbx_upaxis.py` reports "GlobalSettings properties not found" on EVERY file
tested here - the original Nurse asset, the exported retopo, a third-party character and a kit weapon -
which means its node walk does not match how Blender 5.1 writes FBX, not that the files lack the data. A
parser that fails on the known-good reference cannot be used to judge the suspect file.

Binary FBX 7.x layout this implements:

    header      "Kaydara FBX Binary  \\x00" + 2 bytes + uint32 version
    node        uint32 endOffset | uint32 numProperties | uint32 propertyListLen | uint8 nameLen
                name[nameLen] | properties | [nested nodes if endOffset > 0] | 13-byte null terminator
    list ends   a 13-byte null record (endOffset == 0)
    properties  'Y' int16, 'C' uint8, 'I' int32, 'F' float32, 'D' float64, 'L' int64,
                'f'/'d'/'l'/'i'/'b' arrays (uint32 len, uint32 encoding, uint32 compLen, payload)
                'S' string (uint32 len, bytes), 'R' raw (uint32 len, bytes)

The value we want is a property of the "P" node whose first property is the setting NAME, e.g.
    P: "UpAxis", "int", "Integer", "", 1

Usage: python fbx-read-upaxis.py <file.fbx> [more.fbx ...]
"""
import os
import struct
import sys
import zlib

WANTED = ("UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign", "CoordAxis", "CoordAxisSign",
          "UnitScaleFactor", "OriginalUnitScaleFactor")
AXIS_NAME = {0: "X", 1: "Y", 2: "Z"}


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
            pos += clen
            return "<array %d>" % alen, pos
        if code in "SR":
            slen = struct.unpack_from("<I", self.d, pos)[0]
            pos += 4
            raw = self.d[pos:pos + slen]
            pos += slen
            if code == "S":
                return raw.decode("utf-8", "replace"), pos
            return "<raw %d>" % slen, pos
        raise ValueError("unknown property code %r at %d" % (code, pos - 1))


def walk(r, pos, end, found, depth=0):
    while pos < end:
        if pos + 13 > len(r.d):
            return end
        end_offset, num_props, prop_len = struct.unpack_from("<III", r.d, pos)
        if end_offset == 0:                      # null record: end of this list
            return pos + 13
        name_len = r.d[pos + 12]
        name = r.d[pos + 13:pos + 13 + name_len].decode("utf-8", "replace")
        p = pos + 13 + name_len

        props = []
        for _ in range(num_props):
            try:
                val, p = r.prop(p)
            except Exception:  # noqa: BLE001
                val = None
                break
            props.append(val)

        if name == "P" and props and props[0] in WANTED:
            # properties are (name, type, subtype, flags, value)
            if len(props) >= 5:
                found[props[0]] = props[4]

        # children live between p and end_offset
        if end_offset > p:
            walk(r, p, end_offset, found, depth + 1)
        pos = end_offset
    return pos


def probe(path):
    with open(path, "rb") as fh:
        data = fh.read()
    if not data.startswith(b"Kaydara FBX Binary"):
        return None, None
    version = struct.unpack_from("<I", data, 23)[0]
    found = {}
    try:
        walk(Reader(data), 27, len(data), found)
    except Exception as exc:  # noqa: BLE001
        return version, {"__error__": str(exc), **found}
    return version, found


def main():
    for path in sys.argv[1:]:
        if not os.path.isfile(path):
            print("MISSING  %s" % path)
            continue
        version, found = probe(path)
        print("=== %s  (%.2f MB)" % (os.path.basename(path), os.path.getsize(path) / 1024 / 1024))
        if found is None:
            print("    not a binary FBX")
            continue
        if "__error__" in found:
            print("    parse error: %s" % found["__error__"])
        if not found:
            print("    GlobalSettings still not found (version %s)" % version)
            continue
        up = found.get("UpAxis")
        print("    FBX version %s" % version)
        print("    UpAxis=%s (%s)   FrontAxis=%s   CoordAxis=%s   UnitScaleFactor=%s"
              % (up, AXIS_NAME.get(up, "?"), found.get("FrontAxis"),
                 found.get("CoordAxis"), found.get("UnitScaleFactor")))
        if up == 1:
            print("    -> Y-up: Unity reads this UPRIGHT with no rotation")
        elif up == 2:
            print("    -> Z-up: Unity assumes Y-up, so this arrives ROTATED (on its back / upside down)")
        else:
            print("    -> UpAxis missing or unknown")


main()
