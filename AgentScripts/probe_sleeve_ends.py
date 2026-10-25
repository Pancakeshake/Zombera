"""Where do the rebuilt armour's sleeve tubes end, on each side?

Reports, per sleeve island: its open (cuff) boundary ring, that ring's centre, the wrist joint
(`LeftHand`/`RightHand` head) and the elbow (`LeftForeArm` head), plus the distance from the cuff
centre to each - so "the tube ends at the wrist" becomes a number rather than a look.
"""
import math
import os

import bpy
from mathutils import Vector

BLEND = r"A:\Zombera\clothes-fit\rebuild\armour-shell2.blend"
OUT = r"A:\Zombera\clothes-fit\keep-probe\sleeve-ends.txt"

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


bpy.ops.wm.open_mainfile(filepath=BLEND)
obj = bpy.data.objects.get("Swat Armour_Rebuild")
rig = bpy.data.objects.get("Hips")
if obj is None or rig is None:
    raise SystemExit("missing object or rig in %s" % BLEND)

matrix = obj.matrix_world
points = [matrix @ v.co for v in obj.data.vertices]
polys = [list(p.vertices) for p in obj.data.polygons]

# ---- islands
parent = list(range(len(points)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for face in polys:
    first = find(face[0])
    for other in face[1:]:
        root = find(other)
        if root != first:
            parent[root] = first
groups = {}
for index, face in enumerate(polys):
    groups.setdefault(find(face[0]), []).append(index)

# ---- open boundary loops per island
edge_use = {}
for face in polys:
    for slot in range(len(face)):
        a, b = face[slot], face[(slot + 1) % len(face)]
        edge_use[(min(a, b), max(a, b))] = edge_use.get((min(a, b), max(a, b)), 0) + 1
boundary = [edge for edge, used in edge_use.items() if used == 1]

adjacency = {}
for a, b in boundary:
    adjacency.setdefault(a, []).append(b)
    adjacency.setdefault(b, []).append(a)
seen = set()
loops = []
for start in adjacency:
    if start in seen:
        continue
    loop, current, previous = [], start, None
    while current is not None and current not in seen:
        seen.add(current)
        loop.append(current)
        nxt = [n for n in adjacency[current] if n != previous]
        previous, current = current, (nxt[0] if nxt else None)
    loops.append(loop)

bones = rig.data.bones
world = rig.matrix_world


def bone_point(name, tail=False):
    bone = bones.get(name)
    if bone is None:
        return None
    return world @ (bone.tail_local if tail else bone.head_local)


say("=" * 96)
say("REBUILT SLEEVE ENDS  -  %s" % obj.name)
say("=" * 96)
say("islands: %d   boundary loops: %d" % (len(groups), len(loops)))

for number, (root, faces) in enumerate(sorted(groups.items(), key=lambda item: -len(item[1]))):
    verts = {v for f in faces for v in polys[f]}
    centre = sum((points[v] for v in verts), Vector()) / len(verts)
    xs = [points[v].x for v in verts]
    zs = [points[v].z for v in verts]
    say("")
    say("island %d: %d faces %d verts  centre (%.3f, %.3f, %.3f)  x %.3f..%.3f  z %.3f..%.3f"
        % (number, len(faces), len(verts), centre.x, centre.y, centre.z,
           min(xs), max(xs), min(zs), max(zs)))
    if len(verts) < 300:
        continue
    own = [loop for loop in loops if loop and all(v in verts for v in loop)]
    for loop in own:
        loop_centre = sum((points[v] for v in loop), Vector()) / len(loop)
        radius = sum((points[v] - loop_centre).length for v in loop) / len(loop)
        say("  open ring: %d verts  centre (%.3f, %.3f, %.3f)  mean r %.4f"
            % (len(loop), loop_centre.x, loop_centre.y, loop_centre.z, radius))
        for name in ("LeftArm", "LeftForeArm", "LeftHand", "RightArm", "RightForeArm", "RightHand"):
            point = bone_point(name)
            if point is None:
                continue
            say("      %-14s head (%.3f, %.3f, %.3f)   distance %.4f m"
                % (name, point.x, point.y, point.z, (loop_centre - point).length))

say("")
say("wrist (hand bone head) and elbow (forearm bone head) for reference:")
for name in ("LeftArm", "LeftForeArm", "LeftHand", "RightArm", "RightForeArm", "RightHand"):
    head = bone_point(name)
    tail = bone_point(name, tail=True)
    if head is None:
        continue
    say("  %-13s head (%.3f, %.3f, %.3f)  tail (%.3f, %.3f, %.3f)  length %.4f"
        % (name, head.x, head.y, head.z, tail.x, tail.y, tail.z, (tail - head).length))

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("WROTE", OUT, flush=True)
