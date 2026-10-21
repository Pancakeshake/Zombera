"""Build an A/B pair for hand-editing the shirt, with each ring pre-selected as a vertex group.

Edit-mode vertex moves are exactly what the diff reads, because both copies share topology and vertex order. What
makes an edit hard to reproduce is imprecision - moving 31 vertices when you meant to move the 22 that form the
cuff ring - so every boundary ring and its two-ring neighbourhood is a named vertex group on Shirt_B. Select the
group, move it, save, and the diff is unambiguous.

Topology must survive: do not add, delete, merge or subdivide. Move vertices only.

Run:
  blender --background <build.blend> --python AgentScripts/BuildEditPair.py -- <out.blend> [female]
"""

import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out_path = args[0] if args else r"A:\Zombera\clothes-fit\edit-pair2.blend"
female = len(args) > 1 and args[1].lower() == "female"

SHIRT = "White_Shirt_F" if female else "White_Shirt_M"
BODY = "UMA_Human_Female" if female else "UMA_Human_Male"
SPACING = 1.35


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


def rings_and_adjacency(tris, n):
    use = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    adjacency = [set() for _ in range(n)]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
    boundary = set()
    for (i, j), count in use.items():
        if count == 1:
            boundary.add(i)
            boundary.add(j)
    seen = set()
    rings = []
    for start in sorted(boundary):
        if start in seen:
            continue
        stack = [start]
        seen.add(start)
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for nb in adjacency[v]:
                if nb in boundary and nb not in seen:
                    seen.add(nb)
                    stack.append(nb)
        rings.append(sorted(comp))
    return rings, adjacency


def make(name, verts, tris, material, collection):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(v) for v in verts], [], tris)
    mesh.update()
    if material is not None:
        mesh.materials.append(material)
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    return obj


def flat_material(name, rgba, roughness=0.5):
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = rgba
        bsdf.inputs["Roughness"].default_value = roughness
    return mat


def label(text, location, size=0.12):
    curve = bpy.data.curves.new(type="FONT", name="label-" + text)
    curve.body = text
    curve.size = size
    curve.align_x = "CENTER"
    obj = bpy.data.objects.new("label-" + text, curve)
    obj.location = location
    obj.rotation_euler = (1.5707963, 0.0, 0.0)
    mat = bpy.data.materials.get("editpair2-label")
    if mat is None:
        mat = bpy.data.materials.new("editpair2-label")
        mat.use_nodes = True
        nt = mat.node_tree
        for node in list(nt.nodes):
            nt.nodes.remove(node)
        emit = nt.nodes.new("ShaderNodeEmission")
        emit.inputs[0].default_value = (1.0, 0.95, 0.55, 1.0)
        emit.inputs[1].default_value = 3.0
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(emit.outputs[0], out.inputs[0])
    curve.materials.append(mat)
    return obj


shirt = bpy.data.objects.get(SHIRT)
body = bpy.data.objects.get(BODY)
if shirt is None or body is None:
    raise SystemExit("missing %s or %s" % (SHIRT, BODY))

sverts, stris = evaluated(shirt)
bverts, btris = evaluated(body)
rings, adjacency = rings_and_adjacency(stris, len(sverts))

stats = []
for ring in rings:
    centre = sum((sverts[i] for i in ring), Vector((0.0, 0.0, 0.0))) / len(ring)
    stats.append((centre, ring))
stats.sort(key=lambda s: -s[0].z)
# highest mean Z is the collar, lowest the hem, the middle two the sleeve openings
named = {}
if len(stats) >= 4:
    named["collar_ring"] = stats[0][1]
    named["hem_ring"] = stats[-1][1]
    # tell the two sleeves apart by X relative to the middle of the garment
    mid_x = sum(p.x for p in sverts) / len(sverts)
    sleeve = sorted([stats[1], stats[2]], key=lambda s: s[0].x)
    named["sleeve_L_ring"] = sleeve[1][1] if sleeve[1][0].x > mid_x else sleeve[0][1]
    named["sleeve_R_ring"] = sleeve[0][1] if sleeve[1][0].x > mid_x else sleeve[1][1]

coll = bpy.data.collections.new("Edit")
bpy.context.scene.collection.children.link(coll)
skin = flat_material("editpair2-skin", (0.52, 0.46, 0.42, 1.0), 0.8)
cloth = flat_material("editpair2-cloth", (0.90, 0.90, 0.86, 1.0), 0.35)

mid = sum(sverts, Vector((0.0, 0.0, 0.0))) / len(sverts)
pair = {}
for tag, offset in (("A", Vector((-SPACING * 0.5, 0.0, 0.0))),
                    ("B", Vector((SPACING * 0.5, 0.0, 0.0)))):
    shift = offset - Vector((mid.x, mid.y, 0.0))
    make("Body_" + tag, [v + shift for v in bverts], btris, skin, coll)
    pair[tag] = make("Shirt_" + tag, [v + shift for v in sverts], stris, cloth, coll)
    lab = label(tag, Vector((mid.x + offset.x, -0.30, max(v.z for v in bverts) + 0.14)), 0.22)
    coll.objects.link(lab)

edit = pair["B"]
for name, verts in named.items():
    vg = edit.vertex_groups.new(name=name)
    vg.add(list(verts), 1.0, "REPLACE")
    # a widened group so proportional editing has a rim to blend into
    wide = set(verts)
    frontier = set(verts)
    for _step in range(2):
        nxt = set()
        for v in frontier:
            for nb in adjacency[v]:
                if nb not in wide:
                    wide.add(nb)
                    nxt.add(nb)
        frontier = nxt
    vg2 = edit.vertex_groups.new(name=name + "_wide")
    vg2.add(sorted(wide), 1.0, "REPLACE")

note = label("B: edit in Edit mode - vertex groups cuff_/collar_ring + _wide", Vector((mid.x, -0.30, 0.30)), 0.055)
coll.objects.link(note)

for ob in bpy.data.objects:
    if ob.name in coll.objects:
        continue
    if ob.type in {"MESH", "CURVE", "FONT", "ARMATURE", "EMPTY"}:
        ob.hide_render = True
        ob.hide_viewport = True

cam_data = bpy.data.cameras.new("editpair2-cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = SPACING + 1.5
cam = bpy.data.objects.new("editpair2-cam", cam_data)
scene = bpy.context.scene
scene.collection.objects.link(cam)
cam.location = (mid.x, -6.0, 1.05)
cam.rotation_euler = (1.5707963, 0.0, 0.0)
scene.camera = cam
light_data = bpy.data.lights.new("editpair2-key", type="SUN")
light_data.energy = 4.0
light = bpy.data.objects.new("editpair2-key", light_data)
light.rotation_euler = (0.9, 0.2, -0.5)
scene.collection.objects.link(light)

print("built pair on %s: %d verts, rings named: %s"
      % (SHIRT, len(sverts), ", ".join(sorted(named)) if named else "NONE"))
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out_path))
print("SAVED %s" % out_path)
print("PROBE_DONE")
