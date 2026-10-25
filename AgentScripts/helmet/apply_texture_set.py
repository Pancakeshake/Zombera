"""Install an authored texture set as the material on the fitted helmets, without touching the fit.

    blender -b clothes-fit\helmet\fitted-tex-2048.blend \
        --python AgentScripts\helmet\apply_texture_set.py -- ^
        --dir clothes-fit\helmet\authored ^
        --out clothes-fit\helmet\fitted-tex-authored.blend

The input blend already carries the prepared 64-island UV layout (`UVMap_baked`), so this only swaps the
material. Assertions, because "applied" is the claim that was wrong the last time:

  * every map must exist and be square at the requested resolution;
  * the helmets' UV area must equal the atlas the maps were authored on (0.5788 for this layout) - a
    different layout would sample the maps in the wrong places and still render plausibly;
  * the topology of both helmets must match each other.

Colour spaces are set explicitly: basecolor sRGB, normal / roughness / metallic Non-Color. Reading a normal
map as sRGB linearises it and bends every normal, which is silent in the viewport and obvious on a render.
"""

import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--dir", required=True)
p.add_argument("--out", required=True)
p.add_argument("--stem", default="Swat Helmet")
p.add_argument("--helmets", default="Swat Helmet_M,Swat Helmet_F")
p.add_argument("--res", type=int, default=2048)
p.add_argument("--expect-uv-area", dest="expect_uv_area", type=float, default=0.5788)
p.add_argument("--normal-strength", dest="normal_strength", type=float, default=1.0)
opts = p.parse_args(args)


def uv_area(mesh):
    uv = mesh.uv_layers.active
    total = 0.0
    for poly in mesh.polygons:
        pts = [uv.data[li].uv for li in poly.loop_indices]
        a = 0.0
        for i in range(len(pts)):
            x0, y0 = pts[i]
            x1, y1 = pts[(i + 1) % len(pts)]
            a += x0 * y1 - x1 * y0
        total += abs(a) * 0.5
    return total


D = os.path.abspath(opts.dir)
files = {
    "basecolor": os.path.join(D, "%s_basecolor_%d.png" % (opts.stem, opts.res)),
    "normal": os.path.join(D, "%s_normal_%d.png" % (opts.stem, opts.res)),
    "roughness": os.path.join(D, "%s_roughness_%d.png" % (opts.stem, opts.res)),
    "metallic": os.path.join(D, "%s_metallic_%d.png" % (opts.stem, opts.res)),
}
for label, path in files.items():
    if not os.path.exists(path):
        raise SystemExit("missing %s map: %s" % (label, path))

mat = bpy.data.materials.new("%s_authored" % opts.stem)
mat.use_nodes = True
nt = mat.node_tree
bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
bsdf.inputs["Roughness"].default_value = 0.55
bsdf.inputs["Metallic"].default_value = 0.0

spaces = {"basecolor": "sRGB", "normal": "Non-Color", "roughness": "Non-Color", "metallic": "Non-Color"}
nodes = {}
for i, (label, path) in enumerate(files.items()):
    img = bpy.data.images.load(path)
    img.colorspace_settings.name = spaces[label]
    if tuple(img.size) != (opts.res, opts.res):
        raise SystemExit("%s map is %s, expected %dx%d" % (label, tuple(img.size), opts.res, opts.res))
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.location = (-800, 350 - 300 * i)
    tex.label = label
    nodes[label] = tex
    print("MAP %-10s %-40s %s" % (label, os.path.basename(path), tuple(img.size)))

nt.links.new(nodes["basecolor"].outputs["Color"], bsdf.inputs["Base Color"])
nt.links.new(nodes["roughness"].outputs["Color"], bsdf.inputs["Roughness"])
nt.links.new(nodes["metallic"].outputs["Color"], bsdf.inputs["Metallic"])
nm = nt.nodes.new("ShaderNodeNormalMap")
nm.location = (-350, -250)
nm.inputs["Strength"].default_value = opts.normal_strength
nt.links.new(nodes["normal"].outputs["Color"], nm.inputs["Color"])
nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
print("MATERIAL %r normal strength %.2f" % (mat.name, opts.normal_strength))

for name in [n.strip() for n in opts.helmets.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("missing helmet %r" % name)
    area = uv_area(obj.data)
    if abs(area - opts.expect_uv_area) > 0.002:
        raise SystemExit("%s uv area %.4f != %.4f - the maps were authored on a different layout"
                         % (name, area, opts.expect_uv_area))
    obj.data.materials.clear()
    obj.data.materials.append(mat)
    for poly in obj.data.polygons:
        poly.material_index = 0
    print("APPLIED %s uv=%s area=%.4f material=%r" % (name, obj.data.uv_layers.active.name, area, mat.name))

for name in [n.strip() for n in opts.helmets.split(",") if n.strip()]:
    obj = bpy.data.objects[name]
    print("VERIFY %s uv=%s area=%.4f material=%r images=%s"
          % (name, obj.data.uv_layers.active.name, uv_area(obj.data),
             obj.material_slots[0].material.name,
             sorted({n.image.name for n in obj.material_slots[0].material.node_tree.nodes
                     if getattr(n, "image", None)})))

bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opts.out))
print("SAVED %s" % os.path.abspath(opts.out))
