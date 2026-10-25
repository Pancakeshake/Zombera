"""What the `cut` step removed from the Swat Armour retopo, and where.

Compares the padded retopo against the cut retopo face by face (by world centroid), then reports the
removed faces by island and by height / distance to the arm bones. A sleeve cut in half shows up as a
sleeve island losing a long run of faces while its cuff ring survives.
"""
import os

import bpy
from mathutils import Vector

PADDED = r"A:\Zombera\clothes-fit\swat-retopo\padded-armour\Swat Armour_padded.blend"
CUT = r"A:\Zombera\clothes-fit\build75\steps\02-cut\cut-armour.blend"
OUT = r"A:\Zombera\clothes-fit\sleeve-probe\cut-sleeves.txt"

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def centres(obj):
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    out = {}
    for poly in obj.data.polygons:
        centre = Vector((0.0, 0.0, 0.0))
        for index in poly.vertices:
            centre += points[index]
        centre /= len(poly.vertices)
        key = (round(centre.x, 4), round(centre.y, 4), round(centre.z, 4))
        out[key] = poly.index
    return out, points


def islands(obj):
    parent = list(range(len(obj.data.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for poly in obj.data.polygons:
        verts = list(poly.vertices)
        first = find(verts[0])
        for other in verts[1:]:
            root = find(other)
            if root != first:
                parent[root] = first
    groups = {}
    for poly in obj.data.polygons:
        groups.setdefault(find(poly.vertices[0]), []).append(poly.index)
    return list(groups.values())


def arm_axes():
    rig = None
    for candidate in bpy.data.objects:
        if candidate.type == "ARMATURE":
            rig = candidate
            break
    if rig is None:
        say("no armature in this file")
        return (lambda p: 9.9), None
    say("armature: %s  bones=%d" % (rig.name, len(rig.data.bones)))
    segments = []
    for name in ("LeftArm", "RightArm", "LeftForeArm", "RightForeArm"):
        bone = rig.data.bones.get(name)
        if bone is not None:
            segments.append((rig.matrix_world @ bone.head_local, rig.matrix_world @ bone.tail_local))
    say("arm segments: %d" % len(segments))

    def distance(point):
        best = 9.9
        for head, tail in segments:
            ab = tail - head
            length = ab.length_squared
            t = 0.0 if length < 1e-9 else max(0.0, min(1.0, (point - head).dot(ab) / length))
            best = min(best, (point - (head + ab * t)).length)
        return best

    return distance, rig


say("=" * 96)
say("CUT vs PADDED  -  the armour retopo")
say("=" * 96)

bpy.ops.wm.open_mainfile(filepath=PADDED)
before = bpy.data.objects.get("Swat Armour")
if before is None:
    say("no object 'Swat Armour' in the padded file: %s" % [o.name for o in bpy.data.objects if o.type == "MESH"])
    raise SystemExit(1)
before_centres, before_points = centres(before)
before_groups = islands(before)
island_of = {}
for number, faces in enumerate(before_groups):
    for face in faces:
        island_of[face] = number
arm, rig = arm_axes()

say("PADDED: %d verts %d faces %d islands" % (len(before.data.vertices), len(before.data.polygons), len(before_groups)))
for number, faces in enumerate(before_groups):
    verts = set()
    for face in faces:
        verts.update(before.data.polygons[face].vertices)
    low = Vector((min(before_points[v].x for v in verts), min(before_points[v].y for v in verts),
                  min(before_points[v].z for v in verts)))
    high = Vector((max(before_points[v].x for v in verts), max(before_points[v].y for v in verts),
                   max(before_points[v].z for v in verts)))
    on_arm = sum(1 for v in verts if arm(before_points[v]) < 0.14)
    say("  island %2d  %4dv %4df  x %.2f..%.2f  y %.2f..%.2f  z %.2f..%.2f  near-arm %d"
        % (number, len(verts), len(faces), low.x, high.x, low.y, high.y, low.z, high.z, on_arm))

with bpy.data.libraries.load(CUT, link=False) as (source, target):
    target.objects = ["Swat Armour"]
cut = target.objects[0]
if cut is None:
    say("cut blend has no 'Swat Armour'")
    raise SystemExit(1)
cut.name = "CUTCopy"
bpy.context.scene.collection.objects.link(cut)
after_centres, after_points = centres(cut)
say("CUT   : %d verts %d faces %d islands" % (len(cut.data.vertices), len(cut.data.polygons), len(islands(cut))))

missing = [(key, index) for key, index in before_centres.items() if key not in after_centres]
say("")
say("REMOVED %d of %d faces" % (len(missing), len(before.data.polygons)))
by_island = {}
for key, index in missing:
    by_island.setdefault(island_of[index], []).append(Vector(key))
for number in sorted(by_island):
    rows = by_island[number]
    low = min(p.z for p in rows)
    high = max(p.z for p in rows)
    arms = [arm(p) for p in rows]
    say("  island %2d: %4d removed  z %.3f..%.3f  arm-dist %.3f..%.3f  x %.2f..%.2f"
        % (number, len(rows), low, high, min(arms), max(arms), min(p.x for p in rows), max(p.x for p in rows)))

say("")
say("removed faces by arm-distance band (5 cm):")
bands = {}
for key, index in missing:
    band = int(arm(Vector(key)) / 0.05)
    bands[band] = bands.get(band, 0) + 1
for band in sorted(bands):
    say("  %.2f..%.2f m: %d" % (band * 0.05, band * 0.05 + 0.05, bands[band]))

say("")
say("removed faces by z band (5 cm):")
zbands = {}
for key, index in missing:
    zbands[int(Vector(key).z / 0.05)] = zbands.get(int(Vector(key).z / 0.05), 0) + 1
for band in sorted(zbands):
    say("  z %.2f..%.2f: %d" % (band * 0.05, band * 0.05 + 0.05, zbands[band]))

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("WROTE", OUT, flush=True)
