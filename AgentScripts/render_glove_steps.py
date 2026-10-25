"""THE FIRST THREE PASSES OF GLOVE PLACEMENT, DRAWN ONE PANEL EACH.

The question "why does the left hand get the wrong glove" is decided in three steps, before anything is aimed,
scaled or rolled:

    1 SPLIT   the source pair is cut into PER-HAND CLUSTERS by connected island (`glove_clusters`)
    2 ASSIGN  each hand takes one cluster by |mean X - the arm's mid X|, and `glove_swap` inverts that
    3 SEAT    the cluster's CUFF RIM centroid becomes the point that is put on the wrist

None of them are stage dumps: `--stop-after` starts at `source`, so the fit can only show the pair before and after
the whole placer. This draws the three passes separately, on the same pair, with the same camera, so a mistake in the
split or the assignment is visible on its own instead of hidden inside "the placement looks wrong".

    blender -b clothes-fit/build159/steps/03-assemble/assembled.blend \
        --python AgentScripts/render_glove_steps.py -- \
        --stage clothes-fit/build159/placer-preview/roll-sweep/r000/01-Fire_Mans_Gloves_M-source.json \
        --out clothes-fit/build159/placer-preview/steps

Writes `01-split.png`, `02-assign.png`, `03-seat.png` and prints the numbers each panel is drawn from.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
stage_path, out = "", ""
swap = True
res, samples = 900, 40
i = 0
while i < len(argv):
    key = argv[i]
    if key == "--stage" and i + 1 < len(argv):
        stage_path = argv[i + 1]
        i += 2
    elif key == "--out" and i + 1 < len(argv):
        out = argv[i + 1]
        i += 2
    elif key == "--no-swap":
        swap = False
        i += 1
    elif key == "--res" and i + 1 < len(argv):
        res = int(argv[i + 1])
        i += 2
    else:
        i += 1
if not stage_path or not out:
    raise SystemExit("--stage <source.json> and --out <dir> are required")
stage_path = stage_path if os.path.isabs(stage_path) else os.path.join(
    os.path.dirname(os.path.dirname(os.path.abspath(__file__))), stage_path)

data = json.load(open(stage_path, encoding="utf-8"))
points = [Vector(p) for p in data["points"]]
tris = [tuple(t) for t in data["tris"]]

# -- the same island split the fit uses -------------------------------------------------------------------------
adj = {}
for face in tris:
    for k in range(len(face)):
        a, b = face[k], face[(k + 1) % len(face)]
        adj.setdefault(a, set()).add(b)
        adj.setdefault(b, set()).add(a)
count = {}
for face in tris:
    for k in range(len(face)):
        key = tuple(sorted((face[k], face[(k + 1) % len(face)])))
        count[key] = count.get(key, 0) + 1
seen, islands = set(), []
for start in range(len(points)):
    if start in seen or start not in adj:
        continue
    stack, comp = [start], []
    seen.add(start)
    while stack:
        v = stack.pop()
        comp.append(v)
        for u in adj[v]:
            if u not in seen:
                seen.add(u)
                stack.append(u)
    if len(comp) >= 8:
        islands.append(sorted(comp))
islands.sort(key=lambda c: sum(points[v].x for v in c) / len(c))
mean_x = [sum(points[v].x for v in c) / len(c) for c in islands]

rig = next((o for o in bpy.data.objects if o.type == "ARMATURE" and o.pose.bones.get("LeftHand")), None)
if rig is None:
    raise SystemExit("this blend has no armature with a LeftHand bone - run it on the assembled/fitted blend")
mw = rig.matrix_world
hands = {}
for side in ("Left", "Right"):
    a = mw @ rig.pose.bones[side + "Arm"].head
    b = mw @ rig.pose.bones[side + "Hand"].head
    hands[side] = {"arm_x": (a.x + b.x) * 0.5, "wrist": b, "axis": (b - a).normalized()}

# -- pass 2: the assignment, exactly as `place_gloves` does it ---------------------------------------------------
used, assign = set(), {}
for side in ("Left", "Right"):
    choices = [k for k in range(len(islands)) if k not in used]
    if not choices:
        break
    dist = {k: abs(mean_x[k] - hands[side]["arm_x"]) for k in choices}
    pick = (max if swap else min)(choices, key=lambda k: dist[k])
    used.add(pick)
    assign[side] = pick

print("SPLIT islands: %s" % ", ".join("%d v (mean x %.3f)" % (len(c), mean_x[k])
                                      for k, c in enumerate(islands)))
for side in ("Left", "Right"):
    k = assign[side]
    print("ASSIGN %-5s takes island %d (%d v): |%.3f - %.3f| = %.3f  [%s]"
          % (side, k + 1, len(islands[k]), mean_x[k], hands[side]["arm_x"],
             abs(mean_x[k] - hands[side]["arm_x"]), "farther" if swap else "nearest"))
for side in ("Left", "Right"):
    k = assign[side]
    loop = [v for v in islands[k] if any(count[tuple(sorted((v, u)))] == 1 for u in adj[v])]
    seat = sum((points[v] for v in loop), Vector()) / max(1, len(loop))
    print("SEAT   %-5s cuff rim %d v, centroid (%.3f, %.3f, %.3f)" % (side, len(loop), seat.x, seat.y, seat.z))
    hands[side]["seat"] = seat
    hands[side]["loop"] = loop

# -- scene ------------------------------------------------------------------------------------------------------
for obj in bpy.data.objects:
    if obj.type == "MESH":
        obj.hide_render = True                       # the pair is what these panels are about
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = samples
scene.cycles.use_denoising = True
scene.render.resolution_x = res
scene.render.resolution_y = res
scene.render.film_transparent = False
world = bpy.data.worlds.get("steps_world") or bpy.data.worlds.new("steps_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.37, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
scene.world = world
for name, rot, energy in (("steps_key", (0.85, 0.12, -0.55), 3.2),
                          ("steps_fill", (1.30, -0.85, 2.30), 1.5),
                          ("steps_rim", (1.35, 0.20, 3.30), 1.2)):
    if bpy.data.objects.get(name) is None:
        light = bpy.data.lights.new(name, type="SUN")
        light.energy = energy
        light.angle = 0.25
        obj = bpy.data.objects.new(name, light)
        obj.rotation_euler = rot
        scene.collection.objects.link(obj)

lo = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
hi = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
centre = (lo + hi) * 0.5
size = max(hi.x - lo.x, hi.z - lo.z) * 1.16
cam_data = bpy.data.cameras.new("steps_cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = size
cam = bpy.data.objects.new("steps_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
cam.location = centre + Vector((0.0, -1.0, 0.0)) * (size * 4.0 + 0.8)
cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()


def material(name, colour):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = colour
        bsdf.inputs["Roughness"].default_value = 0.5
    mat.diffuse_color = colour
    return mat


def island_object(index, mat, name):
    me = bpy.data.meshes.new(name)
    keep = set(islands[index])
    order = {old: new for new, old in enumerate(islands[index])}
    faces = [tuple(order[v] for v in face) for face in tris if all(v in keep for v in face)]
    me.from_pydata([tuple(points[v]) for v in islands[index]], [], faces)
    me.validate(verbose=False)
    me.update()
    obj = bpy.data.objects.new(name, me)
    obj.data.materials.append(mat)
    scene.collection.objects.link(obj)
    return obj


def label(text, at, size_world=0.05):
    curve = bpy.data.curves.new("steps_label", type="FONT")
    curve.body = text
    curve.size = size_world
    curve.align_x = "CENTER"
    obj = bpy.data.objects.new("steps_label", curve)
    obj.location = at
    obj.rotation_euler = (math.radians(90.0), 0.0, 0.0)
    scene.collection.objects.link(obj)
    return obj


def shot(name):
    os.makedirs(out, exist_ok=True)
    target = os.path.abspath(os.path.join(out, name))
    scene.render.filepath = target
    bpy.ops.render.render(write_still=True)
    print("STEP_IMAGE %s" % target, flush=True)


def clear(objs):
    for obj in objs:
        data = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        if isinstance(data, bpy.types.Mesh):
            bpy.data.meshes.remove(data)
        elif isinstance(data, bpy.types.Curve):
            bpy.data.curves.remove(data)


COLOURS = [(0.78, 0.79, 0.82, 1.0), (0.42, 0.45, 0.52, 1.0)]      # split: neutral, so shape is judged, not hand
HAND = {"Left": (0.86, 0.22, 0.18, 1.0), "Right": (0.20, 0.42, 0.86, 1.0)}

# 1 SPLIT -------------------------------------------------------------------------------------------------------
obs = []
for k in range(len(islands)):
    obs.append(island_object(k, material("split_%d" % k, COLOURS[k % 2]), "island_%d" % k))
    top = max(points[v].z for v in islands[k])
    mid = sum((points[v] for v in islands[k]), Vector()) / len(islands[k])
    obs.append(label("island %d - %d verts" % (k + 1, len(islands[k])),
                     (mid.x, mid.y, top + 0.07), 0.045))
shot("01-split.png")
clear(obs)

# 2 ASSIGN ------------------------------------------------------------------------------------------------------
obs = []
for side in ("Left", "Right"):
    k = assign[side]
    obs.append(island_object(k, material("assign_%s" % side, HAND[side]), "island_%s" % side))
    top = max(points[v].z for v in islands[k])
    mid = sum((points[v] for v in islands[k]), Vector()) / len(islands[k])
    obs.append(label("%s hand" % side.upper(), (mid.x, mid.y, top + 0.07), 0.05))
shot("02-assign.png")
clear(obs)

# 3 SEAT --------------------------------------------------------------------------------------------------------
obs = []
seat_mat = material("seat_red", (1.0, 0.85, 0.10, 1.0))
for side in ("Left", "Right"):
    k = assign[side]
    obs.append(island_object(k, material("seat_%s" % side, HAND[side]), "island_%s" % side))
    loop = hands[side]["loop"]
    seat = hands[side]["seat"]
    # the cuff rim, drawn as a small marker on every rim vertex: this is the 16-v ring whose centroid is the seat
    marker_mesh = bpy.data.meshes.new("rim")
    verts, faces = [], []
    for n, v in enumerate(loop):
        c = points[v]
        base = len(verts)
        R = 0.006
        verts.append((c.x + R, c.y, c.z))
        verts.append((c.x - R, c.y, c.z))
        verts.append((c.x, c.y + R, c.z))
        verts.append((c.x, c.y - R, c.z))
        faces.append((base, base + 2, base + 3))
        faces.append((base, base + 3, base + 2))
    marker_mesh.from_pydata(verts, [], faces)
    marker_mesh.update()
    marker = bpy.data.objects.new("rim_%s" % side, marker_mesh)
    marker.data.materials.append(seat_mat)
    scene.collection.objects.link(marker)
    obs.append(marker)
    obs.append(label("seat", (seat.x, seat.y, seat.z + 0.08), 0.045))
shot("03-seat.png")
clear(obs)

print("STEP_STRIP_DONE 3 panels in %s" % os.path.abspath(out), flush=True)
