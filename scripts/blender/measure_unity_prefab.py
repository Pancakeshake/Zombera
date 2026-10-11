"""
Resolve Unity GUIDs to asset paths, then measure a prefab's mesh bounds.

WHY: Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/Wall.prefab is a
PREFAB VARIANT - it carries no geometry of its own, only overrides pointing at a
source prefab by GUID. Measuring the variant file therefore measures nothing; the
dimensions live in the mesh that the source prefab references. This walks the
chain: variant -> source prefab -> mesh -> bounds.

Reads only .meta second lines (where Unity writes the guid) so the index is built
without parsing 50k unrelated asset bodies.

    python scripts/blender/measure_unity_prefab.py <prefab> [--dump]
"""

import json
import os
import re
import struct
import sys

ASSETS = r"A:\Zombera\Assets"
PACKAGES = r"A:\Zombera\Packages"

GUID_RE = re.compile(r"^guid:\s*([0-9a-fA-F]{32})\s*$", re.MULTILINE)


def build_guid_index(roots):
    """guid -> asset path, from the .meta sidecar of every asset."""
    index = {}
    for root in roots:
        if not os.path.isdir(root):
            continue
        for dirpath, dirnames, filenames in os.walk(root):
            for fn in filenames:
                if not fn.endswith(".meta"):
                    continue
                meta = os.path.join(dirpath, fn)
                try:
                    with open(meta, "r", encoding="utf-8", errors="ignore") as fh:
                        head = fh.read(512)
                except OSError:
                    continue
                m = GUID_RE.search(head)
                if not m:
                    continue
                asset = os.path.join(dirpath, fn[:-5])
                index[m.group(1).lower()] = asset
    return index


def read_json(path):
    with open(path, "r", encoding="utf-8", errors="ignore") as fh:
        return json.load(fh)


def mesh_bounds(path):
    """
    min/max of a Unity Mesh asset's vertices.

    Vertices are stored as m_Vertices.Array.size + data[]. The stream is written
    as 12 consecutive floats (x,y,z per vertex) in the SAME data block, so it is
    parsed as an array of floats and chunked by 3 rather than by 12 - reading it
    in 12s is the classic mis-parse here and yields bounds 4x too large.
    """
    with open(path, "r", encoding="utf-8", errors="ignore") as fh:
        text = fh.read()

    lo = [1e30] * 3
    hi = [-1e30] * 3
    count = 0

    for m in re.finditer(r"m_Vertices:\s*\n\s*serializedVersion:.*?\n\s*Array:\s*\n"
                         r"(?:\s*size:\s*(\d+)\s*\n)?\s*data:\s*([0-9a-fA-F]+)",
                         text, re.DOTALL):
        blob = m.group(2)
        raw = bytes.fromhex(blob)
        floats = struct.unpack("<%df" % (len(raw) // 4), raw)
        # Unity pads this block; only whole xyz triples are vertices.
        for i in range(0, len(floats) - 2, 3):
            x, y, z = floats[i], floats[i + 1], floats[i + 2]
            if abs(x) > 1e6 or abs(y) > 1e6 or abs(z) > 1e6:
                continue
            lo = [min(lo[0], x), min(lo[1], y), min(lo[2], z)]
            hi = [max(hi[0], x), max(hi[1], y), max(hi[2], z)]
            count += 1
        break   # first m_Vertices block is the mesh's own

    return lo, hi, count


def find_guids(text):
    return sorted(set(re.findall(r"guid:\s*([0-9a-fA-F]{32})", text)))


def main():
    argv = sys.argv[1:]
    if not argv:
        print("usage: measure_unity_prefab.py <prefab> [--dump]")
        return 1
    target = argv[0]
    dump = "--dump" in argv

    index = build_guid_index([ASSETS, PACKAGES])
    print("GUID_INDEX_SIZE=%d" % len(index))

    text = open(target, "r", encoding="utf-8", errors="ignore").read()
    guids = find_guids(text)

    print("\n=== %s ===" % target)
    print("references %d distinct guids" % len(guids))

    source = None
    for g in guids:
        p = index.get(g)
        if p is None:
            print("  %s -> NOT IN INDEX" % g)
            continue
        kind = "?"
        if p.endswith(".prefab"):
            kind = "PREFAB"
        elif p.endswith(".fbx") or p.endswith(".obj") or p.endswith(".blend"):
            kind = "MESH-SRC"
        elif p.endswith(".asset"):
            kind = "ASSET"
        elif p.endswith(".mat"):
            kind = "MATERIAL"
        elif p.endswith(".cs"):
            kind = "SCRIPT"
        print("  %-8s %s -> %s" % (kind, g, os.path.relpath(p, r"A:\Zombera")))
        if kind == "PREFAB" and source is None:
            source = p
        if kind == "ASSET" and p.lower().endswith(".asset") and "mesh" not in (kind or ""):
            pass

    if source is None:
        print("\nno source prefab found - this may be a plain prefab")
        source = target

    # Walk the source prefab for its mesh reference.
    print("\n=== source prefab: %s ===" % os.path.relpath(source, r"A:\Zombera"))
    stext = open(source, "r", encoding="utf-8", errors="ignore").read()

    mesh_guids = []
    for m in re.finditer(r"m_Mesh:\s*\{fileID:\s*(\d+),\s*guid:\s*([0-9a-fA-F]{32})", stext):
        mesh_guids.append((m.group(1), m.group(2).lower()))

    if not mesh_guids:
        print("  no m_Mesh objectReference in source prefab")
        if dump:
            print(stext[:4000])
        return 0

    for file_id, g in mesh_guids:
        p = index.get(g)
        if p is None:
            print("  mesh %s -> NOT IN INDEX" % g)
            continue
        print("  mesh fileID=%s guid=%s -> %s" % (file_id, g, os.path.relpath(p, r"A:\Zombera")))

        if p.lower().endswith(".asset"):
            lo, hi, n = mesh_bounds(p)
            if n == 0:
                print("     could not parse vertices from the .asset")
                continue
            print("     VERTICES  min=(%.4f, %.4f, %.4f)" % tuple(lo))
            print("     VERTICES  max=(%.4f, %.4f, %.4f)" % tuple(hi))
            print("     SIZE      (%.4f, %.4f, %.4f)  [x=width, y=height, z=depth]" % (
                hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]))
            print("     PIVOT_OFFSET_FROM_MIN (%.4f, %.4f, %.4f)" % (-lo[0], -lo[1], -lo[2]))
            print("     vertexCount=%d" % n)

    return 0


if __name__ == "__main__":
    sys.exit(main())
