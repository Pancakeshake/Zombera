"""DRAW EACH STEP OF A FIT, so a run can be watched instead of only judged at the end.

`EquipClothesOnUmaBody.py --stage-dir <dir>` writes the garment as every geometry pass leaves it. This turns each
of those files into a picture against the real body, with the same camera and framing for all of them, so a strip
of images shows WHERE a run goes wrong rather than just that the finished mesh is wrong.

WHY THE BODY COMES FROM THE BLEND AND THE GARMENT FROM THE DUMP. The body is identical at every stage, so it is
read once from a fitted blend (with its own material); only the garment changes. The stage files are points and
faces in world space, so the garment is rebuilt as a throwaway object per image - no 300 MB blend per step, and
nothing in the fitted file is modified (the process exits without saving).

WHY CLAY BY DEFAULT. The camo is dark and its form vanishes at the scale a step strip is looked at; a matte grey
shows a fold, a crease and a gap, which are the things a step is judged on. `--textured` keeps the mapped look for
the stages that carry UVs.

    blender -b <fitted.blend> --python AgentScripts\\render_stage_dump.py -- \
        --stage-dir clothes-fit/build97/stages --body "UMA_Human_Male" \
        --views front,back,three_quarter --out clothes-fit/build97/strip

Every image is written as `<NN>-<name>-<view>.png`, so a file browser sorts them into run order.
"""

import glob
import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

stage_dir, out, body_text = "", "", ""
views, size, res, textured = "front,back,three_quarter", 0.0, 760, False
centre_text, keep_text = "", ""
i = 0
while i < len(tail):
    key = tail[i]
    if key == "--stage-dir" and i + 1 < len(tail):
        stage_dir = tail[i + 1]
        i += 2
    elif key == "--keep" and i + 1 < len(tail):
        # OTHER GARMENTS THAT MUST STAY IN FRAME. The strip hides every mesh that is not the body so the stage
        # being studied is the only garment on screen - which is right for judging that garment alone and wrong
        # for judging WHERE it should sit: a trouser waist cannot be judged without the vest hem above it. These
        # stay visible exactly as the fitted file has them, so the stage file is the only thing that changes.
        keep_text = tail[i + 1]
        i += 2
    elif key == "--out" and i + 1 < len(tail):
        out = tail[i + 1]
        i += 2
    elif key == "--body" and i + 1 < len(tail):
        body_text = tail[i + 1]
        i += 2
    elif key == "--views" and i + 1 < len(tail):
        views = tail[i + 1]
        i += 2
    elif key == "--size" and i + 1 < len(tail):
        size = float(tail[i + 1])
        i += 2
    elif key == "--res" and i + 1 < len(tail):
        res = int(tail[i + 1])
        i += 2
    elif key == "--centre" and i + 1 < len(tail):
        centre_text = tail[i + 1]
        i += 2
    elif key == "--textured":
        textured = True
        i += 1
    else:
        i += 1

if not stage_dir or not out:
    raise SystemExit("--stage-dir <dir> and --out <dir> are required")
files = sorted(glob.glob(os.path.join(stage_dir, "*.json")))
if not files:
    raise SystemExit("no stage files in %r" % stage_dir)

bodies = [n.strip() for n in body_text.split(",") if n.strip() and bpy.data.objects.get(n.strip())]
if not bodies:
    raise SystemExit("--body names no mesh in this file (known: %s)"
                     % ", ".join(o.name for o in bpy.data.objects if o.type == "MESH" and "UMA_Human" in o.name))

# Hide every mesh that is not the body. The fitted garment is in the file and would otherwise sit on top of every
# stage, hiding the very thing the strip is for.
keep = [n.strip() for n in keep_text.split(",") if n.strip()]
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.name not in bodies and obj.name not in keep:
        obj.hide_render = True
for name in bodies + keep:
    if bpy.data.objects.get(name):
        bpy.data.objects[name].hide_render = False
    elif name:
        print("KEEP %r is not a mesh in this file" % name)

# Framing from the BODY, so every stage is drawn from the same place even as the garment's own bounds change.
pts = []
for name in bodies:
    obj = bpy.data.objects[name]
    mw = obj.matrix_world
    pts.extend([mw @ v.co for v in obj.data.vertices])
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
if centre_text:
    centre = Vector([float(part) for part in centre_text.split(",")])
if size <= 0.0:
    size = max(hi.z - lo.z, hi.x - lo.x) * 1.10

clay = bpy.data.materials.new("stage_clay")
clay.use_nodes = True
_bsdf = clay.node_tree.nodes.get("Principled BSDF")
if _bsdf is not None:
    _bsdf.inputs["Base Color"].default_value = (0.60, 0.61, 0.63, 1.0)
    _bsdf.inputs["Roughness"].default_value = 0.55

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 40
scene.cycles.use_denoising = True
scene.render.resolution_x = res
scene.render.resolution_y = res
scene.render.film_transparent = False

world = bpy.data.worlds.get("stage_world") or bpy.data.worlds.new("stage_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.37, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
scene.world = world
for name, rot, energy in (("stage_key", (0.85, 0.12, -0.55), 3.2),
                          ("stage_fill", (1.30, -0.85, 2.30), 1.5),
                          ("stage_rim", (1.35, 0.20, 3.30), 1.2)):
    if bpy.data.objects.get(name) is None:
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = 0.25
        obj = bpy.data.objects.new(name, data)
        obj.rotation_euler = rot
        scene.collection.objects.link(obj)

camera_data = bpy.data.cameras.new("stage_cam")
camera_data.type = "ORTHO"
camera_data.ortho_scale = size
camera = bpy.data.objects.new("stage_cam", camera_data)
scene.collection.objects.link(camera)
scene.camera = camera

DIRECTIONS = {
    "front": Vector((0.0, -1.0, 0.0)),
    "back": Vector((0.0, 1.0, 0.0)),
    "side": Vector((-1.0, 0.0, 0.0)),
    "side_r": Vector((1.0, 0.0, 0.0)),
    "top": Vector((0.0, 0.0, 1.0)),          # hands and gloves are judged from above as often as from the front
    "three_quarter": Vector((-0.75, -0.75, 0.18)),
    "three_quarter_r": Vector((0.75, -0.75, 0.18)),
    "low": Vector((-0.35, -1.0, -0.55)),
    "under": Vector((0.0, -0.55, -1.0)),
}

os.makedirs(out, exist_ok=True)
made = 0
for path in files:
    with open(path, "r", encoding="utf-8") as handle:
        stage = json.load(handle)
    points = [Vector(p) for p in stage["points"]]
    faces = [tuple(t) for t in stage["tris"]]
    mesh = bpy.data.meshes.new("stage_mesh")
    mesh.from_pydata(points, [], faces)
    mesh.validate(verbose=False)
    mesh.update()
    obj = bpy.data.objects.new("stage_garment", mesh)
    scene.collection.objects.link(obj)
    for slot in obj.material_slots:
        slot.material = clay
    if not obj.material_slots:
        obj.data.materials.append(clay)
    obj.data.materials[0] = clay

    stem = os.path.splitext(os.path.basename(path))[0]
    for view in [v.strip() for v in views.split(",") if v.strip()]:
        direction = DIRECTIONS.get(view)
        if direction is None:
            continue
        d = direction.normalized()
        camera.location = centre + d * (size * 4.0 + 0.8)
        camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
        target = os.path.abspath(os.path.join(out, "%s-%s.png" % (stem, view)))
        scene.render.filepath = target
        bpy.ops.render.render(write_still=True)
        if os.path.exists(target):
            made += 1
            print("STAGE_IMAGE %s" % target, flush=True)

    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.meshes.remove(mesh)

print("STAGE_STRIP_DONE images=%d stages=%d centre=(%.3f, %.3f, %.3f) size=%.3f textured=%s"
      % (made, len(files), centre.x, centre.y, centre.z, size, textured), flush=True)
