"""Read the FBX GlobalSettings UpAxis from the file itself, because that is what Unity obeys.

WHY THIS EXISTS. Blender's FBX importer hides axis differences: it applies its own Y-up -> Z-up conversion
on the way in, so re-importing an exported file always looks upright regardless of what the file declares.
Measured: the original Nurse asset and a default Blender export both re-import with the character upright,
yet they disagree in the file -

    Nurse_Zombie.fbx   UpAxis = 1  (Y-up)   <- what Unity assumes
    Blender export     UpAxis = 2  (Z-up)   <- would arrive lying on its back

`axis_up` / `axis_forward` on the exporter do not change that byte; they rotate the geometry within
whatever convention is declared. So the only way to know what a file says is to read it.

This walks the binary FBX node tree properly (length-prefixed names, typed properties) instead of scanning
for a byte offset, which is what produced a wrong answer the first time.

Usage: python fbx_upaxis.py <file.fbx> [more.fbx ...]
"""
import os
import struct
import sys

AXIS_NAME = {0: "X", 1: "Y", 2: "Z"}


def read_property(data, pos):
    """Return (value, new_pos) for one FBX property."""
    code = chr(data[pos])
    pos += 1
    if code == "Y":
        return struct.unpack_from("<h", data, pos)[0], pos + 2
    if code == "C":
        return data[pos], pos + 1
    if code == "I":
        return struct.unpack_from("<i", data, pos)[0], pos + 4
    if code == "F":
        return struct.unpack_from("<f", data, pos)[0], pos + 4
    if code == "D":
        return struct.unpack_from("<d", data, pos)[0], pos + 8
    if code == "L":
        return struct.unpack_from("<q", data, pos)[0], pos + 8
    if code in "SR":
        ln = struct.unpack_from("<I", data, pos)[0]
        pos += 4
        return data[pos:pos + ln], pos + ln
    if code in "fdlib":
        array_len, encoding, comp_len = struct.unpack_from("<III", data, pos)
        pos += 12
        raw = data[pos:pos + comp_len]
        return ("<array %d>" % array_len), pos + comp_len
    raise ValueError("unknown property code %r at %d" % (code, pos - 1))


def walk(data, off, end, depth, found):
    """Depth-first walk, collecting PS properties under GlobalSettings."""
    # Node header: EndOffset(4) NumProperties(4) PropertyListLen(4) NameLen(1) Name
    if off >= end - 13:
        return
    node_end = struct.unpack_from("<I", data, off)[0]
    if node_end == 0 or node_end > len(data):
        return
    num_props = struct.unpack_from("<I", data, off + 4)[0]
    pos = off + 13
    name_len = data[pos]
    name = data[pos + 1:pos + 1 + name_len].decode("utf-8", "replace")
    pos += 1 + name_len

    props = []
    for _ in range(num_props):
        try:
            val, pos = read_property(data, pos)
        except Exception:  # noqa: BLE001
            return
        props.append(val)

    if name == "P" and len(props) >= 5 and props[0] in (
            "UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign",
            "CoordAxis", "CoordAxisSign", "UnitScaleFactor"):
        found[props[0]] = props[4]

    child = pos
    while child < node_end:
        before = child
        walk(data, child, node_end, depth + 1, found)
        # advance to the next sibling
        nxt = struct.unpack_from("<I", data, child)[0]
        if nxt <= before:
            break
        child = nxt


def probe(path):
    with open(path, "rb") as fh:
        data = fh.read()
    if not data.startswith(b"Kaydara FBX Binary"):
        return None
    found = {}
    walk(data, 0, len(data), 0, found)
    return found


def main():
    for path in sys.argv[1:]:
        if not os.path.isfile(path):
            print("MISSING  %s" % path)
            continue
        found = probe(path)
        print("=== %s  (%.2f MB)" % (os.path.basename(path), os.path.getsize(path) / 1024 / 1024))
        if found is None:
            print("    not a binary FBX")
            continue
        if not found:
            print("    GlobalSettings properties not found")
            continue
        up = found.get("UpAxis")
        sign = found.get("UpAxisSign", 1)
        unit = found.get("UnitScaleFactor")
        line = "    UpAxis=%s (%s)  sign=%s" % (
            up, AXIS_NAME.get(up, "?"), sign)
        if unit is not None:
            line += "   UnitScaleFactor=%s (cm per unit)" % unit
        print(line)
        verdict = ("Y-up - Unity reads this upright" if up == 1
                   else "%s-up - Unity assumes Y-up, so this arrives ROTATED"
                        % AXIS_NAME.get(up, "?"))
        print("    -> %s" % verdict)


main()
