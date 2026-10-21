"""Split the armour's neck piece into the COLLAR (looks across the neck) and the FILL (looks along it).

THE QUESTION. The neck needs a hole; the collar has to survive. The current rule shares one piece between them and
decides per face by INTERIORITY (does a ray along the face's normal hit a wall facing back). That removes the fill
and 29 collar faces survive - but the hole it makes is centred at z +0.355 and spans 0.242 x 0.268 m, while the
hand edit that showed where the hole belongs removed 0.0477 m2 at (0.000, -0.004, +0.300) spanning 0.207 x 0.159.
Too high and too wide, by 5.5 cm and about a fifth of the width.

WHY ORIENTATION SHOULD DO BETTER. The two surfaces are not distinguished by being inside or outside - the collar's
inner wall is inside too, and that is why interiority takes some of it. They are distinguished by DIRECTION: the
collar is a ring you look across, so its normals are RADIAL; the fill is a disk you look through, so its normals
are AXIAL. One dot product separates them, and the boundary between the two groups is the rim the hand selection
drew round the inside.

SO THIS MEASURES, per qualifying piece: the axis its own enclosed faces agree on, then the faces binned by
|normal . axis|, each bin's area and centre, and the boundary loop the axial set leaves. The loop is the point -
if the axial set's rim is a single ring of about twenty vertices, it is the ring in the screenshot, and the rule is
"remove the axial faces" rather than "remove the enclosed ones".

    blender -b --factory-startup --python scripts/complete-asset/collar_probe.py -- --items "Swat Armour"
"""

import os
import sys
from collections import defaultdict

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")
# The hand edit, measured from the retopo session: the hole the neck should get.
TARGET = {"area": 0.0477, "centre": (0.000, -0.004, 0.300), "extent": (0.207, 0.159, 0.131),
          "faces": 16}


def say(msg=""):
    print(msg, flush=True)


def slug(name):
    bare = name.strip()
    for prefix in ("Swat ", "Camo "):
        if bare.lower().startswith(prefix.lower()):
            bare = bare[len(prefix):]
            break
    return "".join(ch if ch.isalnum() else "-" for ch in bare.lower()).strip("-")


def source_blend(name):
    for kind in ("baked", "padded"):
        path = os.path.join(ROOT, "%s-%s" % (kind, slug(name)), "%s_%s.blend" % (name, kind))
        if os.path.exists(path):
            return path
    return ""


def append_object(blend, object_name):
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            return None
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj


def bounds(points, polys, faces):
    subset = [points[i] for face in faces for i in polys[face]]
    low = Vector((min(p.x for p in subset), min(p.y for p in subset), min(p.z for p in subset)))
    high = Vector((max(p.x for p in subset), max(p.y for p in subset), max(p.z for p in subset)))
    return low, high


def rim(polys, faces):
    counts = defaultdict(int)
    for index in faces:
        face = polys[index]
        n = len(face)
        for k in range(n):
            a, b = face[k], face[(k + 1) % n]
            counts[(a, b) if a < b else (b, a)] += 1
    loops = cut_report.ordered_loops([edge for edge, used in counts.items() if used == 1])
    return sorted((len(loop) for loop in loops), reverse=True)


argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items = []
i = 0
while i < len(tail):
    if tail[i] == "--items" and i + 1 < len(tail):
        items = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    else:
        i += 1

say("=" * 104)
say("COLLAR PROBE  target from the hand edit: %.4f m2 at (%+.3f %+.3f %+.3f), %.3f x %.3f x %.3f, %d faces"
    % (TARGET["area"], TARGET["centre"][0], TARGET["centre"][1], TARGET["centre"][2],
       TARGET["extent"][0], TARGET["extent"][1], TARGET["extent"][2], TARGET["faces"]))
say("=" * 104)

for name in items:
    blend = source_blend(name)
    obj = append_object(blend, name + "_source") if blend else None
    if obj is None:
        say("COLLAR_SKIP %-13s no source" % name)
        continue
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    areas = [cut_report.polygon_area(points, face) for face in polys]
    surface = sum(areas)
    enclosed = cut_report.enclosed_faces(points, polys)

    for component in cut_report.surface_components(polys):
        inside = [face for face in component if enclosed[face]]
        share = len(inside) / float(len(component))
        if share < 0.60 or sum(areas[f] for f in component) < 0.010 * surface:
            continue

        # THE AXIS THE PIECE AGREES ON: the mean normal of its enclosed faces. The fill is the biggest enclosed
        # surface in a neck, so this points along the hole rather than across it.
        axis = Vector((0.0, 0.0, 0.0))
        for face in inside:
            axis += cut_report.face_normal(points, polys[face])
        axis = axis.normalized() if axis.length > 1e-9 else Vector((0.0, 0.0, 1.0))
        low, high = bounds(points, polys, component)
        say("")
        say("PIECE %d faces %.4f m2  enclosed %.1f%%  extent %.3f x %.3f x %.3f  centre (%+.3f %+.3f %+.3f)"
            % (len(component), sum(areas[f] for f in component), 100.0 * share,
               high.x - low.x, high.y - low.y, high.z - low.z,
               (low.x + high.x) / 2, (low.y + high.y) / 2, (low.z + high.z) / 2))
        say("  axis from the enclosed faces: (%+.2f %+.2f %+.2f)" % (axis.x, axis.y, axis.z))

        for bar in (0.50, 0.70, 0.85):
            axial = [f for f in component
                     if abs(cut_report.face_normal(points, polys[f]).dot(axis)) >= bar]
            ring = [f for f in component if f not in set(axial)]
            if not axial:
                say("  |n.axis| >= %.2f : nothing" % bar)
                continue
            a_low, a_high = bounds(points, polys, axial)
            say("  |n.axis| >= %.2f : axial %3d f %7.4f m2  extent %.3f x %.3f x %.3f  centre "
                "(%+.3f %+.3f %+.3f)  rim %s   |   ring %3d f %7.4f m2"
                % (bar, len(axial), sum(areas[f] for f in axial),
                   a_high.x - a_low.x, a_high.y - a_low.y, a_high.z - a_low.z,
                   (a_low.x + a_high.x) / 2, (a_low.y + a_high.y) / 2, (a_low.z + a_high.z) / 2,
                   rim(polys, axial), len(ring), sum(areas[f] for f in ring)))

        # ---- THE MEASURED CYLINDER: how much does boring a circle through the collar actually take, and does it
        # reach BOTH layers? The hand edit is one layer; the neck has two, so a correct bore should be LARGER than
        # that edit and should report more than one removed region.
        bore, detail = cut_report.bore_faces(points, polys, component, enclosed)
        if not bore:
            say("  BORE  none - %s" % detail.get("reason", "no faces"))
            continue
        b_low, b_high = bounds(points, polys, bore)
        mask = [index in set(bore) for index in range(len(polys))]
        regions = sorted(cut_report.connected_patches(polys, mask), key=len, reverse=True)
        say("  BORE  radius %.4f m from a %d-vertex ring  axis (%+.2f %+.2f %+.2f)  centre (%+.3f %+.3f %+.3f)"
            % (detail["radius"], detail["ring"], detail["axis"].x, detail["axis"].y, detail["axis"].z,
               detail["centre"].x, detail["centre"].y, detail["centre"].z))
        say("        removes %d faces, %.4f m2, extent %.3f x %.3f x %.3f, in %d region(s)"
            % (len(bore), sum(areas[f] for f in bore), b_high.x - b_low.x, b_high.y - b_low.y,
               b_high.z - b_low.z, len(regions)))
        for rank, group in enumerate(regions[:4], start=1):
            g_low, g_high = bounds(points, polys, group)
            say("        layer %d  %3d faces %7.4f m2  centre (%+.3f %+.3f %+.3f)  span z %.3f"
                % (rank, len(group), sum(areas[f] for f in group),
                   (g_low.x + g_high.x) / 2, (g_low.y + g_high.y) / 2, (g_low.z + g_high.z) / 2,
                   g_high.z - g_low.z))

say("")
say("COLLAR_DONE")
