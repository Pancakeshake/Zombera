"""Apply shared materials to copies and render before/after + bakery variants."""
import json
import math
import os
import sys

import bpy
from mathutils import Vector

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
SHARED = json.load(open(os.path.join(OUT, "shared-materials.json"), encoding="utf-8"))
ROWS = SHARED["rows"]
PROPS = [
    ("TwinHeadStreetLamp", r"StreetEquipment\Lighting\TwinHeadStreetLamp"),
    ("AngledHeadTrafficLight", r"StreetEquipment\Lighting\AngledHeadTrafficLight"),
    ("FrontFacingTrafficLight", r"StreetEquipment\Lighting\FrontFacingTrafficLight"),
    ("BusStopShelter", r"StreetEquipment\Outdoor\BusStopShelter"),
    ("CurvedSlatReceptionDesk", r"OfficeFurniture\Tables\CurvedSlatReceptionDesk"),
    ("WoodSlatReceptionDesk", r"OfficeFurniture\Tables\WoodSlatReceptionDesk"),
    ("RoundReceptionCounter", r"OfficeFurniture\Tables\RoundReceptionCounter"),
    ("WoodDoorSideboard", r"OfficeFurniture\Storage\WoodDoorSideboard"),
    ("TieredMetalShelf", r"Decor\Storage\TieredMetalShelf"),
    ("AtmMachine", r"MallEquipment\Electronics\AtmMachine"),
]
ROOT = r"A:\Condran_Game_Assets\Condran_Cleaned_Models"
BAKERY = r"A:\Zombera\artifacts\prop-bake\_provenance\bakery-proxy"
if not os.path.isfile(os.path.join(BAKERY, "report.json")):
    BAKERY = BAKERY + "-v1"
BY_NAME = {s["name"]: s for s in SHARED["shared"]}
MADE = {}


def mat_name(rec, uv, normal):
    return rec["name"] + "|" + uv + "|" + (normal or "")


def shared_mat(rec, uv="UVMap", normal=None):
    key = mat_name(rec, uv, normal)
    if key in MADE:
        return MADE[key]
    m = bpy.data.materials.new(key)
    m.use_nodes = True
    nt = m.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    params = rec["params"]
    p.inputs["Base Color"].default_value = (*params["base_color"][:3], 1.0)
    if params.get("roughness") is not None:
        p.inputs["Roughness"].default_value = float(params["roughness"])
    p.inputs["Metallic"].default_value = 0.0
    p.inputs["Alpha"].default_value = float(params.get("alpha") or 1.0)
    if rec["flags"].get("glass") or rec["flags"].get("translucent"):
        if hasattr(m, "surface_render_method"):
            m.surface_render_method = 'BLENDED'
        if hasattr(m, "blend_method"):
            m.blend_method = 'BLEND'
    tex = rec.get("textures") or []
    if rec["family"] == "Textured":
        uvnode = nt.nodes.new('ShaderNodeUVMap')
        uvnode.uv_map = uv
        for t in tex:
            path = t.get("path")
            if not path or not os.path.isfile(path):
                continue
            img = bpy.data.images.load(path, check_existing=False)
            img.colorspace_settings.name = ('Non-Color' if t.get("role") in ("Normal", "Roughness") else 'sRGB')
            node = nt.nodes.new('ShaderNodeTexImage')
            node.image = img
            node.location = (-400, -220 * len(nt.nodes))
            role = t.get("role") or ""
            if "BaseColor" in role:
                nt.links.new(node.outputs["Color"], p.inputs["Base Color"])
            elif "Roughness" in role:
                nt.links.new(node.outputs["Color"], p.inputs["Roughness"])
            elif "Normal" in role:
                nm = nt.nodes.new('ShaderNodeNormalMap')
                nt.links.new(node.outputs["Color"], nm.inputs["Color"])
                nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
            nt.links.new(uvnode.outputs["UV"], node.inputs["Vector"])
    if normal:
        img = bpy.data.images.load(normal, check_existing=False)
        img.colorspace_settings.name = 'Non-Color'
        node = nt.nodes.new('ShaderNodeTexImage')
        node.image = img
        uvnode = nt.nodes.new('ShaderNodeUVMap')
        uvnode.uv_map = "UVMap"
        nt.links.new(uvnode.outputs["UV"], node.inputs["Vector"])
        nm = nt.nodes.new('ShaderNodeNormalMap')
        nt.links.new(node.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    MADE[key] = m
    return m


def json_material(data, rec, rel):
    m = bpy.data.materials.new(rec["name"])
    m.use_nodes = True
    nt = m.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    p.inputs["Base Color"].default_value = (*rec.get("base_color", [1, 1, 1, 1])[:3], 1.0)
    if rec.get("roughness") is not None:
        p.inputs["Roughness"].default_value = float(rec["roughness"])
    p.inputs["Metallic"].default_value = 0.0
    p.inputs["Alpha"].default_value = float(rec.get("alpha") or 1.0)
    if rec.get("glass") or rec.get("translucent"):
        if hasattr(m, "surface_render_method"):
            m.surface_render_method = 'BLENDED'
        if hasattr(m, "blend_method"):
            m.blend_method = 'BLEND'
    uv = nt.nodes.new('ShaderNodeUVMap')
    uv.uv_map = "UVMap"
    for t in rec.get("textures") or []:
        path = os.path.join(ROOT, rel, "Textures", t.get("file", ""))
        if not os.path.isfile(path):
            continue
        img = bpy.data.images.load(path, check_existing=False)
        img.colorspace_settings.name = t.get("colorspace", 'sRGB')
        node = nt.nodes.new('ShaderNodeTexImage')
        node.image = img
        nt.links.new(uv.outputs["UV"], node.inputs["Vector"])
        role = t.get("role") or ""
        if "BaseColor" in role:
            nt.links.new(node.outputs["Color"], p.inputs["Base Color"])
        elif "Roughness" in role:
            nt.links.new(node.outputs["Color"], p.inputs["Roughness"])
        elif "Normal" in role:
            nm = nt.nodes.new('ShaderNodeNormalMap')
            nt.links.new(node.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    return m


def setup(size=1024, game=False):
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x = 1024
    scene.render.resolution_y = 576 if game else 1024
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = 'PNG'
    scene.view_settings.view_transform = 'Standard'
    scene.world = bpy.data.worlds.new("sm_world")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.42, 0.44, 0.47, 1)
    bg.inputs[1].default_value = 0.7
    sun = bpy.data.lights.new("sm_sun", 'SUN')
    sun.energy = 2.0
    sun.angle = math.radians(12)
    so = bpy.data.objects.new("sm_sun", sun)
    scene.collection.objects.link(so)
    so.rotation_euler = (math.radians(52), 0, math.radians(38))
    fill = bpy.data.lights.new("sm_fill", 'AREA')
    fill.energy = 140
    fill.size = 3
    fo = bpy.data.objects.new("sm_fill", fill)
    scene.collection.objects.link(fo)
    fo.location = (2, -3, 3)
    fo.rotation_euler = (math.radians(60), 0, math.radians(-30))


def camera(objs, yaw=35, pitch=18, dist_mul=1.28, game=False):
    pts = [ob.matrix_world @ Vector(c) for ob in objs for c in ob.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    target = (lo + hi) / 2
    radius = (hi - lo).length / 2
    cam = bpy.data.objects.get("sm_cam")
    if cam is None:
        cd = bpy.data.cameras.new("sm_cam")
        cam = bpy.data.objects.new("sm_cam", cd)
        bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    cam.data.lens = 50 if not game else 24
    direction = Vector((math.sin(math.radians(yaw)) * math.cos(math.radians(pitch)),
                        -math.cos(math.radians(yaw)) * math.cos(math.radians(pitch)),
                        math.sin(math.radians(pitch))))
    dist = radius / math.tan(math.radians(36.0)) * dist_mul if not game else 25.3774
    cam.location = target + direction * dist
    cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()


def shoot(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDER", path, flush=True)


def hide(objs, h):
    for ob in objs:
        ob.hide_render = h
        ob.hide_set(h)
        ob.hide_viewport = h


def render_pass():
    rows_by_prop = {}
    for r in ROWS:
        rows_by_prop.setdefault(r["prop"], {})[r["original"]] = r["shared"]
    for name, rel in PROPS:
        d = os.path.join(OUT, name)
        fbx = os.path.join(d, "SM_%s.fbx" % name)
        bpy.ops.wm.read_factory_settings(use_empty=True)
        MADE.clear()
        bpy.ops.import_scene.fbx(filepath=fbx)
        objs = [o for o in bpy.data.objects if o.type == 'MESH']
        data = json.load(open(os.path.join(ROOT, rel, name + ".json"), encoding="utf-8"))
        jm = {m["name"]: m for m in data.get("materials", [])}
        for ob in objs:
            old = [s.material.name if s.material else "" for s in ob.material_slots]
            uniq, remap = [], []
            for nm in old:
                rec = jm.get(nm)
                if rec is None:
                    remap.append(0)
                    continue
                if nm not in uniq:
                    uniq.append(nm)
                remap.append(uniq.index(nm))
            mats = [json_material(data, jm[n], rel) for n in uniq]
            oldf = [p.material_index for p in ob.data.polygons]
            ob.data.materials.clear()
            for m in mats:
                ob.data.materials.append(m)
            for p, oi in zip(ob.data.polygons, oldf):
                p.material_index = remap[oi] if oi < len(remap) else 0
        setup()
        camera(objs)
        shoot(os.path.join(d, "original.png"))
        mapping = rows_by_prop.get(name, {})
        for ob in objs:
            old = [s.material.name if s.material else "" for s in ob.material_slots]
            uniq = []
            remap = []
            for nm in old:
                sn = mapping.get(nm) or mapping.get(nm.rsplit(".", 1)[0])
                rec = BY_NAME.get(sn)
                if rec is None:
                    remap.append(0)
                    continue
                if sn not in uniq:
                    uniq.append(sn)
                remap.append(uniq.index(sn))
            mats = [shared_mat(BY_NAME[s]) for s in uniq]
            oldf = [p.material_index for p in ob.data.polygons]
            ob.data.materials.clear()
            for m in mats:
                ob.data.materials.append(m)
            for p, oi in zip(ob.data.polygons, oldf):
                p.material_index = remap[oi] if oi < len(remap) else 0
        shoot(os.path.join(d, "shared.png"))
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(d, "%s_shared.blend" % name),
                                    check_existing=False)
        print("APPLIED", name, len(objs), flush=True)


def make_atlas():
    m = bpy.data.materials.new("SM_Atlas")
    m.use_nodes = True
    nt = m.node_tree
    p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    for key, cs in (("basecolor", 'sRGB'), ("roughness", 'Non-Color'),
                    ("normal", 'Non-Color')):
        path = os.path.join(BAKERY, "bakery-display-case-021_%s.png" % key)
        img = bpy.data.images.load(path, check_existing=False)
        img.colorspace_settings.name = cs
        node = nt.nodes.new('ShaderNodeTexImage')
        node.image = img
        uv = nt.nodes.new('ShaderNodeUVMap')
        uv.uv_map = "UVMap"
        nt.links.new(uv.outputs["UV"], node.inputs["Vector"])
        if key == "basecolor":
            nt.links.new(node.outputs["Color"], p.inputs["Base Color"])
        elif key == "roughness":
            nt.links.new(node.outputs["Color"], p.inputs["Roughness"])
        else:
            nm = nt.nodes.new('ShaderNodeNormalMap')
            nt.links.new(node.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
    return m


def bakery():
    d = os.path.join(OUT, "bakery")
    os.makedirs(d, exist_ok=True)
    report = json.load(open(os.path.join(BAKERY, "report.json"), encoding="utf-8"))
    source = os.path.join(BAKERY, "bakery-display-case-021_source.blend")
    rows = {r["original"]: r["shared"] for r in ROWS if r["prop"] == "bakery"}
    # A baked
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(BAKERY, "bakery-display-case-021.fbx"))
    objs = [o for o in bpy.data.objects if o.type == 'MESH']
    atlas = make_atlas()
    gmat = bpy.data.materials.new("SM_Glass")
    gmat.use_nodes = True
    gp = next(n for n in gmat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    gp.inputs["Base Color"].default_value = (0.0, 0.008, 0.0, 1.0)
    gp.inputs["Alpha"].default_value = 0.15
    gp.inputs["Roughness"].default_value = 0.05
    gp.inputs["Metallic"].default_value = 0.0
    if hasattr(gmat, "surface_render_method"):
        gmat.surface_render_method = 'BLENDED'
    for ob in objs:
        mats = [s.material.name if s.material else "" for s in ob.material_slots]
        is_glass = any("glass" in m.lower() for m in mats)
        ob.data.materials.clear()
        ob.data.materials.append(gmat if is_glass else atlas)
        for p in ob.data.polygons:
            p.material_index = 0
    setup()
    for view, args in (("whole", (30, 18, 2.6, False)),
                       ("game", (30, 50, 1.0, True)),
                       ("closeup", (30, 35, 1.1, False))):
        camera(objs, *args)
        shoot(os.path.join(d, "a-%s.png" % view))
    # B shared and C hybrid
    for variant in ("b", "c"):
        bpy.ops.wm.open_mainfile(filepath=source)
        MADE.clear()
        low = [o for o in bpy.data.objects if o.type == 'MESH']
        if variant == "b":
            for ob in low:
                old = [s.material.name if s.material else "" for s in ob.material_slots]
                # SRC_n slots are in source-material order
                uniq, remap = [], []
                for i, slot in enumerate(ob.material_slots):
                    orig = report["source_materials"][i]["original_name"]
                    sn = rows.get(orig)
                    if sn not in uniq:
                        uniq.append(sn)
                    remap.append(uniq.index(sn))
                mats = []
                for sn in uniq:
                    rec = BY_NAME[sn]
                    textured = rec["family"] == "Textured"
                    mats.append(shared_mat(rec, "UVTile" if textured else "UVMap"))
                oldf = [p.material_index for p in ob.data.polygons]
                ob.data.materials.clear()
                for m in mats:
                    ob.data.materials.append(m)
                for p, oi in zip(ob.data.polygons, oldf):
                    p.material_index = remap[oi] if oi < len(remap) else 0
        else:
            atlas = make_atlas()
            for ob in low:
                flat_idx = {}
                uniq = [atlas]
                remap = []
                for i, slot in enumerate(ob.material_slots):
                    sm = report["source_materials"][i]
                    rec = BY_NAME[rows[sm["original_name"]]]
                    if rec["family"] == "Textured":
                        remap.append(0)
                        continue
                    key = rec["name"]
                    if key not in flat_idx:
                        flat_idx[key] = len(uniq)
                        uniq.append(shared_mat(rec, "UVMap",
                                               os.path.join(BAKERY, "bakery-display-case-021_normal.png")))
                    remap.append(flat_idx[key])
                oldf = [p.material_index for p in ob.data.polygons]
                ob.data.materials.clear()
                for m in uniq:
                    ob.data.materials.append(m)
                for p, oi in zip(ob.data.polygons, oldf):
                    p.material_index = remap[oi] if oi < len(remap) else 0
        setup()
        for view, args in (("whole", (30, 18, 2.6, False)),
                           ("game", (30, 50, 1.0, True)),
                           ("closeup", (30, 35, 1.1, False))):
            camera(low, *args)
            shoot(os.path.join(d, "%s-%s.png" % (variant, view)))
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(d, "bakery_%s_shared.blend" % variant),
                                    check_existing=False)
    # original high poly, last
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=report["source"])
    objs = [o for o in bpy.data.objects if o.type == 'MESH']
    setup()
    for view, args in (("whole", (30, 18, 2.6, False)),
                       ("game", (30, 50, 1.0, True)),
                       ("closeup", (30, 35, 1.1, False))):
        camera(objs, *args)
        shoot(os.path.join(d, "original-%s.png" % view))


if __name__ == "__main__":
    if "pass" in sys.argv:
        render_pass()
    if "bakery" in sys.argv:
        bakery()
