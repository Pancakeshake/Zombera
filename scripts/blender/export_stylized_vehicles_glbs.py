"""export_stylized_vehicles_glbs.py - Export all vehicles from Stylized Vehicles Pack (31)
and StylizedMilitaryVehiclesPack (25) to clean, normalized, real-world-scale, +Z-forward
Y-up glTF 2.0 (.glb) assets with embedded palette textures and glass/light materials for
Orch Game Sim and World Viewer.

Outputs:
  - artifacts/orch/gamesim-assets/vehicles/<id>.glb  (56 vehicles)
  - artifacts/orch/gamesim-assets/vehicles/catalog.json
"""
import json
import math
import os
import bpy
from mathutils import Matrix, Vector

CIV_PACK = r"A:\Zombera\Assets\Stylized Vehicles Pack"
MIL_PACK = r"A:\Zombera\Assets\StylizedMilitaryVehiclesPack"
OUT_DIR = r"A:\Zombera\artifacts\orch\gamesim-assets\vehicles"

# Target realistic road-lane widths (metres) so vehicles fit Zombera's 3.5m lanes and 2.6m stalls
# proportionally alongside 1.76m Male / 1.66m Female UMA characters.
TARGET_WIDTH_BY_PREFIX = {
    "Car":           1.84,
    "Sedan":         1.90,
    "SportCar":      1.96,
    "Jeep":          2.02,
    "MicroBus":      2.08,
    "SpecialCar":    2.04,
    "Truck":         2.45,
    "MilCar":        2.12,
    "MilTruck":      2.48,
    "MilArmored":    2.58,
    "MilFireSupport": 2.55,
    "MilTank":       3.15,
}


def load_image_cached(path):
    if not path or not os.path.exists(path):
        return None
    img = bpy.data.images.load(path, check_existing=True)
    try:
        img.pack()
    except Exception:
        pass
    return img


def rebuild_material_for_gltf(mat, tex_map):
    """Replace imported Standard materials with clean Principled BSDF materials using the
    pack's actual palette PSDs, tinted glass, and crisp headlights/brakelights/sirens."""
    nm = (mat.name if mat else "").lower()
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    def wire_tex(img_path, rough=0.45, metal=0.08):
        img = load_image_cached(img_path)
        if img:
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = img
            tex.interpolation = "Closest"
            nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        bsdf.inputs["Roughness"].default_value = rough
        bsdf.inputs["Metallic"].default_value = metal

    if "pixelcolor" in nm:
        wire_tex(tex_map.get("pixel"), rough=0.42, metal=0.10)
    elif "trucks" in nm:
        wire_tex(tex_map.get("trucks"), rough=0.58, metal=0.12)
    elif "palettesmooth" in nm:
        wire_tex(tex_map.get("palette_smooth") or tex_map.get("palette"), rough=0.35, metal=0.18)
    elif "palette" in nm:
        wire_tex(tex_map.get("palette"), rough=0.62, metal=0.12)
    elif "glass" in nm:
        bsdf.inputs["Base Color"].default_value = (0.14, 0.24, 0.34, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.14
        bsdf.inputs["Metallic"].default_value = 0.25
        if "Alpha" in bsdf.inputs:
            bsdf.inputs["Alpha"].default_value = 0.72
        mat.blend_method = "BLEND" if hasattr(mat, "blend_method") else None
    elif "headlight" in nm:
        bsdf.inputs["Base Color"].default_value = (1.0, 0.97, 0.86, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.2
        if "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (1.0, 0.95, 0.78, 1.0)
            bsdf.inputs["Emission Strength"].default_value = 0.9
    elif "brakelight" in nm:
        bsdf.inputs["Base Color"].default_value = (0.85, 0.08, 0.08, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.25
        if "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (0.95, 0.1, 0.1, 1.0)
            bsdf.inputs["Emission Strength"].default_value = 0.65
    elif "speciallight1" in nm:
        bsdf.inputs["Base Color"].default_value = (0.12, 0.45, 1.0, 1.0)
        if "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (0.12, 0.5, 1.0, 1.0)
            bsdf.inputs["Emission Strength"].default_value = 1.4
    elif "speciallight2" in nm or "speciallight" in nm:
        bsdf.inputs["Base Color"].default_value = (1.0, 0.18, 0.14, 1.0)
        if "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (1.0, 0.2, 0.12, 1.0)
            bsdf.inputs["Emission Strength"].default_value = 1.4
    elif "turnlight" in nm:
        bsdf.inputs["Base Color"].default_value = (0.98, 0.62, 0.08, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.3
    else:
        # Default fallback to main pack texture
        wire_tex(tex_map.get("pixel") or tex_map.get("palette"), rough=0.52, metal=0.1)


def detect_nose_flip_z(meshes):
    """Return True if the vehicle nose points +Y in Blender (meaning we must rotate 180 deg
    around Z so nose points -Y in Blender = +Z forward in glTF/Three.js)."""
    hy, by = [], []
    for o in meshes:
        mw = o.matrix_world
        for p in o.data.polygons:
            m = o.data.materials[p.material_index] if p.material_index < len(o.data.materials) else None
            if not m:
                continue
            mn = m.name.lower()
            cy = (mw @ p.center).y
            if "headlight" in mn:
                hy.append(cy)
            elif "brakelight" in mn:
                by.append(cy)
    if hy and by:
        return (sum(hy) / len(hy)) > (sum(by) / len(by))
    return False


def export_one_vehicle(vid, category, fleet, fbx_path, target_width, tex_map):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx_path)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        print(f"WARN no meshes in {fbx_path}")
        return None

    # Apply transforms cleanly onto mesh vertices and delete empties
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = mw
    for o in list(bpy.data.objects):
        if o.type != "MESH":
            bpy.data.objects.remove(o, do_unlink=True)

    # Check long axis & nose orientation (we want width along X, length along Y, nose at -Y -> glTF +Z)
    pts = [o.matrix_world @ v.co for o in meshes for v in o.data.vertices]
    mn = [min(p[i] for p in pts) for i in range(3)]
    mx = [max(p[i] for p in pts) for i in range(3)]
    dx, dy, dz = mx[0] - mn[0], mx[1] - mn[1], mx[2] - mn[2]

    rot_z = 0.0
    if dx > dy * 1.15:
        rot_z = math.pi * 0.5
    if rot_z != 0.0:
        rm = Matrix.Rotation(rot_z, 4, "Z")
        for o in meshes:
            o.matrix_world = rm @ o.matrix_world
        bpy.context.view_layer.update()

    if detect_nose_flip_z(meshes):
        rm = Matrix.Rotation(math.pi, 4, "Z")
        for o in meshes:
            o.matrix_world = rm @ o.matrix_world
        bpy.context.view_layer.update()

    # Normalize uniform scale to realistic road-lane width, center XY at 0, tyres on Z=0
    pts = [o.matrix_world @ v.co for o in meshes for v in o.data.vertices]
    mn = [min(p[i] for p in pts) for i in range(3)]
    mx = [max(p[i] for p in pts) for i in range(3)]
    cur_w = max(0.2, mx[0] - mn[0])
    sc = target_width / cur_w
    cx = 0.5 * (mn[0] + mx[0])
    cy = 0.5 * (mn[1] + mx[1])
    mz = mn[2]

    xform = Matrix.Diagonal((sc, sc, sc, 1.0)) @ Matrix.Translation((-cx, -cy, -mz))
    for o in meshes:
        bake = xform @ o.matrix_world
        o.data.transform(bake)
        o.matrix_world = Matrix.Identity(4)

    # Rebuild materials cleanly with embedded textures
    done_mats = set()
    for o in meshes:
        for m in o.data.materials:
            if m and m.name not in done_mats:
                rebuild_material_for_gltf(m, tex_map)
                done_mats.add(m.name)

    # Measure final exported dimensions (glTF X=width, Y=height, Z=length)
    fpts = [v.co for o in meshes for v in o.data.vertices]
    fw = round(max(p.x for p in fpts) - min(p.x for p in fpts), 2)
    fl = round(max(p.y for p in fpts) - min(p.y for p in fpts), 2)
    fh = round(max(p.z for p in fpts) - min(p.z for p in fpts), 2)
    polys = sum(len(o.data.polygons) for o in meshes)

    out_glb = os.path.join(OUT_DIR, f"{vid}.glb")
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.export_scene.gltf(
        filepath=out_glb,
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_materials="EXPORT",
        export_texcoords=True,
        export_normals=True,
        export_tangents=False,
        export_image_format="AUTO",
    )
    kb = round(os.path.getsize(out_glb) / 1024.0, 1)
    return {
        "id": vid,
        "category": category,
        "fleet": fleet,
        "width": fw,
        "length": fl,
        "height": fh,
        "polys": polys,
        "kb": kb,
    }


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    civ_tex = {"pixel": os.path.join(CIV_PACK, "Materials", "PixelColors.psd")}
    mil_tex = {
        "palette": os.path.join(MIL_PACK, "Materials", "Palette.psd"),
        "palette_smooth": os.path.join(MIL_PACK, "Materials", "PaletteSmooth.psd"),
        "trucks": os.path.join(MIL_PACK, "Materials", "Trucks.psd"),
    }

    entries = []

    # 1. All 31 Stylized Vehicles Pack vehicles
    civ_root = os.path.join(CIV_PACK, "Models", "Combined")
    for folder in sorted(os.listdir(civ_root)):
        fdir = os.path.join(civ_root, folder)
        if not os.path.isdir(fdir):
            continue
        fbx = os.path.join(fdir, f"{folder}_lod1_combined.fbx")
        if not os.path.exists(fbx):
            fbx = os.path.join(fdir, f"{folder}_combined.fbx")
        if not os.path.exists(fbx):
            continue
        prefix = "".join(ch for ch in folder if not ch.isdigit())
        vid = "svp_" + folder.lower()
        fleet = "emergency" if prefix == "SpecialCar" else "civilian"
        tw = TARGET_WIDTH_BY_PREFIX.get(prefix, 1.92)
        info = export_one_vehicle(vid, prefix.lower(), fleet, fbx, tw, civ_tex)
        if info:
            entries.append(info)

    # 2. All 25 StylizedMilitaryVehiclesPack vehicles
    mil_root = os.path.join(MIL_PACK, "Models", "Vehicles")
    mil_prefix_map = {
        "Car": ("MilCar", "mil_car"),
        "MilitaryTruck": ("MilTruck", "mil_truck"),
        "LandArmored": ("MilArmored", "mil_armored"),
        "FireSupport": ("MilFireSupport", "mil_firesupport"),
        "Tank": ("MilTank", "mil_tank"),
    }
    for folder in sorted(os.listdir(mil_root)):
        fdir = os.path.join(mil_root, folder)
        if not os.path.isdir(fdir):
            continue
        fbx = os.path.join(fdir, f"{folder}.fbx")
        if not os.path.exists(fbx):
            fbxs = [f for f in os.listdir(fdir) if f.lower().endswith(".fbx")]
            if not fbxs:
                continue
            fbx = os.path.join(fdir, fbxs[0])
        prefix = "".join(ch for ch in folder if not ch.isdigit())
        w_key, cat = mil_prefix_map.get(prefix, ("MilCar", "mil_car"))
        vid = "mil_" + folder.lower()
        tw = TARGET_WIDTH_BY_PREFIX.get(w_key, 2.25)
        info = export_one_vehicle(vid, cat, "military", fbx, tw, mil_tex)
        if info:
            entries.append(info)

    cat_path = os.path.join(OUT_DIR, "catalog.json")
    with open(cat_path, "w", encoding="utf-8") as fh:
        json.dump({"ok": True, "count": len(entries), "vehicles": entries}, fh, indent=2)
    print(f"VEHICLES_EXPORT_OK count={len(entries)} civ={sum(1 for e in entries if e['fleet']=='civilian')} emerg={sum(1 for e in entries if e['fleet']=='emergency')} mil={sum(1 for e in entries if e['fleet']=='military')}")


if __name__ == "__main__":
    main()
