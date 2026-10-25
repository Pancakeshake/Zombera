"""Re-unwrap a FITTED boot and re-bake its albedo from the original source.

WHY. `plan_separate` compresses the Swat boot's length 1.63x more than its width, so the retopo's fixed UV
islands cover a differently-shaped piece of surface after placement. The UV layout itself survives (0 missing,
0 degenerate, same islands), but the checker shows a 1.67x median stretch and 25% of the surface over 2:1.

The proper fix is not a UV edit - that tears the 53 island seams - but the two-step `reunwrap_rebake.py`
documents: unwrap AFTER the final geometry, then bake the original source's texture into the new layout. This
prototype does exactly that for one fitted boot:

  1. duplicate the fitted boot and freeze its armature pose, so the bake target is the shape that ships;
  2. clear its UVs and `smart_project` a fresh, conformal layout;
  3. append `Swat Boots_source` from the padded blend, place each source island over the fitted island with
     the fit's own plan transform (toe frame + anisotropic bbox), and bake DIFFUSE/COLOR source -> target;
  4. copy the new UVs and material back onto the still-skinned original.

The source is scaled to the target only as a carrier for its material; the bake samples its TEXTURE, not its
rendered shape, so the original art is transferred without the anisotropic stretch.

    blender -b clothes-fit\\build75\\steps\\04-fit\\fitted.blend ^
        --python AgentScripts\\rebake_boot_uv.py -- ^
        --boot "Swat Boots_M" --source-blend "clothes-fit\\swat-retopo\\padded-boots\\Swat Boots_padded.blend" ^
        --source "Swat Boots_source" --out clothes-fit\\shots\\boot-rebake-M --res 1024

Read-only on the input blend; writes <out>/basecolor.png and <out>/rebaked.blend.
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Vector


def log(message=""):
    print("[rebake] %s" % message, flush=True)


argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--boot", default="Swat Boots_M")
p.add_argument("--source-blend", required=True)
p.add_argument("--source", default="Swat Boots_source")
p.add_argument("--out", required=True)
p.add_argument("--res", type=int, default=1024)
p.add_argument("--angle", type=float, default=66.0, help="smart_project angle limit in degrees")
p.add_argument("--margin", type=float, default=0.010, help="smart_project island margin")
p.add_argument("--bake-margin", type=int, default=16)
p.add_argument("--cage", type=float, default=0.05, help="cage extrusion in metres")
p.add_argument("--ray", type=float, default=0.20, help="max bake ray distance in metres")
opts = p.parse_args(args)

os.makedirs(opts.out, exist_ok=True)
BLEND = os.path.abspath(bpy.data.filepath)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def islands(mesh):
    """Connected components of the mesh, by edges. Two boots are two islands plus their pull-tabs."""
    adj = [[] for _ in mesh.vertices]
    for e in mesh.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)
    seen = [False] * len(mesh.vertices)
    out = []
    for start in range(len(mesh.vertices)):
        if seen[start]:
            continue
        stack = [start]
        seen[start] = True
        comp = []
        while stack:
            i = stack.pop()
            comp.append(i)
            for j in adj[i]:
                if not seen[j]:
                    seen[j] = True
                    stack.append(j)
        out.append(comp)
    return out


def principal_axis(points, centre):
    sxx = syy = sxy = 0.0
    for q in points:
        dx = q.x - centre.x
        dy = q.y - centre.y
        sxx += dx * dx
        syy += dy * dy
        sxy += dx * dy
    tr = sxx + syy
    det = sxx * syy - sxy * sxy
    lam = 0.5 * (tr + math.sqrt(max(0.0, tr * tr - 4.0 * det)))
    if abs(sxy) < 1e-12:
        return Vector((1.0, 0.0, 0.0)) if sxx >= syy else Vector((0.0, 1.0, 0.0))
    v = Vector((sxy, lam - sxx, 0.0))
    if v.length < 1e-12:
        v = Vector((lam - syy, sxy, 0.0))
    return v.normalized() if v.length > 1e-12 else Vector((0.0, -1.0, 0.0))


def frame(points):
    """A boot island's sole frame: sole centroid, toe direction, and extents along it."""
    zs = [q.z for q in points]
    z_lo, z_hi = min(zs), max(zs)
    h = max(z_hi - z_lo, 1e-6)
    sole = [q for q in points if q.z <= z_lo + 0.14 * h] or points
    shaft = [q for q in points if q.z >= z_lo + 0.55 * h] or points
    sole_c = sum(sole, Vector()) / len(sole)
    shaft_c = sum(shaft, Vector()) / len(shaft)
    u = principal_axis(sole, sole_c)
    proj = [(q - sole_c).dot(u) for q in sole]
    s_shaft = (shaft_c - sole_c).dot(u)
    toe = -u if abs(min(proj) - s_shaft) > abs(max(proj) - s_shaft) else u
    across = Vector((-toe.y, toe.x, 0.0))
    along = [(q - sole_c).dot(toe) for q in points]
    wide = [(q - sole_c).dot(across) for q in points]
    return {"centre": sole_c, "toe": toe, "across": across, "z_lo": z_lo,
            "len": max(along) - min(along), "wid": max(wide) - min(wide), "height": h}


def apply_island_transform(source_obj, source_comp, target_comp):
    """Affine-map one source island onto one target island in the boot's own frame."""
    sm = source_obj.data
    sp = [sm.vertices[i].co.copy() for i in source_comp]
    tp = target_comp
    sf, tf = frame(sp), frame(tp)
    if sf["len"] < 1e-6 or sf["wid"] < 1e-6:
        return 0
    sx = tf["len"] / sf["len"]
    sy = tf["wid"] / sf["wid"]
    sz = tf["height"] / max(sf["height"], 1e-6)
    for i in source_comp:
        q = sm.vertices[i].co
        rel = q - sf["centre"]
        u = rel.dot(sf["toe"])
        v = rel.dot(sf["across"])
        w = q.z - sf["z_lo"]
        sm.vertices[i].co = (tf["centre"] + tf["toe"] * (u * sx)
                             + tf["across"] * (v * sy)
                             + Vector((0.0, 0.0, w * sz + tf["z_lo"])))
    return len(source_comp)


# --------------------------------------------------------------------------------------- target
boot = bpy.data.objects.get(opts.boot)
if boot is None:
    raise SystemExit("no boot object %r" % opts.boot)
bpy.ops.object.select_all(action="DESELECT")
boot.select_set(True)
bpy.context.view_layer.objects.active = boot
bpy.ops.object.duplicate()
target = bpy.context.active_object
target.name = opts.boot + "_rebaked"
for mod in list(target.modifiers):
    if mod.type == "ARMATURE":
        bpy.ops.object.modifier_apply(modifier=mod.name)
mw = target.matrix_world.copy()
target.parent = None
target.matrix_world = mw
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
log("target %r: %d verts, %d faces" % (target.name, len(target.data.vertices), len(target.data.polygons)))

for layer in list(target.data.uv_layers):
    target.data.uv_layers.remove(layer)
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
try:
    bpy.ops.uv.smart_project(angle_limit=math.radians(opts.angle),
                             island_margin=opts.margin, correct_aspect=True)
except TypeError:
    bpy.ops.uv.smart_project(angle_limit=math.radians(opts.angle), island_margin=opts.margin)
bpy.ops.object.mode_set(mode="OBJECT")
if not target.data.uv_layers:
    raise SystemExit("smart_project produced no UV layer")
log("new UV layer %r: %d loops" % (target.data.uv_layers.active.name, len(target.data.uv_layers.active.data)))

# --------------------------------------------------------------------------------------- source
with bpy.data.libraries.load(opts.source_blend, link=False) as (data_from, data_to):
    data_to.objects = [opts.source]
source = None
for obj in data_to.objects:
    if obj is not None:
        bpy.context.scene.collection.objects.link(obj)
        source = obj
if source is None:
    raise SystemExit("could not append %r from %s" % (opts.source, opts.source_blend))
log("source %r: %d verts, mats=%s" % (source.name, len(source.data.vertices),
                                      [m.name if m else None for m in source.data.materials]))

# place each source island over the matching fitted island
target_pts = [v.co.copy() for v in target.data.vertices]
t_islands = sorted(islands(target.data), key=len, reverse=True)[:2]
s_islands = sorted(islands(source.data), key=len, reverse=True)[:2]
if len(t_islands) != 2 or len(s_islands) != 2:
    raise SystemExit("expected two boot islands, got source %d target %d"
                     % (len(s_islands), len(t_islands)))
# Match left/right by centroid X: both pairs are laid out across X in their own space.
s_cent = [sum((source.data.vertices[i].co for i in comp), Vector()) / len(comp) for comp in s_islands]
t_cent = [sum((target_pts[i] for i in comp), Vector()) / len(comp) for comp in t_islands]
s_order = sorted(range(2), key=lambda i: s_cent[i].x)
t_order = sorted(range(2), key=lambda i: t_cent[i].x)
moved = 0
for si, ti in zip(s_order, t_order):
    moved += apply_island_transform(source, s_islands[si], [target_pts[i] for i in t_islands[ti]])
source.data.update()
log("placed %d source vertices over the fitted boots" % moved)

# --------------------------------------------------------------------------------------- bake
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.render.bake.use_selected_to_active = True
scene.render.bake.cage_extrusion = opts.cage
scene.render.bake.max_ray_distance = opts.ray
scene.render.bake.margin = opts.bake_margin
scene.render.bake.use_clear = True
scene.render.bake.use_pass_direct = False
scene.render.bake.use_pass_indirect = False
scene.render.bake.normal_space = "TANGENT"

bpy.ops.object.select_all(action="DESELECT")
source.select_set(True)
target.select_set(True)
bpy.context.view_layer.objects.active = target


def bake_material(image):
    """A one-image Principled material whose image node is the bake destination."""
    mat = bpy.data.materials.new("Swat Boots_rebake_target")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    for node in list(nodes):
        nodes.remove(node)
    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = image
    tex.interpolation = "Linear"
    mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    mat.node_tree.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    nodes.active = tex
    target.data.materials.clear()
    target.data.materials.append(mat)
    return mat


def bake_channel(name, bake_type, color_space, samples, pass_filter=None):
    image = bpy.data.images.new("Swat Boots_rebaked_%s" % name, opts.res, opts.res, alpha=False)
    image.colorspace_settings.name = color_space
    bake_material(image)
    scene.cycles.samples = samples
    log("baking %s %dx%d from %r to %r" % (name.upper(), opts.res, opts.res, source.name, target.name))
    if pass_filter:
        bpy.ops.object.bake(type=bake_type, pass_filter=pass_filter, use_selected_to_active=True)
    else:
        bpy.ops.object.bake(type=bake_type, use_selected_to_active=True)
    path = os.path.join(opts.out, "%s.png" % name)
    image.filepath_raw = path
    image.file_format = "PNG"
    image.save()
    image.pack()
    log("wrote %s" % path)
    return image


img_alb = bake_channel("basecolor", "DIFFUSE", "sRGB", 8, {"COLOR"})
img_nrm = bake_channel("normal", "NORMAL", "Non-Color", 4)
img_rgh = bake_channel("roughness", "ROUGHNESS", "Non-Color", 4)

# Final material: baked albedo + normal + roughness, metallic 0 (the old metallic was a flat generated
# map too; the boot is leather/cloth, not metal).
mat = bpy.data.materials.new("Swat Boots_rebaked")
mat.use_nodes = True
nodes = mat.node_tree.nodes
for node in list(nodes):
    nodes.remove(node)
out_node = nodes.new("ShaderNodeOutputMaterial")
bsdf = nodes.new("ShaderNodeBsdfPrincipled")
bsdf.inputs["Metallic"].default_value = 0.0
tex_alb = nodes.new("ShaderNodeTexImage")
tex_alb.image = img_alb
tex_alb.interpolation = "Linear"
tex_rgh = nodes.new("ShaderNodeTexImage")
tex_rgh.image = img_rgh
tex_rgh.image.colorspace_settings.name = "Non-Color"
tex_rgh.interpolation = "Linear"
tex_nrm = nodes.new("ShaderNodeTexImage")
tex_nrm.image = img_nrm
tex_nrm.image.colorspace_settings.name = "Non-Color"
tex_nrm.interpolation = "Linear"
nrm = nodes.new("ShaderNodeNormalMap")
nrm.inputs["Strength"].default_value = 1.0
mat.node_tree.links.new(tex_alb.outputs["Color"], bsdf.inputs["Base Color"])
mat.node_tree.links.new(tex_rgh.outputs["Color"], bsdf.inputs["Roughness"])
mat.node_tree.links.new(tex_nrm.outputs["Color"], nrm.inputs["Color"])
mat.node_tree.links.new(nrm.outputs["Normal"], bsdf.inputs["Normal"])
mat.node_tree.links.new(bsdf.outputs["BSDF"], out_node.inputs["Surface"])
nodes.active = tex_alb
target.data.materials.clear()
target.data.materials.append(mat)

# Copy the new UV map and material back onto the original, still-skinned boot. The duplicate was made
# from the original and only had an ARMATURE modifier applied, so vertex/loop order is identical.
orig = bpy.data.objects[opts.boot]
for layer in list(orig.data.uv_layers):
    orig.data.uv_layers.remove(layer)
new_layer = orig.data.uv_layers.new(name="UVMap")
src_layer = target.data.uv_layers.active
for i in range(len(src_layer.data)):
    new_layer.data[i].uv = src_layer.data[i].uv
orig.data.materials.clear()
orig.data.materials.append(mat)
log("copied %d loop UVs and the rebaked material back to %r" % (len(new_layer.data), orig.name))

save = os.path.join(opts.out, "rebaked.blend")
bpy.ops.wm.save_as_mainfile(filepath=save)
log("saved %s" % save)
print("DONE_REBAKE ok=True out=%s" % save, flush=True)
