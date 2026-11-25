"""Street-furniture + plant kit for the WB lab placers and the viewer: one GLB per piece + kit-manifest.json.

  blender --background --factory-startup --threads 4 --python scripts/blender/street_furniture_kit.py --
      --out A:/ZomberaTemp/street-furniture-kit [--preview] [--only NAME,NAME]

Lights, grates, planters: Condran_Game_Ready FBXs only (user seq 6312), broken image paths relinked from their
Textures/ folder, kept at source scale. Power poles and plants are built new (power_pole_kit.py, plant_kit.py).
Frame: glTF Y-up, pivot at the ground centre of the footprint (Blender x, y, z -> glTF x, z, -y).
"""

import glob
import json
import os
import sys

import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cliff_kit_preview as ckp  # noqa: E402
import plant_kit as plk  # noqa: E402
import power_pole_kit as ppk  # noqa: E402

READY = "A:/Condran_Game_Assets/Condran_Game_Ready/Props"
MAX_TEX = 1024
LIGHTS = (("StreetEquipment/Lighting", "street_light", ("CurvedArmStreetLamp", "TwinArmStreetLamp",
                                                         "GlobeStreetLamp", "OrnateLampPost")),
          ("StreetEquipment/Lighting", "traffic_light", ("PoleMountedTrafficLight", "FrontFacingTrafficLight",
                                                          "AngledHeadTrafficLight")),
          ("StreetEquipment/Lighting", "bollard_light", ("CylinderBollardLight", "GlassTopBollardLight")),
          ("GreenEnergy/Lighting", "street_light", ("SolarLampPost",)),
          ("Furniture/Barriers", "tree_grate", ("SquareTreeGrate", "TreeGrateGuard")),
          ("Furniture/Planters", "planter", ("OvalPlanter",)),
          ("Decor/Planters", "planter", ("CallaBlackBowlPlanter", "StonePlanterStand", "PlasticFlowers",
                                         "SunflowerRoundVase", "FlowerWallPictures")))
# Game_Ready sources are under real size: placers and Unity apply place_scale = real_height_m / size_m[1] (P3 11-25)
REAL_HEIGHT = {"SM_CurvedArmStreetLamp": 9.0, "SM_TwinArmStreetLamp": 10.0, "SM_GlobeStreetLamp": 4.5,
               "SM_OrnateLampPost": 4.5, "SM_SolarLampPost": 6.0, "SM_PoleMountedTrafficLight": 4.5,
               "SM_FrontFacingTrafficLight": 3.5, "SM_AngledHeadTrafficLight": 3.5, "SM_CylinderBollardLight": 1.0,
               "SM_GlassTopBollardLight": 1.0, "SM_OvalPlanter": 0.6, "SM_StonePlanterStand": 0.9}
INDOOR = {"SM_PlasticFlowers", "SM_SunflowerRoundVase", "SM_CallaBlackBowlPlanter", "SM_FlowerWallPictures"}
TEX_ROLES = (("basecolor", "BaseColor"), ("albedo", "BaseColor"), ("diffuse", "BaseColor"),
             ("normal", "Normal"), ("rough", "Roughness"))


def gltf(p):
    return [round(p[0], 3) + 0.0, round(p[2], 3) + 0.0, round(-p[1], 3) + 0.0]


def import_fbx(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    lods = [o for o in new if o.type == "MESH" and "_LOD" in o.name.upper() and not o.name.upper().endswith("LOD0")]
    for o in [o for o in new if o.type != "MESH"] + lods:  # empties/armatures/cameras and LOD1+ copies
        bpy.data.objects.remove(o)
    return [o for o in new if o.name in bpy.data.objects and o.type == "MESH"]


def join(name, objs):
    """Bake world transforms into the meshes and join them into one object called name."""
    for o in objs:
        o.data = o.data.copy()
        mw = o.matrix_world.copy()
        o.parent = None
        o.data.transform(mw)
        o.matrix_world.identity()
    keep = objs[0]
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=keep, selected_editable_objects=objs):
            bpy.ops.object.join()
    keep.name = keep.data.name = name
    return keep


def ground_pivot(obj):
    """Move the footprint centre to x=y=0 and the base to z=0."""
    co = np.empty(len(obj.data.vertices) * 3, np.float32)
    obj.data.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    lo, hi = co.min(0), co.max(0)
    co = co - [(lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, lo[2]]
    obj.data.vertices.foreach_set("co", co.ravel())
    obj.data.update()


def tri_count(obj):
    obj.data.calc_loop_triangles()
    return len(obj.data.loop_triangles)


def _loaded(img):
    return img.has_data or len(img.pixels) > 0  # has_data stays False until the pixels are first read


def relink_images(obj, tex_dir):
    """Point images whose file is missing at Textures/T_<Name>_n_<Role>.*; unlink what still has no data."""
    for mat in {m for m in obj.data.materials if m and m.use_nodes}:
        for node in [n for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image]:
            img = node.image
            if not _loaded(img):
                key = next((r for k, r in TEX_ROLES if k in img.name.lower()), None)
                hits = glob.glob(os.path.join(tex_dir, "*_%s.*" % key)) if key else []
                if hits:
                    img.filepath = hits[0]
                    img.reload()
                    if key != "BaseColor":
                        img.colorspace_settings.name = "Non-Color"
            if not _loaded(img):
                for link in list(node.outputs[0].links):
                    mat.node_tree.links.remove(link)
                continue
            if max(img.size) > MAX_TEX:
                f = MAX_TEX / max(img.size)
                img.scale(max(1, int(img.size[0] * f)), max(1, int(img.size[1] * f)))


def flat_material(name, rgb):
    mat = ckp._material(name, tuple(float(c) for c in rgb))
    mat.node_tree.nodes.get("Principled BSDF").inputs["Roughness"].default_value = 0.85
    return mat


def export_glb(obj, out_dir):
    for o in bpy.context.scene.objects:
        o.select_set(o == obj)
    bpy.context.view_layer.objects.active = obj
    path = os.path.join(out_dir, obj.name + ".glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True,
                              export_apply=True, export_image_format="JPEG", export_jpeg_quality=85,
                              export_materials="EXPORT", export_animations=False)
    return os.path.basename(path)


def size_of(obj):
    co = np.empty(len(obj.data.vertices) * 3, np.float32)
    obj.data.vertices.foreach_get("co", co)
    ext = np.ptp(co.reshape(-1, 3), 0)
    return [round(float(ext[0]), 3), round(float(ext[2]), 3), round(float(ext[1]), 3)]  # glTF x, y(up), z


def entry(obj, role, glb, source, **extra):
    e = {"name": obj.name, "kind": obj.name, "role": role, "glb": glb, "size_m": size_of(obj),
         "tris": tri_count(obj), "source": source, "outdoor": obj.name not in INDOOR}
    h = e["size_m"][1]
    e["real_height_m"] = REAL_HEIGHT.get(obj.name, h)
    e["place_scale"] = round(e["real_height_m"] / h, 4)
    e.update(extra)
    return e


def build_game_ready(folder, role, name, out_dir):
    src = os.path.join(READY, folder, name, "SM_%s.fbx" % name)
    obj = join("SM_" + name, import_fbx(src))
    relink_images(obj, os.path.join(READY, folder, name, "Textures"))
    ground_pivot(obj)
    return obj, entry(obj, role, export_glb(obj, out_dir), src)


def build_new(name, role, builder, mats, source, out_dir):
    obj, attach, extras = builder(name, bpy.context.scene.collection, mats)
    glb = export_glb(obj, out_dir)
    more = {"wire_attach": [{"id": i, "pos": gltf(p)} for i, p in attach]} if attach else {}
    return obj, entry(obj, role, glb, source, **more, **{k: gltf(v) for k, v in extras.items()})


def self_test(pieces):
    """Every piece exported and non-empty, poles carry 4+ attach points, hedge snap ends span the segment."""
    errs = []
    for p in pieces:
        if not os.path.isfile(p["glb_path"]) or os.path.getsize(p["glb_path"]) < 1000:
            errs.append("%s: glb missing/empty" % p["name"])
        if not p["place_scale"] > 0:
            errs.append("%s: place_scale %s" % (p["name"], p["place_scale"]))
        if p["tris"] <= 0 or min(p["size_m"]) <= 0:
            errs.append("%s: empty mesh" % p["name"])
        if p["role"] == "power_pole" and len(p.get("wire_attach", [])) < 4:
            errs.append("%s: %d attach points" % (p["name"], len(p.get("wire_attach", []))))
        if p["role"] == "hedge" and abs(abs(p["snap_end_b"][2] - p["snap_end_a"][2]) - p["size_m"][2]) > 1e-3:
            errs.append("%s: snap ends do not span the segment" % p["name"])
    return errs


def jobs():
    for folder, role, names in LIGHTS:
        for name in names:
            yield "SM_" + name, lambda out, f=folder, r=role, n=name: build_game_ready(f, r, n, out)
    for name, builder in ppk.POLES:
        yield name, lambda out, n=name, b=builder: build_new(n, "power_pole", b, MATS["pole"],
                                                             "scripts/blender/power_pole_kit.py", out)
    for name, role, builder in plk.PLANTS:
        yield name, lambda out, n=name, r=role, b=builder: build_new(n, r, b, MATS["plant"],
                                                                     "scripts/blender/plant_kit.py", out)


MATS = {}


def render_sheet(built, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    sc, cam, label = ckp._setup()
    paths = []
    for name, role, obj in built:
        for o in sc.objects:
            if o.type == "MESH":
                o.hide_render = o is not obj
        ckp._frame(cam, [obj], (-1.0, -1.0, 0.35), ckp.TILE[0] / ckp.TILE[1])
        s = cam.data.ortho_scale
        label.data.body = "%s\n%s  %d tris" % (name[3:] if name.startswith("SM_") else name, role, tri_count(obj))
        label.data.size = s * 0.045
        label.location = (-s * 0.48, s / (ckp.TILE[0] / ckp.TILE[1]) * 0.48, -1.0)
        paths.append(os.path.join(out_dir, "tile_%s.png" % name))
        ckp._render(sc, paths[-1], ckp.TILE)
    sheet = os.path.join(out_dir, "street-furniture-kit-sheet.png")
    ckp.COLS = 7
    ckp._composite(paths, [], sheet)
    print("SHEET", sheet)


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = argv[argv.index("--out") + 1] if "--out" in argv else "A:/ZomberaTemp/street-furniture-kit"
    only = set(argv[argv.index("--only") + 1].split(",")) if "--only" in argv else None
    return out, "--preview" in argv, only


def main():
    out_dir, want_preview, only = parse_args()
    os.makedirs(out_dir, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    MATS["pole"] = {k: flat_material("M_PowerPole_" + k.title(), rgb) for k, rgb in ppk.MATS.items()}
    MATS["plant"] = {k: flat_material("M_Plant_" + k.title().replace("_", ""), rgb) for k, rgb in plk.MATS.items()}
    pieces, built = [], []
    for name, job in jobs():
        if only and name not in only:
            continue
        obj, e = job(out_dir)
        e["glb_path"] = os.path.join(out_dir, e["glb"])
        pieces.append(e)
        built.append((obj.name, e["role"], obj))
        print("PIECE %-34s %-13s tris=%-6d size=%s" % (e["name"], e["role"], e["tris"], e["size_m"]))
    errs = self_test(pieces)
    for p in pieces:
        del p["glb_path"]
    with open(os.path.join(out_dir, "kit-manifest.json"), "w") as fh:
        json.dump({"kit": "street-furniture", "status": "built",
                   "frame": "glTF Y-up; pivot at ground centre of the footprint; power-pole crossarm along local X, "
                            "wire line along local Z (spans run +Z/-Z); wire_attach in local metres; hedge snaps end to end on snap_end_a/b; "
                            "place at uniform place_scale (GLBs stay source size; attach/snap points scale with it); "
                            "outdoor=false pieces are indoor decor",
                   "pieces": pieces}, fh, indent=1)
    print("SELF_TEST %s %s" % ("PASS" if not errs else "FAIL", "; ".join(errs)))
    print("KIT_PIECES=%d KIT_OUT=%s" % (len(pieces), out_dir))
    if want_preview:
        render_sheet(built, os.path.join(out_dir, "preview"))
    if errs:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
