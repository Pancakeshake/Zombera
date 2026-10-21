"""Look INTO a sleeve opening: one camera down the arm axis, one across it, per cuff.

A rim's angular coverage is a number; this is the same fact as a picture. The camera sits on the arm axis
looking back down the sleeve, so a hole reads as a hole and a fold reads as a fold, with the wireframe of the
garment drawn over the surface so individual rim vertices are visible.

Cycles on CPU by design: this GPU faults Blender with EXCEPTION_ACCESS_VIOLATION on every render script here.

Read-only.

  blender --background A:\\Zombera\\clothes-fit\\build16.blend --python AgentScripts\\render_cuff_closeup.py -- \
      --shirt White_Shirt_F --body UMA_Human_Female --out A:\\Zombera\\clothes-fit\\cuff-F --tag F
"""

import argparse
import math
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq                     # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--shirt", default="White_Shirt_F")
p.add_argument("--body", default="UMA_Human_Female")
p.add_argument("--out", required=True)
p.add_argument("--tag", default="")
p.add_argument("--ortho", type=float, default=0.30)
p.add_argument("--res", type=int, default=820)
p.add_argument("--samples", type=int, default=24)
p.add_argument("--no-body", action="store_true",
               help="hide the body: against empty background a genuine opening shows through as sky")
opts = p.parse_args(args)

shirt = bpy.data.objects[opts.shirt]
body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
L = eq.measure_body(body, rig)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return out, polys


def flat(name, colour, strength):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs[0].default_value = (colour[0], colour[1], colour[2], 1.0)
    emit.inputs[1].default_value = strength
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    nt.links.new(emit.outputs[0], out.inputs[0])
    return m


pts, tris = world_points(shirt)
rings = eq.boundary_rings(tris)
entries = []
for ring in rings:
    c = sum((pts[i] for i in ring), Vector()) / len(ring)
    entries.append((c.z, ring, c))
entries.sort(key=lambda e: -e[0])
cuffs = [("upper", entries[1]), ("lower", entries[2])]

# wireframe copy of the garment, drawn over the surface so the rim vertices are visible
wire_mesh = shirt.data.copy()
wire = bpy.data.objects.new("wire_%s" % opts.tag, wire_mesh)
bpy.context.scene.collection.objects.link(wire)
wire.matrix_world = shirt.matrix_world.copy()
mod = wire.modifiers.new("wire", type="WIREFRAME")
mod.thickness = 0.0016
wire_mesh.materials.clear()
wire_mesh.materials.append(flat("wiremat_%s" % opts.tag, (1.0, 0.15, 0.7), 7.0))

# the body as a flat dark silhouette, so cloth in front of the arm is obvious
body_material = flat("bodymat_%s" % opts.tag, (0.06, 0.10, 0.16), 1.0)
for slot in body.material_slots:
    slot.material = body_material

# hide everything else, or a parked avatar stands in the frame
for ob in bpy.data.objects:
    if ob.type in {"MESH", "CURVE", "FONT"} and ob not in (body, shirt, wire):
        ob.hide_render = True
if opts.no_body:
    body.hide_render = True

sc = bpy.context.scene
cam_data = bpy.data.cameras.new("ccam")
cam = bpy.data.objects.new("ccam", cam_data)
sc.collection.objects.link(cam)
cam_data.type = "ORTHO"
cam_data.ortho_scale = opts.ortho
sc.camera = cam

key = bpy.data.lights.new("key", type="SUN")
key.energy = 3.5
kob = bpy.data.objects.new("key", key)
sc.collection.objects.link(kob)
kob.rotation_euler = (math.radians(55), 0.0, math.radians(-35))


def aim(direction, up_hint=Vector((0.0, 0.0, 1.0))):
    d = direction.normalized()
    q = d.to_track_quat("-Z", "Y")
    cam.rotation_euler = q.to_euler()


sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = opts.samples
sc.cycles.use_denoising = False
sc.render.resolution_x = opts.res
sc.render.resolution_y = opts.res
sc.render.film_transparent = False

for tag, (z, ring, centre) in cuffs:
    best = None
    for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
        ab = b - a
        t = max(0.0, min(1.4, (centre - a).dot(ab) / max(1e-9, ab.dot(ab))))
        closest = a + ab * t
        d = (centre - closest).length
        if best is None or d < best[0]:
            best = (d, ab.normalized(), a, b)
    _d, axis, arm_head, arm_tail = best
    helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    across = axis.cross(helper).normalized()

    # 1. down the arm axis from outside, looking INTO the opening
    cam.location = centre + axis * 1.2
    aim(-axis)
    sc.render.filepath = "%s-%s-into.png" % (opts.out, tag)
    bpy.ops.render.render(write_still=True)
    print("CUFFVIEW %s-%s-into" % (opts.tag, tag))

    # 2. across the sleeve, so the length and any flap beyond the rim show in profile
    cam.location = centre + across * 1.2
    aim(-across)
    sc.render.filepath = "%s-%s-side.png" % (opts.out, tag)
    bpy.ops.render.render(write_still=True)
    print("CUFFVIEW %s-%s-side" % (opts.tag, tag))

print("CUFFVIEW done")
