"""Graft one finished mesh object from one blend into another, keeping its weights and UVs.

Two passes in one process, and no `bpy.data.libraries.load`: appending an object also appends its mesh and
every material it uses, which leaves the output file carrying `Material_0.008`-style duplicates of things
the master already has. So the source is read into plain Python data, the file is closed, and the target is
opened clean and written to.

What is copied: vertices (through each object's own matrix, so a moved object arrives where it was), faces,
UV loops, material slot assignment (matched by NAME in the target), and per-vertex weights (by group name).
What is NOT copied: the object's transform, parent or modifiers - those belong to the target's rig.

  blender --background --factory-startup --python AgentScripts/GraftObject.py -- \
      --from <source.blend> --object Backpack_M --into <target.blend> --out <result.blend>
"""

import argparse
import json
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--from", dest="src", required=True)
p.add_argument("--object", required=True)
p.add_argument("--into", dest="dst", required=True)
p.add_argument("--out", required=True)
p.add_argument("--dump", default=None)
opts = p.parse_args(args)


def snapshot(path, name):
    bpy.ops.wm.open_mainfile(filepath=path)
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("no mesh object %r in %r" % (name, path))
    me = obj.data
    mw = obj.matrix_world
    verts = [tuple(mw @ v.co) for v in me.vertices]
    polys = [list(ply.vertices) for ply in me.polygons]
    slot_of_poly = [ply.material_index for ply in me.polygons]
    materials = [m.name if m else None for m in me.materials]
    uvs = []
    if me.uv_layers.active is not None:
        layer = me.uv_layers.active
        for li in range(len(me.loops)):
            uvs.append([round(layer.data[li].uv.x, 6), round(layer.data[li].uv.y, 6)])
    names = {g.index: g.name for g in obj.vertex_groups}
    weights = []
    for v in me.vertices:
        weights.append([[names[g.group], round(g.weight, 5)] for g in v.groups if g.weight > 0.0])
    return {"verts": verts, "polys": polys, "slot": slot_of_poly, "materials": materials,
            "uvs": uvs, "weights": weights,
            "world": [round(c, 6) for c in mw.translation],
            "scale": [round(c, 6) for c in mw.to_scale()]}


data = snapshot(opts.src, opts.object)
print("GRAFT source %s: %d verts, %d faces, %d materials %s, uv loops %d, world %s scale %s"
      % (opts.src, len(data["verts"]), len(data["polys"]), len(data["materials"]),
         data["materials"], len(data["uvs"]), data["world"], data["scale"]))
if opts.dump:
    with open(opts.dump, "w", encoding="utf-8") as fh:
        json.dump(data, fh)
    print("GRAFT wrote %s" % opts.dump)

bpy.ops.wm.open_mainfile(filepath=opts.dst)
obj = bpy.data.objects.get(opts.object)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh object %r in %r" % (opts.object, opts.dst))
old = (len(obj.data.vertices), len(obj.data.polygons))

# materials by name in the target, so the slot order of the source is preserved without duplicating any
by_name = {m.name: m for m in bpy.data.materials}
slots = []
missing = []
for name in data["materials"]:
    if name is None:
        slots.append(None)
    elif name in by_name:
        slots.append(by_name[name])
    else:
        slots.append(None)
        missing.append(name)

mesh = bpy.data.meshes.new(obj.data.name + "_graft")
# the source vertices are in ITS world space; convert through the target's own matrix
inv = obj.matrix_world.inverted()
local = [tuple(inv @ Vector(v)) for v in data["verts"]]
mesh.from_pydata(local, [], [tuple(f) for f in data["polys"]])
for m in slots:
    if m is not None:
        mesh.materials.append(m)
mesh.update()
for i, ply in enumerate(mesh.polygons):
    if data["slot"]:
        ply.material_index = min(data["slot"][i], max(0, len(mesh.materials) - 1))
if data["uvs"] and len(data["uvs"]) == len(mesh.loops):
    layer = mesh.uv_layers.new(name="UVMap")
    for li, uv in enumerate(data["uvs"]):
        layer.data[li].uv = (uv[0], uv[1])
else:
    print("GRAFT WARNING no usable UVs (%d loops vs %d)" % (len(data["uvs"]), len(mesh.loops)))

previous = obj.data
obj.data = mesh
if previous.users == 0:
    bpy.data.meshes.remove(previous)

for vg in list(obj.vertex_groups):
    obj.vertex_groups.remove(vg)
created = {}
for vi, pairs in enumerate(data["weights"]):
    for gname, w in pairs:
        vg = created.get(gname)
        if vg is None:
            vg = obj.vertex_groups.new(name=gname)
            created[gname] = vg
        vg.add([vi], w, "REPLACE")

obj.data.update()
bpy.context.view_layer.update()
print("GRAFT target %s: %d/%d -> %d/%d verts/faces, %d groups, %s missing material(s)"
      % (opts.object, old[0], old[1], len(mesh.vertices), len(mesh.polygons), len(created),
         missing if missing else "no"))
bpy.ops.wm.save_as_mainfile(filepath=opts.out, compress=True)
print("GRAFT saved %s" % opts.out)
