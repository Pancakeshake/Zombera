"""Bakery A/C v2: fixed references, fixed cameras, no glass normal map."""
import json
import math
import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
TAG = os.environ.get("SM_TAG", "v5")
BASE = os.environ.get("SM_BASE", r"A:\Zombera\artifacts\prop-bake\_provenance\bakery-proxy-" + TAG)
if not os.path.isfile(os.path.join(BASE, "report.json")):
    BASE = r"A:\Zombera\artifacts\prop-bake\_provenance\bakery-proxy-v5"
D = os.path.join(OUT, "bakery-v3-" + TAG)
os.makedirs(D, exist_ok=True)
REPORT = json.load(open(os.path.join(BASE, "report.json"), encoding="utf-8"))
MATS = REPORT["source_materials"]


def srgb(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def lab(rgb):
    r, g, b = (srgb(max(0, min(1, v))) for v in rgb[:3])
    x = (r * .4124 + g * .3576 + b * .1805) / .95047
    y = (r * .2126 + g * .7152 + b * .0722)
    z = (r * .0193 + g * .1192 + b * .9505) / 1.08883
    f = lambda t: t ** (1 / 3) if t > .008856 else 7.787 * t + 16 / 116
    fx, fy, fz = f(x), f(y), f(z)
    return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz))


def de(a, b):
    L1, a1, b1 = lab(a)
    L2, a2, b2 = lab(b)
    C1, C2 = math.hypot(a1, b1), math.hypot(a2, b2)
    Cb = (C1 + C2) / 2
    G = .5 * (1 - math.sqrt(Cb ** 7 / (Cb ** 7 + 25 ** 7))) if Cb else 0
    A1, A2 = a1 * (1 + G), a2 * (1 + G)
    C1p, C2p = math.hypot(A1, b1), math.hypot(A2, b2)
    h1 = math.degrees(math.atan2(b1, A1)) % 360
    h2 = math.degrees(math.atan2(b2, A2)) % 360
    dL, dC = L2 - L1, C2p - C1p
    dh = h2 - h1
    if C1p * C2p == 0:
        dh = 0
    elif dh > 180:
        dh -= 360
    elif dh < -180:
        dh += 360
    dH = 2 * math.sqrt(C1p * C2p) * math.sin(math.radians(dh / 2))
    Lp, Cp = (L1 + L2) / 2, (C1p + C2p) / 2
    hp = (h1 + h2) / 2
    if C1p * C2p and abs(h1 - h2) > 180:
        hp = (h1 + h2 + 360) / 2 if h1 + h2 < 360 else (h1 + h2 - 360) / 2
    T = (1 - .17 * math.cos(math.radians(hp - 30)) + .24 * math.cos(math.radians(2 * hp))
         + .32 * math.cos(math.radians(3 * hp + 6)) - .20 * math.cos(math.radians(4 * hp - 63)))
    th = 30 * math.exp(-((hp - 275) / 25) ** 2)
    Rc = 2 * math.sqrt(Cp ** 7 / (Cp ** 7 + 25 ** 7)) if Cp else 0
    Sl = 1 + .015 * (Lp - 50) ** 2 / math.sqrt(20 + (Lp - 50) ** 2)
    Sc, Sh = 1 + .045 * Cp, 1 + .015 * Cp * T
    return math.sqrt((dL / Sl) ** 2 + (dC / Sc) ** 2 + (dH / Sh) ** 2
                     - math.sin(math.radians(2 * th)) * Rc * (dC / Sc) * (dH / Sh))


def family(rec):
    if rec["glass"]:
        return "Glass"
    L, a, b = lab(rec["base"])
    C = math.hypot(a, b)
    h = math.degrees(math.atan2(b, a)) % 360
    if L < 22:
        return "Black"
    if C < 12:
        return "White" if L > 82 else ("Metal" if (rec["rough"] or 1) < .35 and L < 75 else "Grey")
    if 15 <= h <= 65 and C > 10 and L < 80:
        return "Wood"
    return "Red" if h < 20 or h > 340 else "Colour"


# bakery-only shared set: flat clusters to the running centre (no transitive chains)
flat = [m for m in MATS if not any(t.get("role") and "BaseColor" in t.get("role", "")
                                   and (t.get("extracted_path") or t.get("source_path"))
                                   for t in m.get("textures", []))]
textured = [m for m in MATS if m not in flat]
clusters = []
for m in flat:
    fixed = m.get("fixed") or m.get("initial") or {}
    rec = {"base": fixed.get("base_color") or [1, 1, 1, 1],
           "rough": fixed.get("roughness"), "alpha": fixed.get("alpha", 1),
           "glass": bool(m.get("glass")), "translucent": bool(m.get("translucent")),
           "cutout": bool(m.get("cutout"))}
    for c in clusters:
        if (c["glass"], c["translucent"], c["cutout"]) != \
                (rec["glass"], rec["translucent"], rec["cutout"]):
            continue
        if abs((c["rough"] or 0) - (rec["rough"] or 0)) > .1:
            continue
        if abs((c["alpha"] or 1) - (rec["alpha"] or 1)) > .05:
            continue
        if de(c["base"], rec["base"]) <= 3:
            w = c["area"] + (m.get("low_area_m2") or 0)
            c["base"] = [(c["base"][k] * c["area"] + rec["base"][k]
                          * (m.get("low_area_m2") or 0)) / max(1e-9, w) for k in range(3)]
            c["area"] = w
            c["members"].append(m["original_name"])
            break
    else:
        clusters.append({"base": rec["base"][:3], "rough": rec["rough"],
                         "alpha": rec["alpha"], "glass": rec["glass"],
                         "translucent": rec["translucent"], "cutout": rec["cutout"],
                         "area": m.get("low_area_m2") or 0,
                         "members": [m["original_name"]]})
counts = {}
mapping = {}
for c in clusters:
    fam = family(c)
    counts[fam] = counts.get(fam, 0) + 1
    name = "M_Shared_%s_%02d" % (fam, counts[fam])
    rec = {"name": name, "family": "Flat", "params": {
        "base_color": c["base"], "roughness": c["rough"], "alpha": c["alpha"],
        "metallic": 0.0}, "flags": {"glass": c["glass"],
        "translucent": c["translucent"], "cutout": c["cutout"]}, "textures": []}
    for mem in c["members"]:
        mapping[mem] = rec
for i, m in enumerate(textured, 1):
    fixed = m.get("fixed") or m.get("initial") or {}
    rec = {"name": "M_Shared_Tex_%02d" % i, "family": "Textured", "params": {
        "base_color": fixed.get("base_color") or [1, 1, 1, 1],
        "roughness": fixed.get("roughness"), "alpha": fixed.get("alpha", 1),
        "metallic": 0.0}, "flags": {"glass": bool(m.get("glass")),
        "translucent": False, "cutout": bool(m.get("cutout"))},
        "textures": [{"role": t.get("role"), "path": t.get("extracted_path") or t.get("source_path")}
                     for t in m.get("textures", [])]}
    mapping[m["original_name"]] = rec

MADE = {}


def mat(rec, uv="UVMap", normal=None):
    key = rec["name"] + "|" + uv + "|" + (normal or "")
    if key in MADE:
        return MADE[key]
    m = bpy.data.materials.new(key)
    m.use_nodes = True
    nt = m.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    p.inputs["Base Color"].default_value = (*rec["params"]["base_color"][:3], 1)
    p.inputs["Roughness"].default_value = float(rec["params"].get("roughness") or .5)
    p.inputs["Metallic"].default_value = 0
    p.inputs["Alpha"].default_value = float(rec["params"].get("alpha") or 1)
    if rec["flags"]["glass"] or rec["flags"]["translucent"]:
        if hasattr(m, "surface_render_method"):
            m.surface_render_method = 'BLENDED'
        if hasattr(m, "blend_method"):
            m.blend_method = 'BLEND'
    if rec["family"] == "Textured":
        uvn = nt.nodes.new('ShaderNodeUVMap')
        uvn.uv_map = uv
        for t in rec["textures"]:
            path = t.get("path")
            if not path or not os.path.isfile(path):
                continue
            img = bpy.data.images.load(path, check_existing=False)
            img.colorspace_settings.name = 'Non-Color' if t.get("role") in ("Normal", "Roughness") else 'sRGB'
            n = nt.nodes.new('ShaderNodeTexImage')
            n.image = img
            nt.links.new(uvn.outputs["UV"], n.inputs["Vector"])
            role = t.get("role") or ""
            if "BaseColor" in role:
                nt.links.new(n.outputs["Color"], p.inputs["Base Color"])
            elif "Roughness" in role:
                nt.links.new(n.outputs["Color"], p.inputs["Roughness"])
            elif "Normal" in role:
                nm = nt.nodes.new('ShaderNodeNormalMap')
                nt.links.new(n.outputs["Color"], nm.inputs["Color"])
                nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    if normal and not rec["flags"]["glass"]:
        img = bpy.data.images.load(normal, check_existing=False)
        img.colorspace_settings.name = 'Non-Color'
        n = nt.nodes.new('ShaderNodeTexImage')
        n.image = img
        uvn = nt.nodes.new('ShaderNodeUVMap')
        uvn.uv_map = "UVMap"
        nt.links.new(uvn.outputs["UV"], n.inputs["Vector"])
        nm = nt.nodes.new('ShaderNodeNormalMap')
        nt.links.new(n.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    MADE[key] = m
    return m


def atlas():
    m = bpy.data.materials.new("A_Atlas")
    m.use_nodes = True
    nt = m.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    for key, cs in (("basecolor", 'sRGB'), ("roughness", 'Non-Color'), ("normal", 'Non-Color')):
        img = bpy.data.images.load(os.path.join(BASE, "bakery-display-case-021_%s.png" % key),
                                   check_existing=False)
        img.colorspace_settings.name = cs
        n = nt.nodes.new('ShaderNodeTexImage')
        n.image = img
        uv = nt.nodes.new('ShaderNodeUVMap')
        uv.uv_map = "UVMap"
        nt.links.new(uv.outputs["UV"], n.inputs["Vector"])
        if key == "basecolor":
            nt.links.new(n.outputs["Color"], p.inputs["Base Color"])
        elif key == "roughness":
            nt.links.new(n.outputs["Color"], p.inputs["Roughness"])
        else:
            nm = nt.nodes.new('ShaderNodeNormalMap')
            nt.links.new(n.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    return m


def glass():
    m = bpy.data.materials.new("A_Glass")
    m.use_nodes = True
    p = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    p.inputs["Base Color"].default_value = (0, .008, 0, 1)
    p.inputs["Alpha"].default_value = .15
    p.inputs["Roughness"].default_value = .05
    p.inputs["Metallic"].default_value = 0
    if hasattr(m, "surface_render_method"):
        m.surface_render_method = 'BLENDED'
    return m


def setup(res=(1024, 1024)):
    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_EEVEE'
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.resolution_percentage = 100
    sc.render.film_transparent = False
    sc.view_settings.view_transform = 'Standard'
    sc.world = bpy.data.worlds.new("B2W")
    sc.world.use_nodes = True
    sc.world.node_tree.nodes["Background"].inputs[0].default_value = (.42, .44, .47, 1)
    sc.world.node_tree.nodes["Background"].inputs[1].default_value = .7
    sun = bpy.data.lights.new("B2S", 'SUN')
    sun.energy = 2.0
    so = bpy.data.objects.new("B2S", sun)
    sc.collection.objects.link(so)
    so.rotation_euler = (math.radians(52), 0, math.radians(38))
    fill = bpy.data.lights.new("B2F", 'AREA')
    fill.energy = 140
    fill.size = 3
    fo = bpy.data.objects.new("B2F", fill)
    sc.collection.objects.link(fo)
    fo.location = (2, -3, 3)
    fo.rotation_euler = (math.radians(60), 0, math.radians(-30))


def camera(target, dist, yaw, pitch, lens, res):
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = res
    cam = sc.camera or bpy.data.objects.new("B2C", bpy.data.cameras.new("B2C"))
    if cam.name not in sc.collection.objects:
        sc.collection.objects.link(cam)
    sc.camera = cam
    cam.data.lens = lens
    d = Vector((math.sin(math.radians(yaw)) * math.cos(math.radians(pitch)),
                -math.cos(math.radians(yaw)) * math.cos(math.radians(pitch)),
                math.sin(math.radians(pitch))))
    cam.location = target + d * dist
    cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()


def shoot(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDER", path, flush=True)


def hide(objs, h):
    for o in objs:
        o.hide_render = h
        o.hide_set(h)
        o.hide_viewport = h


# fixed cameras from the ORIGINAL high source
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=REPORT["source"])
high = [o for o in bpy.data.objects if o.type == 'MESH']
pts = [o.matrix_world @ Vector(c) for o in high for c in o.bound_box]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
center = (lo + hi) / 2
radius = (hi - lo).length / 2
size = hi - lo
box_center = Vector((center.x, center.y, lo.z + .38 * size.z))
goods_center = Vector((center.x, center.y, lo.z + .58 * size.z))
CAMS = {
    "whole": (center, radius * 2.6, 30, 18, 50, (1024, 1024)),
    "game": (Vector(REPORT.get("proxy_game_bbox_m", {}).get("min", list(lo))) * 0
             + (Vector(REPORT["proxy_game_bbox_m"]["min"]) + Vector(REPORT["proxy_game_bbox_m"]["max"])) / 2,
             25.3774, 30, 50, 24, (960, 540)),
    "goods": (goods_center, radius * 1.05, 30, 28, 50, (1024, 1024)),
    "boxes": (box_center, radius * .95, 30, 28, 50, (1024, 1024)),
}

# ORIGINAL, using the same fixes as the bake
import pb_materials
records = pb_materials.classify(high)
pb_materials.apply_corrections(high, records, .2)
# Keep the FBX's own textured materials; apply_corrections already set Metallic 0
# and the roughness floor.  Rebuilding materials from JSON lost the image links.
# Embed-only images imported with a D: fbm path; relink each by its image_name.
relinked = 0
for m in MATS:
    for t in m.get("textures", []):
        path = t.get("extracted_path") or t.get("source_path")
        name = t.get("image_name")
        if not path or not name or not os.path.isfile(path):
            continue
        new = bpy.data.images.load(path, check_existing=False)
        new.reload()
        _ = new.pixels[0]
        for _matobj in bpy.data.materials:
            if not _matobj.use_nodes:
                continue
            for node in _matobj.node_tree.nodes:
                if node.type == 'TEX_IMAGE' and node.image and node.image.name == name:
                    node.image = new
                    relinked += 1
print("REFERENCE_RELINKED", relinked, flush=True)
used_images = set()
for _matobj in bpy.data.materials:
    if _matobj.use_nodes:
        for node in _matobj.node_tree.nodes:
            if node.type == 'TEX_IMAGE' and node.image:
                used_images.add(node.image)
missing = []
for img in used_images:
    if not img.has_data or (img.source == 'FILE' and not img.packed_file
                            and not os.path.isfile(bpy.path.abspath(img.filepath))):
        missing.append(img.name)
print("REFERENCE_MISSING_IMAGES", len(missing), missing[:10], flush=True)
assert not missing, "reference scene has missing images: %s" % missing
setup()
for view, (t, d, y, p, l, r) in CAMS.items():
    camera(t, d, y, p, l, r)
    shoot(os.path.join(D, "original-%s.png" % view))

# A baked from the v5 proxy FBX
bpy.ops.wm.read_factory_settings(use_empty=True)
MADE.clear()
bpy.ops.import_scene.fbx(filepath=os.path.join(BASE, "bakery-display-case-021.fbx"))
aobjs = [o for o in bpy.data.objects if o.type == 'MESH']
am = atlas()
gm = glass()
for ob in aobjs:
    isg = any("glass" in (s.material.name.lower() if s.material else "") for s in ob.material_slots)
    ob.data.materials.clear()
    ob.data.materials.append(gm if isg else am)
    for p in ob.data.polygons:
        p.material_index = 0
setup()
for view, (t, d, y, p, l, r) in CAMS.items():
    camera(t, d, y, p, l, r)
    shoot(os.path.join(D, "a-%s.png" % view))

# C hybrid from v5 source blend
src = os.path.join(BASE, "bakery-display-case-021_source.blend")
bpy.ops.wm.open_mainfile(filepath=src)
MADE.clear()
low = [o for o in bpy.data.objects if o.type == 'MESH']
glass_idx = next((i for i, m in enumerate(MATS) if m.get("glass")), None)
for ob in low:
    is_glass = "glass" in ob.name.lower()
    if not is_glass:
        is_glass = any("glass" in (s.material.name.lower() if s.material else "")
                       for s in ob.material_slots)
    if is_glass:
        for p in ob.data.polygons:
            p.material_index = glass_idx
at = atlas()
for ob in low:
    flat_idx = {}
    uniq = [at]
    remap = []
    for i, slot in enumerate(ob.material_slots):
        orig = MATS[i]["original_name"]
        rec = mapping[orig]
        if rec["family"] == "Textured":
            remap.append(0)
            continue
        if rec["name"] not in flat_idx:
            flat_idx[rec["name"]] = len(uniq)
            uniq.append(mat(rec, "UVMap", os.path.join(BASE, "bakery-display-case-021_normal.png")))
        remap.append(flat_idx[rec["name"]])
    oldf = [p.material_index for p in ob.data.polygons]
    ob.data.materials.clear()
    for m in uniq:
        ob.data.materials.append(m)
    for p, oi in zip(ob.data.polygons, oldf):
        p.material_index = remap[oi] if oi < len(remap) else 0
setup()
for view, (t, d, y, p, l, r) in CAMS.items():
    camera(t, d, y, p, l, r)
    shoot(os.path.join(D, "c-%s.png" % view))
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(D, "bakery_c_v2.blend"),
                            check_existing=False)
print("BAKERY_V2_DONE", BASE, flush=True)
