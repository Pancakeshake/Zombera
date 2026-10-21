"""Delete the volume a boundary loop sweeps inward, and report what that removes.

WHY THIS FILE EXISTS. The cut rule that finds flat round patches is right on the boots, the gloves and the pants and
wrong on the helmet and the armour, and nothing about a flat round patch distinguishes the two groups - six shape
predicates were refuted, the last two measured here:

  * interiority (a ray from each face hitting a wall that faces back) flags 23% of every mesh and hits one face in
    all seven confirmed cuts;
  * rim-adjacency scores every confirmed cut and every rejected one at 0.000, because a seal on interior vertices
    and an arm-tube end cap are the same shape in the same place.

The operation that DOES describe the two failures is a SWEEP. The asset already has the opening - the helmet's face
circle, the collar of a shirt - and the missing geometry is the volume that opening would pass through on its way
into the object. So:

    seed      = an existing boundary loop
    profile   = that loop's own outline, projected to its plane
    direction = INTO the mesh: the loop's normal, flipped to point at the mesh centroid
    delete    = every face whose centroid falls inside that prism

The direction is not a parameter. The collar's inward normal points down into the torso and the helmet's points up
into the crown, because "into the object" is what the centroid test decides - which is exactly the pair of
directions asked for by hand.

WHAT IS REPORTED, per loop: the opening's own area, the direction chosen, and the faces and area the sweep removes.
A sweep that removes nothing is a loop whose profile is inside a hollow; one that removes most of the mesh is a
profile large enough to eat the object. Neither is a cut.

    blender -b --factory-startup --python scripts/complete-asset/sweep_probe.py -- \
        --items "Swat Helmet,Swat Armour"
"""

import math
import os
import sys
from collections import defaultdict

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402 - geometry lives there; importing it runs nothing

REPO = r"A:\Zombera"
ROOT = os.path.join(REPO, "clothes-fit", "swat-retopo")

# The prism starts a little off the loop's plane so the rim faces AT the plane are not swept away with the volume.
START_MARGIN = 0.0015
# How far past the mesh's own extent along the sweep direction to carry the prism.
LENGTH_MARGIN = 1.15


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
            return None, "%r not in %s" % (object_name, os.path.basename(blend))
        target.objects = [object_name]
    obj = bpy.data.objects.get(object_name)
    if obj is None:
        return None, "append produced no object"
    if not obj.users_collection:
        bpy.context.scene.collection.objects.link(obj)
    return obj, ""


# ----------------------------------------------------------------------------------------------- geometry here
def polygon_normal(points, face):
    normal = Vector((0.0, 0.0, 0.0))
    count = len(face)
    for k in range(count):
        a = points[face[k]]
        b = points[face[(k + 1) % count]]
        normal.x += (a.y - b.y) * (a.z + b.z)
        normal.y += (a.z - b.z) * (a.x + b.x)
        normal.z += (a.x - b.x) * (a.y + b.y)
    return normal.normalized() if normal.length > 1e-12 else normal


def centroid(points, face):
    total = Vector((0.0, 0.0, 0.0))
    for index in face:
        total += points[index]
    return total / float(len(face))


def polygon_area(points, face):
    total = Vector((0.0, 0.0, 0.0))
    count = len(face)
    for k in range(count):
        total += points[face[k]].cross(points[face[(k + 1) % count]])
    return total.length * 0.5


def flat_area(points, ring):
    """Newell area of an ordered ring - the opening's own footprint, which is the sweep's cross-section."""
    total = Vector((0.0, 0.0, 0.0))
    for k in range(len(ring)):
        total += points[ring[k]].cross(points[ring[(k + 1) % len(ring)]])
    return total.length * 0.5


def basis_for(normal):
    """Two unit vectors spanning the loop's plane. Any perpendicular will do; the same one is used both sides."""
    seed = Vector((0.0, 0.0, 1.0)) if abs(normal.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    u = normal.cross(seed).normalized()
    return u, normal.cross(u).normalized()


def inside(ring_2d, point_2d):
    """Even-odd crossing test in the loop's plane."""
    x, y = point_2d
    crossings = 0
    count = len(ring_2d)
    for k in range(count):
        ax, ay = ring_2d[k]
        bx, by = ring_2d[(k + 1) % count]
        if (ay > y) != (by > y):
            t = (y - ay) / (by - ay)
            if ax + t * (bx - ax) > x:
                crossings += 1
    return crossings % 2 == 1


def sweep(points, polys, ring, body_centre, lengths):
    """Faces inside the prism the loop sweeps as it travels INTO the mesh. Returns (faces, axis, origin)."""
    normal = polygon_normal(points, ring)
    origin = centroid(points, ring)
    # INTO THE OBJECT, decided by where the rest of the mesh is. For a collar at the top this points down; for a
    # helmet opening at the bottom it points up. The caller passes no direction.
    if normal.dot(body_centre - origin) < 0.0:
        normal = -normal
    u, v = basis_for(normal)
    ring_2d = [((points[index] - origin).dot(u), (points[index] - origin).dot(v)) for index in ring]
    far = lengths(normal, origin) * LENGTH_MARGIN
    swept = []
    for index, face in enumerate(polys):
        along = (centroid(points, face) - origin).dot(normal)
        if along < START_MARGIN or along > far:
            continue
        c = centroid(points, face) - origin
        if inside(ring_2d, (c.dot(u), c.dot(v))):
            swept.append(index)
    return swept, normal, origin


def extent_along(points, normal, origin):
    along = [(p - origin).dot(normal) for p in points]
    return max(along) - min(along)


def classify_enclosed(points, polys):
    """Which faces are buried: a ray along the face's own outward normal hits a wall that faces back at it.

    Alone this is far too broad - measured 23% of every garment, because folded cloth and thickness rims make
    concave pockets everywhere. Its job here is only to say whether a face inside the sweep COLUMN is interior
    geometry or is the object's own outside surface passing through the column.
    """
    from mathutils.bvhtree import BVHTree

    size = [max(p[k] for p in points) - min(p[k] for p in points) for k in range(3)]
    diagonal = max(Vector(size).length, 1e-9)
    tree = BVHTree.FromPolygons(points, polys, all_triangles=False)
    step = diagonal * 1e-4
    flags = []
    for index, face in enumerate(polys):
        normal = polygon_normal(points, face)
        if normal.length < 0.5:
            flags.append(False)
            continue
        hit = tree.ray_cast(centroid(points, face) + normal * step, normal, diagonal * 1.5)
        location, hit_normal, hit_index, _distance = hit
        if location is None or hit_index is None or hit_index == index:
            flags.append(False)
            continue
        flags.append(hit_normal.dot(normal) < -0.1)
    return flags


# ------------------------------------------------------------------------------------------------------ main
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
say("SWEEP PROBE  (report only - nothing is removed)")
say("=" * 104)

for name in items:
    blend = source_blend(name)
    if not blend:
        say("SWEEP_SKIP %-13s no baked or padded blend on disk" % name)
        continue
    obj, problem = append_object(blend, name + "_source")
    if obj is None:
        say("SWEEP_SKIP %-13s %s" % (name, problem))
        continue

    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    areas = [polygon_area(points, face) for face in polys]
    body_centre = centroid(points, list(range(len(points))))
    diagonal = max((max(p[k] for p in points) - min(p[k] for p in points)) for k in range(3))
    mesh_area = sum(areas)

    loops = cut_report.ordered_loops(cut_report.boundary_edges(polys))
    enclosed = classify_enclosed(points, polys)
    say("")
    say("ITEM %-13s %4d v %4d f  area=%.4f m2  %d boundary loop(s)  %d enclosed faces"
        % (name, len(points), len(polys), mesh_area, len(loops), sum(1 for f in enclosed if f)))

    taken = set()
    hollow = set()
    for rank, ring in enumerate(sorted(loops, key=len, reverse=True), start=1):
        if len(ring) < 4:
            continue
        swept, normal, origin = sweep(points, polys, ring, body_centre,
                                      lambda n, o: extent_along(points, n, o))
        area = sum(areas[index] for index in swept)
        share = 100.0 * area / max(mesh_area, 1e-12)
        fresh = [index for index in swept if index not in taken]
        fresh_area = sum(areas[index] for index in fresh)
        taken.update(swept)
        # THE COMPOSITION: the sweep names the column, interiority says which faces in it are inside the object.
        inner = [index for index in swept if enclosed[index]]
        inner_area = sum(areas[index] for index in inner)
        hollow.update(inner)
        say("  L%-2d %3d verts  opening %.4f m2  dir (%+.2f %+.2f %+.2f)  removes %3d faces %6.4f m2 "
            "(%5.1f%%)  new %3d %6.4f m2  |  INTERIOR %3d %6.4f m2"
            % (rank, len(ring), flat_area(points, ring), normal.x, normal.y, normal.z,
               len(swept), area, share, len(fresh), fresh_area,
               len(inner), inner_area))

    total = sum(areas[index] for index in taken)
    hollow_area = sum(areas[index] for index in hollow)
    say("  UNION of every sweep : %d faces, %.4f m2 = %.1f%% of the surface"
        % (len(taken), total, 100.0 * total / max(mesh_area, 1e-12)))
    say("  SWEEP & INTERIOR      : %d faces, %.4f m2 = %.1f%% of the surface  <-- the hollowing"
        % (len(hollow), hollow_area, 100.0 * hollow_area / max(mesh_area, 1e-12)))

say("")
say("SWEEP_DONE")
