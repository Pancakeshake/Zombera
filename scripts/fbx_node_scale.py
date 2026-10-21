"""Dump an FBX's top-of-file node structure: object names, types, and Lcl Scaling / Lcl Translation.

WHY THIS EXISTS. "The retopo cannot bind to the prefab skeleton" was traced to a units difference, and the
proposed fix was a full re-export. Before paying for that, read the FILES: if the only difference is a node's
`Lcl Scaling` and the mesh's coordinate magnitude, then the fix is a targeted edit to the one node - not a
re-export that also rebuilds the skeleton, the weights and the bindposes, any of which can change silently.

Binary FBX keeps its node records as readable ASCII inside the container, so `Lcl Scaling`, the `Model::`
names and the `Geometry::` names can be read directly without a full parser. That is enough to answer
"what scale is this file authored at" and "how many meshes does it hold".

Usage:
    python scripts/fbx_node_scale.py <a.fbx> [<b.fbx> ...]
"""
import re
import sys


def read_text(path, limit=64 * 1024 * 1024):
    with open(path, "rb") as fh:
        data = fh.read(limit)
    return data.decode("latin-1", errors="replace")


def first_values(text, prop, count=3):
    """Every `P: "<prop>", "Compound", ...` whose payload is a bare number or number list."""
    out = []
    for m in re.finditer(r'P:\s*"' + re.escape(prop) + r'"', text):
        tail = text[m.end():m.end() + 220]
        nums = re.findall(r"[-+]?\d+\.\d+(?:e[-+]?\d+)?", tail, flags=re.IGNORECASE)
        if nums:
            out.append([float(n) for n in nums[:count]])
    return out


def models(text):
    """Model nodes, with the name/type pair that follows each one."""
    out = []
    for m in re.finditer(r'Model:\s*(\d+),\s*"([^"]*)",\s*"([^"]*)"', text):
        out.append((m.group(1), m.group(2), m.group(3)))
    return out


def geometries(text):
    out = []
    for m in re.finditer(r'Geometry:\s*(\d+),\s*"([^"]*)",\s*"([^"]*)"', text):
        out.append((m.group(1), m.group(2), m.group(3)))
    return out


def deformers(text):
    out = []
    for m in re.finditer(r'Deformer:\s*(\d+),\s*"([^"]*)",\s*"([^"]*)"', text):
        out.append((m.group(1), m.group(2), m.group(3)))
    return out


def report(path):
    text = read_text(path)
    print("=" * 78)
    print(path)
    print("=" * 78)
    print("  header:           %s" % text[:22].strip())
    for prop, label in (("UnitScaleFactor", "unit scale factor"),
                        ("OriginalUnitScaleFactor", "original unit scale")):
        vals = first_values(text, prop, 1)
        print("  %-18s%s" % (label + ":", vals if vals else "not found"))

    ms = models(text)
    print("  models:           %d" % len(ms))
    for fid, name, kind in ms[:14]:
        print("      %-8s %-34s %s" % (fid, name, kind))
    if len(ms) > 14:
        print("      ... %d more" % (len(ms) - 14))

    gs = geometries(text)
    print("  geometries:       %d  %s" % (len(gs), [g[1] for g in gs[:6]]))
    ds = deformers(text)
    print("  deformers:        %d  %s" % (len(ds), [d[1] for d in ds[:6]]))

    scales = first_values(text, "Lcl Scaling", 3)
    print("  Lcl Scaling nodes: %d" % len(scales))
    for s in scales[:14]:
        print("      %s" % (s,))
    trans = first_values(text, "Lcl Translation", 3)
    print("  Lcl Translation:  %d node(s); first few:" % len(trans))
    for t in trans[:6]:
        print("      %s" % (t,))
    print("  has Skin:         %s" % ("yes" if "Deformer:" in text and '"Skin"' in text else "NO"))
    print("  has BindPose:     %s" % ("yes" if '"BindPose"' in text else "NO"))
    print()


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 1
    for p in sys.argv[1:]:
        try:
            report(p)
        except Exception as exc:  # noqa: BLE001
            print("%s: FAILED %s: %s" % (p, type(exc).__name__, exc))
    return 0


if __name__ == "__main__":
    sys.exit(main())
