"""STEP 0 -- THE PAIR, AS ONE JOINED MESH, AT THE ORIGIN. NOTHING ELSE.

The contract this file establishes, and the only thing it produces:

    after RETOPO + UV the asset is ONE mesh object holding BOTH gloves as two islands
      * local space: fingers +Z, palms facing -Y, metres, unit scale
      * world space: the pair's footprint centred on (0,0), cuffs resting on z=0,
        left glove at +X, right glove at -X
      * topology, UVs and material carried through untouched - only vertex positions move

No body, no hands, no fitting, no hand-derived scale, no roll. That is step 1's job.

It also ASSERTS the pair is a proper left + right pair. A glove's thumb is its shortest digit, so the
frame `[fingers, thumb, fingers x thumb]` is right-handed by construction, and its third column is the
LEFT hand's palm normal and the RIGHT hand's palm normal negated. With the pair authored palms-forward
(the thing that makes this split work at all) the sign of `palm . -Y` therefore names the hand - no
winding, no reflection, no body.

    blender -b clothes-fit/build159/steps/03-assemble/assembled.blend \
        --python AgentScripts/make_glove_step0_blend.py -- \
        --out clothes-fit/build159/placer-preview/step0 [--no-render] [--scale 1.0]

Writes `<out>/gloves-step0.blend`, `<out>/step0.json` and four shots in `<out>/shots`.
"""
import json
import math
import os
import sys
import time

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(ROOT, "scripts", "blender"))
import glove_place_v2 as gp                                     # noqa: E402  (same frames as the placer)

DEFAULT_BLEND = os.path.join(ROOT, "clothes-fit", "build159", "steps", "03-assemble", "assembled.blend")
DEFAULT_OBJECT = "Fire_Mans_Gloves"
FORWARD = Vector((0.0, -1.0, 0.0))                              # the character faces -Y
# canonical frame per hand: (fingers, across=thumb, palm)  -- both det +1, both true palms facing -Y
TARGET = {"Left": (Vector((0, 0, 1)), Vector((-1, 0, 0)), Vector((0, -1, 0))),
          "Right": (Vector((0, 0, 1)), Vector((1, 0, 0)), Vector((0, 1, 0)))}


def parse(argv):
    opts = {"blend": DEFAULT_BLEND, "object": DEFAULT_OBJECT, "out": "", "gap": 0.12,
            "scale": 1.0, "render": True, "res": 960, "samples": 64, "allow_same_hand": False,
            "bodies": "UMA_Human_Male,UMA_Human_Female", "spread": False, "closed": False}
    i = 0
    while i < len(argv):
        key, i = argv[i], i + 1
        if key == "--blend" and i < len(argv):
            opts["blend"], i = argv[i], i + 1
        elif key == "--object" and i < len(argv):
            opts["object"], i = argv[i], i + 1
        elif key == "--out" and i < len(argv):
            opts["out"], i = argv[i], i + 1
        elif key == "--gap" and i < len(argv):
            opts["gap"], i = float(argv[i]), i + 1
        elif key == "--scale" and i < len(argv):
            opts["scale"], i = float(argv[i]), i + 1
        elif key == "--res" and i < len(argv):
            opts["res"], i = int(argv[i]), i + 1
        elif key == "--samples" and i < len(argv):
            opts["samples"], i = int(argv[i]), i + 1
        elif key == "--bodies" and i < len(argv):
            opts["bodies"], i = argv[i], i + 1
        elif key == "--spread":
            opts["spread"] = True
        elif key == "--closed":
            opts["closed"] = True
        elif key == "--keep-body-positions":
            opts["spread"] = False
        elif key == "--no-render":
            opts["render"] = False
        elif key == "--allow-same-hand":
            opts["allow_same_hand"] = True
    if not opts["out"]:
        raise SystemExit("--out <dir> is required")
    opts["out"] = opts["out"] if os.path.isabs(opts["out"]) else os.path.join(ROOT, opts["out"])
    return opts


def frame_of(points, adj, verts, loops, label):
    """This island's [fingers, across, palm] frame, using the placer's own code."""
    cset = set(verts)
    loop = next((lp for lp in loops if all(v in cset for v in lp)), [])
    if len(loop) < 6:
        raise SystemExit("%s: no cuff loop (loops=%s)" % (label, [len(lp) for lp in loops]))
    frame = gp._shell_frame(points, adj, verts, loop)
    if frame is None:
        raise SystemExit("%s: no digit tips" % label)
    frame["verts"], frame["cset"], frame["loop"] = verts, cset, loop
    return frame


def bounds(points):
    return (Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points))),
            Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points))))


# -- load ---------------------------------------------------------------------------------------------------------
opts = parse(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
blend = os.path.abspath(opts["blend"])
if os.path.normcase(os.path.abspath(bpy.data.filepath)) != os.path.normcase(blend):
    bpy.ops.wm.open_mainfile(filepath=blend)
if not os.path.isfile(blend):
    raise SystemExit("no such blend: %s" % blend)
obj = bpy.data.objects.get(opts["object"])
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh object named %r in %s" % (opts["object"], blend))
bodies = []
for name in [n.strip() for n in opts["bodies"].split(",") if n.strip()]:
    body = bpy.data.objects.get(name)
    if body is None or body.type != "MESH":
        raise SystemExit("no UMA body mesh named %r in %s" % (name, blend))
    rig = next((m.object for m in body.modifiers if m.type == "ARMATURE" and m.object), None)
    bodies.append({"mesh": body, "rig": rig})
print("STEP0 bodies: %s" % ", ".join("%s%s" % (b["mesh"].name, " (%s)" % b["rig"].name if b["rig"] else "")
                                     for b in bodies))
# The UMA male is not rooted at his armature: Hips sits under `Position` under `Global`, and HipsAction places it.
# Drop those empties and the armature falls back to its raw local location - measured: the body ended up rotated
# 90 degrees and floating at z 1.05..3.04 instead of standing at the origin. Keep the whole chain.
ancestors = []
for entry in bodies:
    node = entry["rig"] or entry["mesh"]
    while node.parent is not None:
        node = node.parent
        if node not in ancestors:
            ancestors.append(node)
if ancestors:
    print("STEP0 body parents kept: %s" % ", ".join(ob.name for ob in ancestors))
scene = bpy.context.scene
mw = obj.matrix_world.copy()
verts = list(obj.data.vertices)
polys = list(obj.data.polygons)
points = [mw @ v.co for v in verts]
tris = [tuple(p.vertices) for p in polys]
shells, adj = gp._islands(tris, len(points))
if len(shells) != 2:
    raise SystemExit("%s: expected ONE joined pair (2 islands), found %d with >= %d verts"
                     % (opts["object"], len(shells), gp.MIN_SHELL))
loops = gp._cuff_loop(tris)
uv_name = obj.data.uv_layers[0].name if obj.data.uv_layers else None
uv_loops = len(obj.data.uv_layers[0].data) if obj.data.uv_layers else 0
verts_before, polys_before = len(verts), len(polys)
print("STEP0 source %s: %d v, %d tris, ONE object / %d islands (%d + %d v), uv %r (%d loops)"
      % (opts["object"], len(points), len(tris), len(shells), len(shells[0]), len(shells[1]), uv_name, uv_loops))

# -- canonical frame per island ----------------------------------------------------------------------------------
frames = []
for k, shell in enumerate(shells):
    mean_x = sum(points[v].x for v in shell) / len(shell)
    if opts["closed"]:
        # A closed glove has no cuff rim, so the thumb-shortest-digit frame cannot be built. This mode is for an
        # asset ALREADY authored in the contract frame (fingers +Z, palms -Y, pair around the origin): the only
        # test applied is the one step 1 uses - which side of X the island is on.
        xs = [points[v].x for v in shell]
        if not (min(xs) > 0.0 or max(xs) < 0.0):
            raise SystemExit("island %d spans X=0 (x %.3f..%.3f) - a pair split by side of origin needs each half "
                             "on one side" % (k + 1, min(xs), max(xs)))
        hand = "Left" if mean_x > 0.0 else "Right"
        print("STEP0 island %d: %3d v  mean x %+.3f  x[%+.3f %+.3f]  closed shell -> %s by side of X"
              % (k + 1, len(shell), mean_x, min(xs), max(xs), hand.upper()))
        frames.append({"hand": hand, "frame": None, "dot": None, "verts": shell, "mean_x": mean_x})
        continue
    frame = frame_of(points, adj, shell, loops, "island %d" % (k + 1))
    dot = frame["palm"].dot(FORWARD)
    hand = "Left" if dot > 0.0 else "Right"
    print("STEP0 island %d: %3d v  mean x %+.3f  palm<-Y %+.3f  thumb->(%+.2f %+.2f %+.2f)"
          "  fingers->(%+.2f %+.2f %+.2f)  tips %d  -> %s"
          % (k + 1, len(shell), mean_x, dot,
             frame["across"].x, frame["across"].y, frame["across"].z,
             frame["fingers"].x, frame["fingers"].y, frame["fingers"].z, frame["tips"], hand.upper()))
    if abs(dot) < 0.35:
        raise SystemExit("island %d: palms are not facing -Y (palm.-Y %+.3f) - this pair is not authored "
                         "palms-forward, so a hand cannot be named from it" % (k + 1, dot))
    frames.append({"hand": hand, "frame": frame, "dot": dot, "verts": shell, "mean_x": mean_x})
hands = sorted(f["hand"] for f in frames)
if hands != ["Left", "Right"] and not opts["allow_same_hand"]:
    raise SystemExit("STEP 0 REJECTED: this joined pair is %s - both islands are the same hand. A pair must be "
                     "one left and one right." % "+".join(h.upper() for h in hands))
if hands != ["Left", "Right"]:
    print("STEP0 WARNING both islands are the same hand - base written anyway (--allow-same-hand)")

# -- bake the canonical pose into the single mesh ------------------------------------------------------------------
# A glove is ~0.2 m wide at unit scale, so a gap proportional to the pair's own height holds for any size.
size = max(bounds(points)[1].z - bounds(points)[0].z, 1e-3)
gap = opts["gap"] * size
records = []
for entry in frames:
    hand, frame, shell = entry["hand"], entry["frame"], entry["verts"]
    if frame is None:
        records.append({"hand": hand, "verts": len(shell), "tips": None, "palm_dot_forward": None,
                        "source_mean_x": round(entry["mean_x"], 4), "source_cuff": None,
                        "authored_length_m": None, "location": None})
        continue
    f, a, p = TARGET[hand]
    target, actual = Matrix.Identity(3), Matrix.Identity(3)
    for r in range(3):
        target[r][0], target[r][1], target[r][2] = f[r], a[r], p[r]
        actual[r][0], actual[r][1], actual[r][2] = frame["fingers"][r], frame["across"][r], frame["palm"][r]
    if abs(actual.determinant() - 1.0) > 1e-4 or abs(target.determinant() - 1.0) > 1e-4:
        raise SystemExit("%s: frame is not a rotation (det %.6f)" % (hand, actual.determinant()))
    rot = target @ actual.inverted()
    local = [rot @ ((points[v] - frame["cuff"]) * opts["scale"]) for v in shell]
    lo, hi = bounds(local)
    off = Vector((gap * 0.5 - lo.x if hand == "Left" else -gap * 0.5 - hi.x, 0.0, 0.0))
    for v, point in zip(shell, local):
        verts[v].co = point + off
    entry["offset"] = off
    records.append({"hand": hand, "verts": len(shell), "tips": frame["tips"],
                    "palm_dot_forward": round(entry["dot"], 4),
                    "source_mean_x": round(entry["mean_x"], 4),
                    "source_cuff": [round(c, 4) for c in frame["cuff"]],
                    "authored_length_m": round(frame["length"] * opts["scale"], 4),
                    "location": [round(off.x, 4), 0.0, 0.0]})

by_hand = {rec["hand"]: rec for rec in records}
obj.matrix_world = Matrix.Identity(4)
# Footprint centred on (0,0), cuffs resting on z=0: one translation for the whole joined mesh.
placed = [v.co for v in verts]
lo, hi = bounds(placed)
shift = Vector((-(lo.x + hi.x) * 0.5, -(lo.y + hi.y) * 0.5, -lo.z))
for v in verts:
    v.co += shift
obj.data.update()
if len(verts) != verts_before or len(polys) != polys_before:
    raise SystemExit("topology changed during the transform (%d/%d v, %d/%d polys)"
                     % (len(verts), verts_before, len(polys), polys_before))
if obj.data.uv_layers and len(obj.data.uv_layers[0].data) != uv_loops:
    raise SystemExit("UV loops changed during the transform")
mats = [m.name for m in obj.data.materials if m]
images = sorted({node.image.name for mat in obj.data.materials if mat and mat.use_nodes
                 for node in mat.node_tree.nodes if getattr(node, "image", None)})
if not mats or not images:
    raise SystemExit("the gloves lost their texture (materials %s, images %s) - this base must stay textured"
                     % (mats, images))
print("STEP0 texture kept: material %r, image(s) %s" % (", ".join(mats), ", ".join(images)))
lo, hi = bounds([v.co for v in verts])
cuff_z = [verts[v].co.z for entry in frames if entry["frame"] for v in entry["frame"]["loop"]]
if cuff_z:
    print("STEP0 placed: bbox x [%.3f %.3f]  y [%.3f %.3f]  z [%.3f %.3f]  cuff rim z %.4f..%.4f  gap %.3f m"
          % (lo.x, hi.x, lo.y, hi.y, lo.z, hi.z, min(cuff_z), max(cuff_z), gap))
else:
    print("STEP0 placed: bbox x [%.3f %.3f]  y [%.3f %.3f]  z [%.3f %.3f]  (closed shells kept as authored)"
          % (lo.x, hi.x, lo.y, hi.y, lo.z, hi.z))

# the island centres after placement, used by the labels
label_x = {entry["hand"]: sum(verts[v].co.x for v in entry["verts"]) / len(entry["verts"]) for entry in frames}

# -- strip the file down to the pair + the bodies -------------------------------------------------------------------
keep = {obj} | {b["mesh"] for b in bodies} | {b["rig"] for b in bodies if b["rig"]} | set(ancestors)
for other in list(bpy.data.objects):
    if other not in keep:
        bpy.data.objects.remove(other, do_unlink=True)
for extra in list(bpy.data.scenes)[1:]:
    bpy.data.scenes.remove(extra)
scene = bpy.context.scene
scene.name = "Gloves_Step0"
glove_col = bpy.data.collections.new("Gloves")
body_col = bpy.data.collections.new("UMA_Bodies")
ref_col = bpy.data.collections.new("Step0_Reference")
for col in (glove_col, body_col, ref_col):
    scene.collection.children.link(col)
for col in list(bpy.data.collections):
    if col not in (glove_col, body_col, ref_col):
        bpy.data.collections.remove(col)
link = [(obj, glove_col)] + [(b["mesh"], body_col) for b in bodies] + \
       [(b["rig"], body_col) for b in bodies if b["rig"]] + [(ob, body_col) for ob in ancestors]
for ob, col in link:
    for old in list(ob.users_collection):
        old.objects.unlink(ob)
    col.objects.link(ob)                          # link BEFORE the purge, or the purge takes the object

# -- display layout: the races stand either side of the gloves, which stay exactly at 0,0,0 ------------------------
if opts["spread"] and bodies:
    spans = []
    for entry in bodies:
        co = [entry["mesh"].matrix_world @ v.co for v in entry["mesh"].data.vertices]
        spans.append((co, entry))
    reach = max(abs(sum(p.x for p in co) / len(co)) for co, _ in spans)
    for co, entry in spans:
        cx = sum(p.x for p in co) / len(co)
        target = reach if cx > 0 else -reach
        dx = target - cx
        if abs(dx) < 1e-6:
            continue
        # NEVER `.location` here: these meshes are parented to their armature, whose object matrix carries the
        # 0.01 asset scale and a rotation, so a local location edit moves the body along a rotated axis. Move in
        # world space instead - and if the mesh is parented to the rig, moving the rig moves both.
        delta = Matrix.Translation((dx, 0.0, 0.0))
        if entry["mesh"].parent is entry["rig"]:
            entry["rig"].matrix_world = delta @ entry["rig"].matrix_world
        else:
            entry["mesh"].matrix_world = delta @ entry["mesh"].matrix_world
            if entry["rig"] is not None:
                entry["rig"].matrix_world = delta @ entry["rig"].matrix_world
        print("STEP0 layout: %s moved %+.3f m in X (centre now %+.3f)" % (entry["mesh"].name, dx, target))
    bpy.context.view_layer.update()                 # matrix_world is lazy; the bbox below reads it

# Everything the pair and the bodies wear survives; the other items' 2048 maps in this blend are packed and marked
# use_fake_user, so purge alone would leave ~30 MB of textures for clothes that are not in the file.
keep_mats = {mat for ob in keep if ob.type == "MESH" for mat in ob.data.materials if mat}
for mat in list(bpy.data.materials):
    if mat not in keep_mats:
        bpy.data.materials.remove(mat)
for img in list(bpy.data.images):
    if img.users == 0 and img.type not in {"RENDER_RESULT", "COMPOSITING"}:
        bpy.data.images.remove(img)
bpy.data.orphans_purge(do_local_ids=True, do_linked_ids=True, do_recursive=True)
obj["step0_source"] = "%s :: %s" % (os.path.basename(blend), opts["object"])
obj["step0_hands"] = ",".join(r["hand"] for r in records)
scene["step0_bodies"] = ",".join(b["mesh"].name for b in bodies)

# -- reference: ground, axes, labels -------------------------------------------------------------------------------
centre = (lo + hi) * 0.5
size = max(hi.x - lo.x, hi.z - lo.z, 1e-3)
kept_meshes = [ob for ob in keep if ob.type == "MESH"]
scene_points = [ob.matrix_world @ v.co for ob in kept_meshes for v in ob.data.vertices]
slo, shi = bounds(scene_points)
scentre = (slo + shi) * 0.5
ssize = max(shi.x - slo.x, shi.z - slo.z, 1e-3)
print("STEP0 scene: x [%.3f %.3f]  y [%.3f %.3f]  z [%.3f %.3f]"
      % (slo.x, shi.x, slo.y, shi.y, slo.z, shi.z))


def flat(name, rgba, emission=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Roughness"].default_value = 0.55
    if emission:
        bsdf.inputs["Emission Color"].default_value = rgba
        bsdf.inputs["Emission Strength"].default_value = emission
    mat.diffuse_color = rgba
    return mat


def quad(name, corners, mat):
    me = bpy.data.meshes.new(name)
    me.from_pydata(corners, [], [(0, 1, 2, 3)])
    me.validate(verbose=False)
    me.update()
    ob = bpy.data.objects.new(name, me)
    me.materials.append(mat)
    ref_col.objects.link(ob)
    return ob


def bar(name, axis, length, radius, mat):
    """A thin octagonal prism from the origin along +axis."""
    along = {"X": Vector((1, 0, 0)), "Y": Vector((0, 1, 0)), "Z": Vector((0, 0, 1))}[axis]
    side = Vector((0, 0, 1)) if axis != "Z" else Vector((1, 0, 0))
    side = (side - along * side.dot(along)).normalized()
    other = along.cross(side)
    verts_local, faces = [], []
    steps = 8
    for end in (0.0, length):
        for s in range(steps):
            ang = 2.0 * math.pi * s / steps
            verts_local.append(tuple(along * end + (side * math.cos(ang) + other * math.sin(ang)) * radius))
    for s in range(steps):
        t = (s + 1) % steps
        faces.append((s, t, steps + t, steps + s))
    faces.append(tuple(range(steps - 1, -1, -1)))
    faces.append(tuple(range(steps, steps * 2)))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts_local, [], faces)
    me.validate(verbose=False)
    me.update()
    ob = bpy.data.objects.new(name, me)
    me.materials.append(mat)
    ref_col.objects.link(ob)
    return ob


quad("Ground", [(slo.x - 0.18 * ssize, slo.y - 0.55 * ssize, -0.002),
                (shi.x + 0.18 * ssize, slo.y - 0.55 * ssize, -0.002),
                (shi.x + 0.18 * ssize, shi.y + 0.75 * ssize, -0.002),
                (slo.x - 0.18 * ssize, shi.y + 0.75 * ssize, -0.002)],
     flat("ref_ground", (0.20, 0.21, 0.23, 1.0)))
for axis, colour in (("X", (0.85, 0.18, 0.14, 1.0)), ("Y", (0.20, 0.72, 0.28, 1.0)), ("Z", (0.22, 0.46, 0.92, 1.0))):
    bar("Axis_%s" % axis, axis, 0.22 * size, 0.006 * size, flat("ref_axis_%s" % axis, colour, 1.6))

label_mat = flat("ref_label", (0.96, 0.96, 0.96, 1.0), 2.2)


def label(text, at, up=False, size_world=None):
    curve = bpy.data.curves.new("label", type="FONT")
    curve.body = text
    curve.size = size_world or (0.045 * size)
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    ob = bpy.data.objects.new("Label_%s" % text.split()[0].strip("+-()"), curve)
    ob.location = at
    ob.rotation_euler = (0.0, 0.0, 0.0) if up else (math.radians(90.0), 0.0, 0.0)
    curve.materials.append(label_mat)
    ref_col.objects.link(ob)
    return ob


header = [
    label("+X  body LEFT", (0.34 * size, lo.y - 0.32 * size, hi.z + 0.10 * size)),
    label("-X  body RIGHT", (-0.34 * size, lo.y - 0.32 * size, hi.z + 0.10 * size)),
    label("FINGERS +Z      PALMS -Y (FRONT)      CUFFS ON Z=0",
          (0.0, lo.y - 0.32 * size, hi.z + 0.19 * size)),
]
flat = [
    label("LEFT (+X)", (label_x["Left"], 0.0, hi.z + 0.02 * size), up=True),
    label("RIGHT (-X)", (label_x["Right"], 0.0, hi.z + 0.02 * size), up=True),
    label("FRONT -Y", (0.0, lo.y - 0.12 * size, 0.0), up=True),
]
wide = [label("GLOVES AT 0,0,0", (0.0, lo.y - 0.35 * size, hi.z + 0.05 * ssize), size_world=0.055 * ssize)]
for entry in bodies:
    co = [entry["mesh"].matrix_world @ v.co for v in entry["mesh"].data.vertices]
    cx = sum(p.x for p in co) / len(co)
    wide.append(label(entry["mesh"].name, (cx, 0.0, max(p.z for p in co) + 0.09 * ssize),
                      size_world=0.05 * ssize))


def show(labels, visible):
    for ob in labels:
        ob.hide_render = not visible


# -- lights, camera ------------------------------------------------------------------------------------------------
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = opts["samples"]
scene.cycles.use_denoising = True
scene.render.resolution_x = opts["res"]
scene.render.resolution_y = opts["res"]
scene.render.resolution_percentage = 100
scene.render.film_transparent = False
world = bpy.data.worlds.get("step0_world") or bpy.data.worlds.new("step0_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.30, 0.31, 0.33, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.85
scene.world = world
for name, rot, energy in (("step0_key", (0.85, 0.12, -0.55), 3.2),
                          ("step0_front", (math.radians(90.0), 0.0, math.radians(12.0)), 2.4),
                          ("step0_fill", (1.30, -0.85, 2.30), 1.5),
                          ("step0_rim", (1.35, 0.20, 3.30), 1.3)):
    light = bpy.data.lights.new(name, type="SUN")
    light.energy = energy
    light.angle = 0.25
    ob = bpy.data.objects.new(name, light)
    ob.rotation_euler = rot
    scene.collection.objects.link(ob)

cam_data = bpy.data.cameras.new("step0_cam")
cam = bpy.data.objects.new("step0_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam


def aim(location, target, ortho, frame=None, lens=62.0):
    cam.location = location
    cam.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    cam.data.type = "ORTHO" if ortho else "PERSP"
    if ortho:
        cam.data.ortho_scale = max(frame or size, 1e-3) * 1.52
    else:
        cam.data.lens = lens


def shot(name):
    path = os.path.abspath(os.path.join(opts["out"], "shots", name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("STEP0_SHOT %s" % path, flush=True)


def show_bodies(visible):
    for entry in bodies:
        entry["mesh"].hide_render = not visible


if opts["render"]:
    shots_dir = os.path.join(opts["out"], "shots")
    if os.path.isdir(shots_dir):                        # never leave a stale panel behind
        for stale in os.listdir(shots_dir):
            if stale.lower().endswith(".png"):
                os.remove(os.path.join(shots_dir, stale))
    show_bodies(True), show(header, False), show(flat, False), show(wide, True)
    aim((scentre.x, slo.y - 6.0 * ssize, scentre.z), scentre, True, frame=ssize * 0.78)
    shot("01-scene-front.png")
    show_bodies(False), show(wide, False), show(header, True)
    aim((centre.x, lo.y - 4.0 * size, centre.z + 0.06 * size), centre, True)
    shot("02-gloves-front.png")
    show(header, False), show(flat, False)
    aim((centre.x - 1.5 * size, lo.y - 2.0 * size, centre.z + 1.3 * size), centre, False)
    shot("03-gloves-three-quarter.png")
    show_bodies(True), show(wide, True)
    aim((scentre.x - 0.9 * ssize, slo.y - 1.5 * ssize, scentre.z + 0.55 * ssize), scentre, False, lens=50.0)
    shot("04-scene-three-quarter.png")
show_bodies(True), show(wide, True), show(header, False), show(flat, False)
aim((scentre.x, slo.y - 6.0 * ssize, scentre.z), scentre, True, frame=ssize * 0.78)

# -- notes + save -------------------------------------------------------------------------------------------------
lines = [
    "STEP 0 - THE PAIR, ONE JOINED MESH, AFTER RETOPO + UV, AT THE ORIGIN",
    "",
    "source        %s :: %s" % (blend, opts["object"]),
    "mesh          %d verts, %d tris, ONE object, %d islands (%d + %d v), uv %r, %d uv loops"
    % (verts_before, len(tris), len(shells), len(shells[0]), len(shells[1]), uv_name, uv_loops),
    "local space   fingers +Z, palms -Y, metres, scale %s (authored x 1.0)" % opts["scale"],
    "world space   footprint centred on (0,0), cuffs resting on z=0, left glove +X, right glove -X",
    "layout gap    %.3f m between the two gloves' nearest points" % gap,
    "hand naming   %s" % ("closed shells: hand by the side of X the island occupies (+X left, -X right), the same "
                          "rule step 1 uses" if opts["closed"] else
                          "the thumb is the shortest digit; [fingers, thumb, fingers x thumb] is right-handed,"),
    "              %s" % ("" if opts["closed"] else
                          "so palm.-Y is POSITIVE for the left hand and NEGATIVE for the right. No body needed."),
    "",
    "bodies        %s" % ", ".join(b["mesh"].name for b in bodies),
    "              at their source transforms, rest pose (no pose bones off rest), facing -Y, feet on z=0."
    if not opts["spread"] else
    "              display-only offset: each body centred symmetrically either side of the gloves.",
    "              rig parents kept: %s (HipsAction places Hips under them)."
    % " > ".join(ob.name for ob in reversed(ancestors)),
    "",
    "The pair is untouched geometry at 0,0,0 with its texture. No placement, no hand-derived scale.",
]
for rec in records:
    lines.append("")
    if rec["tips"] is None:
        lines.append("%-5s %3d v  closed shell  mean x %+.3f  hand by side of X" % (rec["hand"], rec["verts"],
                                                                                 rec["source_mean_x"]))
    else:
        lines.append("%-5s %3d v  tips %d  palm.-Y %+.3f  cuff(src) (%.3f, %.3f, %.3f)  island loc %s"
                     % (rec["hand"], rec["verts"], rec["tips"], rec["palm_dot_forward"],
                        rec["source_cuff"][0], rec["source_cuff"][1], rec["source_cuff"][2], rec["location"]))
text = bpy.data.texts.new("STEP0_CONTRACT")
text.write("\n".join(lines) + "\n")
text.use_fake_user = True

out_blend = os.path.abspath(os.path.join(opts["out"], "gloves-step0.blend"))
os.makedirs(os.path.dirname(out_blend), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

body_reports = []
for entry in bodies:
    co = [entry["mesh"].matrix_world @ v.co for v in entry["mesh"].data.vertices]
    blo, bhi = bounds(co)
    body_reports.append({
        "mesh": entry["mesh"].name,
        "rig": entry["rig"].name if entry["rig"] else None,
        "verts": len(entry["mesh"].data.vertices),
        "bbox_m": {"x": [round(blo.x, 3), round(bhi.x, 3)],
                   "y": [round(blo.y, 3), round(bhi.y, 3)],
                   "z": [round(blo.z, 3), round(bhi.z, 3)]},
        "materials": [m.name for m in entry["mesh"].data.materials if m],
    })

report = {
    "step": 0,
    "created": time.strftime("%Y-%m-%d %H:%M:%S"),
    "source": {"blend": blend, "object": opts["object"]},
    "mode": "closed" if opts["closed"] else "open-cuff",
    "mesh": {"verts": verts_before, "tris": len(tris), "objects": 1, "islands": len(shells),
             "uv_layer": uv_name, "uv_loops": uv_loops},
    "contract": {"local": "fingers +Z, palms -Y, metres",
                 "world": "footprint centred (0,0), cuffs on z=0, left +X, right -X",
                 "scale": opts["scale"], "gap_m": round(gap, 4)},
    "bbox_m": {"x": [round(lo.x, 4), round(hi.x, 4)], "y": [round(lo.y, 4), round(hi.y, 4)],
               "z": [round(lo.z, 4), round(hi.z, 4)]},
    "scene_bbox_m": {"x": [round(slo.x, 4), round(shi.x, 4)], "y": [round(slo.y, 4), round(shi.y, 4)],
                     "z": [round(slo.z, 4), round(shi.z, 4)]},
    "bodies": body_reports,
    "body_parents": [{"name": ob.name, "type": ob.type} for ob in ancestors],
    "gloves": records,
    "blend": out_blend,
    "shots": sorted(os.path.join(opts["out"], "shots", f)
                    for f in os.listdir(os.path.join(opts["out"], "shots"))) if opts["render"] else [],
}
with open(os.path.join(opts["out"], "step0.json"), "w", encoding="utf-8") as handle:
    json.dump(report, handle, indent=2)
print("STEP0_BLEND %s  %d bytes" % (out_blend, os.path.getsize(out_blend)))
print("STEP0_REPORT %s" % os.path.join(opts["out"], "step0.json"))
print("STEP0_DONE")
