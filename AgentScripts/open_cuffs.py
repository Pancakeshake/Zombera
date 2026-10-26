"""Open the CUFF of a closed glove shell: find the wrist end and remove its cap.

WHY THE CUT CANNOT ALREADY DO THIS. `cut_transfer.py` removes SEALING PATCHES - the fill a Quad Remesher leaves
across an opening that the authored mesh had. That rule needs an opening to exist. A glove authored as a closed
shell has no opening at all: measured on the re-authored pair (2026-10-22), the retopo reported
`openings 0 -> 0`, `seals=0 fills=0`, 0 boundary edges - so the cut had nothing to recognise, and the fit then
had to seat the glove on a "nearest vertex" instead of a cuff rim and put 22 % of it inside the hand.

THE RULE. A glove is one tube at the wrist and five at the fingers, so the two ends are not interchangeable:
for each island, take a slab at each end of its longest axis and count how many separate surface components it
holds and how much area it carries. The CUFF end is the one with FEWER components; ties go to the larger area.
Removing the outermost cap disc of that end leaves one boundary loop per hand, which is exactly what the cut's
patch rule and `place_gloves`' cuff-rim seat both need.

    blender --background <padded.blend> --python AgentScripts\\open_cuffs.py -- --object Swat_Gloves \
        [--write] [--out cuffs.blend]
"""
import argparse
import sys

import bpy
import bmesh
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--object", required=True)
parser.add_argument("--slab", type=float, default=0.06, help="fraction of the axis length sampled at each end")
parser.add_argument("--write", action="store_true")
parser.add_argument("--out", default="")
opt = parser.parse_args(argv)

CAP_FRACTION = 0.035          # how much of the axis to delete at the cuff, as a fraction
obj = bpy.data.objects.get(opt.object)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r" % opt.object)


def islands(bm):
    seen, groups = set(), []
    for face in bm.faces:
        if face.index in seen:
            continue
        stack, group = [face], []
        seen.add(face.index)
        while stack:
            current = stack.pop()
            group.append(current)
            for edge in current.edges:
                for other in edge.link_faces:
                    if other.index not in seen:
                        seen.add(other.index)
                        stack.append(other)
        groups.append(group)
    return groups


def end_profile(faces, axis, lo, hi):
    """(components, area) of the surface inside the [lo,hi] slab along `axis`."""
    inside = [f for f in faces
              if all(lo <= v.co.dot(axis) <= hi for v in f.verts)]
    if not inside:
        return 1, 0.0
    area = sum(f.calc_area() for f in inside)
    # components among the slab's faces, by face adjacency restricted to the slab
    pick = {f.index for f in inside}
    seen, comps = set(), 0
    for face in inside:
        if face.index in seen:
            continue
        comps += 1
        stack = [face]
        seen.add(face.index)
        while stack:
            current = stack.pop()
            for edge in current.edges:
                for other in edge.link_faces:
                    if other.index in pick and other.index not in seen:
                        seen.add(other.index)
                        stack.append(other)
    return comps, area


bm = bmesh.new()
bm.from_mesh(obj.data)
bm.faces.ensure_lookup_table()
bm.verts.ensure_lookup_table()
groups = islands(bm)
print("OBJECT %s  %d island(s)" % (obj.name, len(groups)))

axis = None
report = []
for index, faces in enumerate(groups):
    points = [v.co for f in faces for v in f.verts]
    lo = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    hi = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    size = hi - lo
    # longest axis of the island's own bbox; a glove is longer fingertip-to-cuff than it is wide
    order = sorted(range(3), key=lambda k: size[k], reverse=True)
    k = order[0]
    direction = Vector((0.0, 0.0, 0.0))
    direction[k] = 1.0
    along = [p.dot(direction) for p in points]
    amin, amax = min(along), max(along)
    length = amax - amin
    slab = length * opt.slab
    c_lo, a_lo = end_profile(faces, direction, amin, amin + slab)
    c_hi, a_hi = end_profile(faces, direction, amax - slab, amax)
    print("  island %d  %4d faces  box %.3f x %.3f x %.3f  axis=%s" %
          (index, len(faces), size.x, size.y, size.z, "XYZ"[k]))
    print("     -%s end: %d component(s), area %.5f" % ("XYZ"[k], c_lo, a_lo))
    print("     +%s end: %d component(s), area %.5f" % ("XYZ"[k], c_hi, a_hi))
    # CUFF = fewer components; a tie goes to the larger area.
    # THE DELETION FLAG MUST NAME THE CUFF'S OWN END. It was inverted until 2026-10-25: `cuff = min` paired with
    # `cut_hi = True`, and the delete loop cuts the MAX end when cut_hi is true - so every run opened the end
    # OPPOSITE the one it had just identified. Measured on Surgical_Gloves (build 234): the log says
    # `cuff = the min end` and the only boundary loops after it are two r 35.26 mm holes at z_frac 0.998, i.e.
    # the middle FINGERTIPS, with the wrists still closed. `cut_hi` now follows the named end.
    if (c_lo, -a_lo) < (c_hi, -a_hi):
        cuff, cut_hi = "min", False
    else:
        cuff, cut_hi = "max", True
    print("     cuff = the %s end" % cuff)
    report.append((faces, direction, amin, amax, length, cut_hi))

if opt.write:
    doomed = []
    for faces, direction, amin, amax, length, cut_hi in report:
        width = length * CAP_FRACTION
        for face in faces:
            centre = sum((v.co for v in face.verts), Vector()) / len(face.verts)
            on = centre.dot(direction)
            if (cut_hi and on >= amax - width) or ((not cut_hi) and on <= amin + width):
                doomed.append(face)
    print("DELETE %d cap face(s)" % len(doomed))
    bmesh.ops.delete(bm, geom=doomed, context="FACES")
    bm.to_mesh(obj.data)
    obj.data.update()
    bm.free()
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    border = [e for e in bm.edges if len(e.link_faces) == 1]
    print("AFTER %d faces, %d boundary edge(s)" % (len(bm.faces), len(border)))
    # SAVE, in place when no --out was given. The earlier version only wrote when `--out` was set, so the
    # pipeline call (`--write` alone) opened the cuffs in memory and saved nothing - the cut blend stayed closed,
    # `assemble` appended the closed mesh, and the placer kept seating on a knuckle. Measured on build 123.
    bm.to_mesh(obj.data)
    if opt.out:
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=opt.out)
        print("SAVED %s" % opt.out)
    else:
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_mainfile()
        print("SAVED %s" % bpy.data.filepath)
bm.free()
