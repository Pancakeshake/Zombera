"""Measure INTERIORITY: which faces of a garment are buried inside the shell it was modelled around.

WHY THIS FILE EXISTS. `find_closing_patches` decides a cut from FLATNESS (a disk whose normal is within 25
degrees of an axis) and ROUNDNESS (perimeter against area). That describes a *sealed opening* - a trouser waist,
an ankle, the flat disk that closes a boot shaft - and on those it is right: the pants came out at exactly the
three loops a hand cut had removed. It does not describe the other kind of leftover geometry, the kind the SWAT
armour is full of and a shirt would be full of, because that geometry is not flat and has no opening:

  * the trunk circle   - the tube of body volume the vest was sculpted around
  * the two arms       - the same tube, once per arm
  * the neck fill      - the disk sealing the top of the trunk tube

Measured on the armour, the user's hand cut removed 0.1358 square metres across 27 faces spanning 0.384 x 0.252
x 0.249 m - ten times the area of the flat collar patch the roundness rule flags, and nowhere near flat (best-fit
plane RMS 2.67 cm, only 1 of its 27 faces within 10 degrees of that plane). Flatness cannot see it. Creases cannot
see it either: the border of that region folds at a median 21.2 degrees, which is SMOOTHER than the mesh's own
26.5 degree median. So the surface is welded to its surroundings and the only thing that distinguishes it is
WHERE IT FACES.

THE RULE TESTED HERE. Every face is wound outward, so a face on the outside of a shell has nothing in front of
it: cast a ray from its centroid along its own normal and it leaves the garment. A face on the INSIDE of a shell
is looking across a hollow at the far wall, which is wound toward it - so the ray hits a surface whose normal
opposes the ray. That is orientation, not shape, so it does not care whether the region is flat, round, creased,
large or small, and it does not need to be told an axis.

It also rejects the two things that have been fooling the flatness rule: a SOLE is flat and round and large but
faces outward (down, away from the foot), and a COLLAR is flat and round and at the neck but faces outward too.
Both score exterior. If that holds, the boots stop needing "rank by area among the interior patches" and the
collar stops being coloured green at all.

TWO CONTROLS, because an orientation test fails loudly if the winding is inverted. `signed_volume` is printed per
mesh (positive = outward) and so is `enclosed%` - a garment that comes back mostly enclosed means the whole test
is reading upside down.

    blender -b --factory-startup --python scripts/complete-asset/interior_probe.py -- \
        --items "Swat Boots,Swat Gloves,Swat Helmet,Swat Pants,Swat Armour"

Report-only: nothing is cut, no blend is written.
"""

import os
import sys
import math
from collections import defaultdict

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402 - geometry lives there; importing it runs nothing

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")

# A hit counts as "the wall is facing me" below this cosine. 0.1 keeps a grazing hit along an edge out of it.
FACING_LIMIT = 0.1
# Ray length as a multiple of the object's diagonal. Anything further is "escaped".
FAR_FACTOR = 1.5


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
    """Append one object and LINK it - an appended datablock is in bpy.data and in no scene."""
    with bpy.data.libraries.load(blend, link=False) as (source, target):
        if object_name not in source.objects:
            pool = [n for n in source.objects if n.endswith("_source") or "Swat" in n or "Shirt" in n]
            return None, "%r not in %s (has: %s)" % (object_name, os.path.basename(blend),
                                                     ", ".join(pool[:8]) or "nothing mesh-like")
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None, "append produced no object"
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj, ""


# ----------------------------------------------------------------------------------------------- geometry here
def polygon_normal(points, face):
    """Newell, so a non-planar quad still yields the winding direction every face of this mesh agrees with."""
    normal = Vector((0.0, 0.0, 0.0))
    count = len(face)
    for k in range(count):
        a = points[face[k]]
        b = points[face[(k + 1) % count]]
        normal.x += (a.y - b.y) * (a.z + b.z)
        normal.y += (a.z - b.z) * (a.x + b.x)
        normal.z += (a.x - b.x) * (a.y + b.y)
    return normal.normalized() if normal.length > 1e-12 else normal


def polygon_area(points, face):
    total = Vector((0.0, 0.0, 0.0))
    count = len(face)
    for k in range(count):
        total += points[face[k]].cross(points[face[(k + 1) % count]])
    return total.length * 0.5


def centroid(points, face):
    total = Vector((0.0, 0.0, 0.0))
    for index in face:
        total += points[index]
    return total / float(len(face))


def signed_volume(points, polys):
    """Positive means the faces are wound OUTWARD. A negative value would invert this whole test."""
    total = 0.0
    for face in polys:
        origin = points[face[0]]
        for k in range(1, len(face) - 1):
            a = points[face[k]] - origin
            b = points[face[k + 1]] - origin
            total += origin.dot(a.cross(b)) / 6.0
    return total


def classify(points, polys):
    """One ray per face along its own outward normal. Returns (enclosed flags, per-face hit cosine)."""
    size = Vector((max(p.x for p in points) - min(p.x for p in points),
                   max(p.y for p in points) - min(p.y for p in points),
                   max(p.z for p in points) - min(p.z for p in points)))
    diagonal = max(size.length, 1e-9)
    tree = BVHTree.FromPolygons(points, polys, all_triangles=False)
    step = diagonal * 1e-4
    enclosed, cosines = [], []
    for index, face in enumerate(polys):
        normal = polygon_normal(points, face)
        if normal.length < 0.5:
            enclosed.append(False)
            cosines.append(0.0)
            continue
        hit = tree.ray_cast(centroid(points, face) + normal * step, normal, diagonal * FAR_FACTOR)
        location, hit_normal, hit_index, distance = hit
        if location is None or hit_index is None or hit_index == index:
            enclosed.append(False)
            cosines.append(0.0)
            continue
        cosine = hit_normal.dot(normal)
        cosines.append(cosine)
        enclosed.append(cosine < -FACING_LIMIT)
    return enclosed, cosines, diagonal


def describe_group(points, polys, group, enclosed_area, cosines):
    vertices = {vertex for index in group for vertex in polys[index]}
    subset = [points[i] for i in vertices]
    low = Vector((min(p.x for p in subset), min(p.y for p in subset), min(p.z for p in subset)))
    high = Vector((max(p.x for p in subset), max(p.y for p in subset), max(p.z for p in subset)))
    mean_cosine = sum(cosines[i] for i in group) / float(len(group))
    return {"faces": len(group), "verts": len(vertices), "area": enclosed_area,
            "extents": high - low, "low": low, "high": high, "mean_cosine": mean_cosine}


def scatter(points, polys, group):
    """How far apart the group's pieces are - a trunk and its two arms are one removal but not one island."""
    return len(cut_report.connected_patches(polys, [i in set(group) for i in range(len(polys))]))


# ------------------------------------------------------------------------------------------------------ main
argv = sys.argv
sep = argv.index("--") if "--" in argv else len(argv)
tail = argv[sep + 1:] if sep < len(argv) else []

items, extras, min_report = [], [], 0.0008
i = 0
while i < len(tail):
    key = tail[i]
    if key == "--items" and i + 1 < len(tail):
        items = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    elif key == "--append" and i + 1 < len(tail):
        # "path::object" - an item that has no retopo work folder, e.g. a shirt from the master blend.
        path, _, name = tail[i + 1].rpartition("::")
        if path and name:
            extras.append((name, path))
        i += 2
    elif key == "--min" and i + 1 < len(tail):
        min_report = float(tail[i + 1])
        i += 2
    else:
        i += 1

say("=" * 100)
say("INTERIOR PROBE  (report only - nothing is removed)")
say("=" * 100)

# (display name, blend, object name). The retopo folders hold `<Item>_source`; `--append` names its object.
wanted = [(name, source_blend(name), name + "_source") for name in items]
wanted += [(name, path, name) for name, path in extras]
total_faces = total_enclosed = 0

for name, blend, object_name in wanted:
    if not blend:
        say("PROBE_SKIP %-14s no baked or padded blend on disk" % name)
        continue
    obj, problem = append_object(blend, object_name)
    if obj is None:
        say("PROBE_SKIP %-14s %s" % (name, problem))
        continue

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    enclosed, cosines, diagonal = classify(points, polys)
    areas = [polygon_area(points, face) for face in polys]

    volume = signed_volume(points, polys)
    mesh_area = sum(areas)
    enclosed_area = sum(area for area, flag in zip(areas, enclosed) if flag)
    count = sum(1 for flag in enclosed if flag)

    say("")
    say("ITEM %-13s %4d v %4d f  area=%.4f m2  diag=%.3f m  signed_volume=%+.4f m3 %s"
        % (name, len(points), len(polys), mesh_area, diagonal, volume,
           "OUTWARD" if volume > 0 else "INWARD - test would invert"))
    # WHICH WAY IS UP is not obvious from the numbers, and naming a patch "a collar" off a guessed axis is how a
    # correct measurement becomes a wrong explanation. Print the axes the patch code uses and the world extent
    # along each so every position below can be read against them.
    world_low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    world_high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    say("  world extent x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f   object rot (%.0f %.0f %.0f) deg"
        % (world_low.x, world_high.x, world_low.y, world_high.y, world_low.z, world_high.z,
           *[math.degrees(a) for a in obj.rotation_euler]))
    say("  enclosed %d/%d faces = %.1f%%, %.4f m2 (%.1f%% of surface)"
        % (count, len(polys), 100.0 * count / len(polys), enclosed_area,
           100.0 * enclosed_area / max(mesh_area, 1e-12)))

    groups = cut_report.connected_patches(polys, enclosed)
    groups = [g for g in groups if sum(areas[i] for i in g) >= min_report]
    groups.sort(key=lambda g: sum(areas[i] for i in g), reverse=True)
    for rank, group in enumerate(groups, start=1):
        area = sum(areas[i] for i in group)
        info = describe_group(points, polys, group, area, cosines)
        ext = info["extents"]
        say("  ENCLOSED r%-2d %3d faces %3d verts %7.4f m2  %5.1f%% of surface  "
            "bbox %.3f x %.3f x %.3f  centre (%+.3f %+.3f %+.3f)  cos %+.2f"
            % (rank, info["faces"], info["verts"], area, 100.0 * area / max(mesh_area, 1e-12),
               ext.x, ext.y, ext.z,
               (info["low"].x + info["high"].x) / 2.0, (info["low"].y + info["high"].y) / 2.0,
               (info["low"].z + info["high"].z) / 2.0, info["mean_cosine"]))

    # THE COUNTER-EXAMPLES. Every flat patch the roundness rule calls a CUT, scored by interiority instead.
    #
    # `rim%` is the second measurement, and the one that has a chance of being a rule: what fraction of a patch's
    # ring already lies on an EXISTING boundary edge. A patch whose rim IS an opening is that opening's rim (a
    # collar) and must be kept; a patch sealed to interior vertices is an end of body volume and is the cut.
    rim = {vertex for edge in cut_report.boundary_edges(polys) for vertex in edge}
    patches = cut_report.find_closing_patches(points, polys)
    for patch in patches:
        inside = sum(1 for index in patch["faces"] if enclosed[index])
        share = 100.0 * inside / max(len(patch["faces"]), 1)
        on_rim = sum(1 for vertex in patch["ring"] if vertex in rim)
        centre = patch["centre"]
        say("  patch %-4s area=%.4f round=%.2f at (%+.3f %+.3f %+.3f)  rim %2d/%2d %3.0f%%  "
            "enclosed %2d/%2d %3.0f%%  verdict=%s"
            % (patch["id"], patch["area"], patch["roundness"], centre.x, centre.y, centre.z,
               on_rim, len(patch["ring"]), 100.0 * on_rim / max(len(patch["ring"]), 1),
               inside, len(patch["faces"]), share, patch["verdict"].upper()))

    total_faces += len(polys)
    total_enclosed += count

say("")
say("TOTAL %d faces measured, %d enclosed (%.1f%%)" % (total_faces, total_enclosed,
                                                      100.0 * total_enclosed / max(total_faces, 1)))
say("PROBE_DONE faces=%d enclosed=%d" % (total_faces, total_enclosed))
