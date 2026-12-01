"""ExportUrbanPacksToGlb.py - Single-process headless Blender 5.1 batch exporter for
Milestone G59 urban/street/door Unity 03_ThirdParty packs -> self-contained .glb +
urban-packs-manifest.json under A:/Zombera/artifacts/orch/gamesim-assets/urban-packs/.
"""
import argparse, json, os, re, sys, time
import bmesh, bpy
from mathutils import Vector

DEFAULT_TP = r"A:\Zombera\Assets\03_ThirdParty"
DEFAULT_OUT = r"A:\Zombera\artifacts\orch\gamesim-assets\urban-packs"
MODEL_EXTS = (".fbx", ".obj")
IMG_EXTS = (".png", ".jpg", ".jpeg", ".tga")
SKIP_TEX = ("normal", "nrm", "bump", "rough", "metal", "spec", "_ao", "ao.", "mask", "icon", "height", "emit", "bg.")


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--thirdparty-root", default=DEFAULT_TP)
    p.add_argument("--out-dir", default=DEFAULT_OUT)
    return p.parse_args(argv)


def slugify(name):
    return re.sub(r"[^a-z0-9]+", "_", name.lower()).strip("_") or "asset"


def discover_models(root_dir):
    found = []
    if not os.path.isdir(root_dir):
        return found
    for r, _, files in os.walk(root_dir):
        for fn in files:
            if fn.lower().endswith(MODEL_EXTS):
                found.append(os.path.join(r, fn))
    found.sort()
    return found


def pick_even(paths, limit):
    if len(paths) <= limit:
        return list(paths)
    step = len(paths) / float(limit)
    return [paths[min(len(paths) - 1, int(i * step))] for i in range(limit)]


def find_diffuse_texture(search_dirs, keywords):
    cands = []
    for d in search_dirs:
        if not d or not os.path.isdir(d):
            continue
        for root, _, files in os.walk(d):
            if "icons" in root.lower():
                continue
            for fn in files:
                low = fn.lower()
                if not low.endswith(IMG_EXTS) or any(w in low for w in SKIP_TEX):
                    continue
                sc = sum(12 for k in keywords if k and k in low) + (6 if any(w in low for w in ("albedo", "basemap", "basecolor", "diff", "col", "palette")) else 0) + (2 if low.endswith(".png") else 0)
                cands.append((sc, os.path.join(root, fn)))
    cands.sort(key=lambda t: (-t[0], len(t[1])))
    return cands[0][1] if cands else None


def cap_and_pack(im, max_dim=512):
    if im is None: return
    try:
        w, h = im.size[0], im.size[1]
        if max(w, h) > max_dim and w > 0 and h > 0:
            s = max_dim / float(max(w, h))
            im.scale(max(16, int(w * s)), max(16, int(h * s)))
        im.pack()
    except Exception: pass


def ensure_textures(mesh_objs, forced_tex, fallback_tex):
    has_tex, cache = False, {}
    def load_img(path):
        if not path or not os.path.exists(path): return None
        if path not in cache:
            im = bpy.data.images.load(path, check_existing=True); cap_and_pack(im); cache[path] = im
        return cache[path]
    for obj in mesh_objs:
        if not obj.data.materials: obj.data.materials.append(bpy.data.materials.new(name=f"Mat_{obj.name}"))
        for mat in obj.data.materials:
            if not mat: continue
            if not getattr(mat, "node_tree", None): mat.use_nodes = True
            nt, linked = mat.node_tree, False
            if not forced_tex:
                for node in nt.nodes:
                    if node.type == "TEX_IMAGE" and node.image is not None:
                        cap_and_pack(node.image); linked = has_tex = True
            im = load_img(forced_tex or (None if linked else fallback_tex))
            if im:
                nt.nodes.clear()
                out, bsdf, tex = nt.nodes.new("ShaderNodeOutputMaterial"), nt.nodes.new("ShaderNodeBsdfPrincipled"), nt.nodes.new("ShaderNodeTexImage")
                tex.image = im
                nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
                nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
                bsdf.inputs["Roughness"].default_value = 0.68
                has_tex = True
    return has_tex


def clean_and_triangulate(mesh_objs):
    verts, tris, bmin, bmax = 0, 0, Vector((1e9, 1e9, 1e9)), Vector((-1e9, -1e9, -1e9))
    for obj in mesh_objs:
        if obj.parent is not None:
            mw = obj.matrix_world.copy(); obj.parent = None; obj.matrix_world = mw
        for mod in [m for m in obj.modifiers if m.type == "ARMATURE"]:
            obj.modifiers.remove(mod)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in mesh_objs:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = mesh_objs[0]
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    for obj in mesh_objs:
        bm = bmesh.new(); bm.from_mesh(obj.data); bmesh.ops.triangulate(bm, faces=bm.faces[:]); bm.to_mesh(obj.data); bm.free(); obj.data.update()
        verts += len(obj.data.vertices); tris += len(obj.data.polygons)
        for c in obj.bound_box:
            wc = obj.matrix_world @ Vector(c)
            bmin = Vector((min(bmin.x, wc.x), min(bmin.y, wc.y), min(bmin.z, wc.z)))
            bmax = Vector((max(bmax.x, wc.x), max(bmax.y, wc.y), max(bmax.z, wc.z)))
    return verts, tris, [round(max(0.0, bmax.x - bmin.x), 3), round(max(0.0, bmax.z - bmin.z), 3), round(max(0.0, bmax.y - bmin.y), 3)]


def import_ascii_fbx(src):
    text = open(src, "r", encoding="utf-8", errors="ignore").read()
    for gi, blk in enumerate(re.split(r'\bGeometry:\s*\d+\s*,\s*"[^"]*"\s*,\s*"Mesh"\s*\{', text)[1:]):
        vm = re.search(r'Vertices:\s*\*\d+\s*\{\s*a:\s*([^}]+)\}', blk)
        pm = re.search(r'PolygonVertexIndex:\s*\*\d+\s*\{\s*a:\s*([^}]+)\}', blk)
        if not vm or not pm: continue
        vf = [float(x) for x in vm.group(1).replace("\n", "").split(",") if x.strip()]
        pi = [int(x) for x in pm.group(1).replace("\n", "").split(",") if x.strip()]
        verts = [(vf[i] * 0.01, -vf[i + 2] * 0.01, vf[i + 1] * 0.01) for i in range(0, len(vf) - 2, 3)]
        faces, cur = [], []
        for idx in pi:
            if idx < 0:
                cur.append(~idx)
                if len(cur) >= 3: faces.append(tuple(cur))
                cur = []
            else: cur.append(idx)
        if not verts or not faces: continue
        me = bpy.data.meshes.new(f"AsciiFbx_{gi}"); me.from_pydata(verts, [], faces)
        uvm = re.search(r'\bUV:\s*\*\d+\s*\{\s*a:\s*([^}]+)\}', blk)
        if uvm:
            uvf = [float(x) for x in uvm.group(1).replace("\n", "").split(",") if x.strip()]
            uim = re.search(r'\bUVIndex:\s*\*\d+\s*\{\s*a:\s*([^}]+)\}', blk)
            uvi = [int(x) for x in uim.group(1).replace("\n", "").split(",") if x.strip()] if uim else list(range(len(uvf) // 2))
            uv_layer = me.uv_layers.new(name="UVMap")
            for li, lp in enumerate(me.loops):
                ui = uvi[li] if li < len(uvi) else lp.vertex_index
                if ui * 2 + 1 < len(uvf): uv_layer.data[li].uv = (uvf[ui * 2], uvf[ui * 2 + 1])
        me.update(); bpy.context.collection.objects.link(bpy.data.objects.new(f"AsciiFbx_{gi}", me))


def export_single(pack, aid, src, tdirs, tkws, ftex, out_root):
    if not os.path.exists(src): return None
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if src.lower().endswith(".obj"): bpy.ops.wm.obj_import(filepath=src)
    else:
        try: bpy.ops.import_scene.fbx(filepath=src, ignore_leaf_bones=True)
        except Exception as exc:
            if "ASCII FBX" in str(exc): import_ascii_fbx(src)
            else: raise
    for obj in list(bpy.data.objects):
        if obj.type == "ARMATURE":
            for ch in list(obj.children): mw = ch.matrix_world.copy(); ch.parent = None; ch.matrix_world = mw
            bpy.data.objects.remove(obj, do_unlink=True)
        elif obj.type in ("LIGHT", "CAMERA") or (obj.type == "MESH" and len(obj.data.polygons) == 0):
            bpy.data.objects.remove(obj, do_unlink=True)
    mesh_objs = [o for o in bpy.data.objects if o.type == "MESH" and len(o.data.polygons) > 0]
    if not mesh_objs: return None
    has_tex = ensure_textures(mesh_objs, ftex, None if ftex else find_diffuse_texture(tdirs, tkws))
    verts, tris, bounds = clean_and_triangulate(mesh_objs)
    pack_dir = os.path.join(out_root, pack); os.makedirs(pack_dir, exist_ok=True)
    rel_glb, out_glb = f"{pack}/{aid}.glb", os.path.join(pack_dir, f"{aid}.glb")
    bpy.ops.export_scene.gltf(filepath=out_glb, export_format="GLB", export_yup=True, export_apply=True, export_texcoords=True, export_normals=True, export_materials="EXPORT", export_animations=False, export_image_format="AUTO")
    sz = os.path.getsize(out_glb) if os.path.exists(out_glb) else 0
    print(f"OK {rel_glb} verts={verts} tris={tris} tex={has_tex} kb={sz // 1024}")
    return {"pack": pack, "id": aid, "glbFile": rel_glb, "sourceModel": src, "verts": verts, "tris": tris, "boundsM": bounds, "hasTextures": has_tex, "bytes": sz}


def build_jobs(tp):
    gr = os.path.join(tp, "GameReady3D")
    roots = {
        "nyc_buildings": os.path.join(gr, "NYC_Buildings_Volume2"),
        "post_apoc": os.path.join(gr, "Post_Apocalyptic_Asset_Pack"),
        "doors": os.path.join(tp, "Free Wood Door Pack"),
        "road_props": os.path.join(tp, "RoadPropsPack"),
        "containers": os.path.join(tp, "ShipContainerPack"),
        "ladders": os.path.join(tp, "LaddersPack"),
        "scaffolds": os.path.join(tp, "ScaffoldsPack"),
    }
    all_m = {k: discover_models(v) for k, v in roots.items()}
    discovered = {k: len(v) for k, v in all_m.items()}
    jobs = []

    nyc_t = [os.path.join(roots["nyc_buildings"], "NYC_Building", "Textures")]
    nyc_pick = pick_even([p for p in all_m["nyc_buildings"] if os.sep + "Buildings" + os.sep in p], 6) + pick_even([p for p in all_m["nyc_buildings"] if os.sep + "Props" + os.sep in p], 6)
    jobs += [("nyc_buildings", slugify(os.path.splitext(os.path.basename(p))[0]), p, nyc_t, [os.path.splitext(os.path.basename(p))[0].lower().replace("sm_", "")], None) for p in nyc_pick]

    pa_t = [os.path.join(roots["post_apoc"], "Textures")]
    jobs += [("post_apoc", slugify(os.path.splitext(os.path.basename(p))[0]), p, pa_t, [os.path.splitext(os.path.basename(p))[0].lower().replace("sm_", "")], None) for p in pick_even(all_m["post_apoc"], 12)]

    dr = roots["doors"]
    door_fbx = os.path.join(dr, "Mesh", "Wood_Door.FBX")
    for i in range(1, 7):
        tex = os.path.join(dr, "Texture", f"Door_{i}", f"Door_{i}_Albedo.tga")
        jobs.append(("doors", f"wood_door_{i:02d}", door_fbx, [os.path.join(dr, "Texture")], [f"door_{i}"], tex if os.path.exists(tex) else None))
    for k in (1, 2):
        jobs.append(("doors", f"door_knob_{k:02d}", os.path.join(dr, "Mesh", f"Knob_{k}.FBX"), [os.path.join(dr, "Texture", "Door_Knob")], ["knob"], None))

    rt = [os.path.join(roots["road_props"], "Textures")]
    jobs += [("road_props", slugify(os.path.splitext(os.path.basename(p))[0]), p, rt, ["roadprops"], None) for p in pick_even(all_m["road_props"], 12)]

    cr, ct = roots["containers"], os.path.join(roots["containers"], "Textures")
    for col in ("Blue", "Red", "Green", "Yellow", "Orange", "Gray"):
        tex = os.path.join(ct, f"T_Container_Albedo_{col}.png")
        jobs.append(("containers", f"ship_container_{col.lower()}", os.path.join(cr, "Mesh", "SM_ShipContainer.fbx"), [ct], [col.lower()], tex if os.path.exists(tex) else None))
    for side in ("DoorL", "DoorR"):
        tex = os.path.join(ct, "T_Container_Albedo_Blue.png")
        jobs.append(("containers", f"ship_container_{side.lower()}", os.path.join(cr, "Mesh", f"SM_ShipContainer_{side}.fbx"), [ct], ["blue"], tex if os.path.exists(tex) else None))

    lt = [os.path.join(roots["ladders"], "Textures")]
    lad_pick = pick_even([p for p in all_m["ladders"] if "ladder" in os.path.basename(p).lower()] or all_m["ladders"], 6)
    jobs += [("ladders", slugify(os.path.splitext(os.path.basename(p))[0]), p, lt, ["ladder"], None) for p in lad_pick]

    st = [os.path.join(roots["scaffolds"], "Textures")]
    jobs += [("scaffolds", slugify(os.path.splitext(os.path.basename(p))[0]), p, st, ["scaffold"], None) for p in pick_even(all_m["scaffolds"], 6)]
    return jobs, discovered


def main():
    t0, args = time.time(), parse_args()
    os.makedirs(args.out_dir, exist_ok=True)
    jobs, discovered = build_jobs(args.thirdparty_root)
    entries, failed = [], 0
    for pack, aid, src, tdirs, tkws, ftex in jobs:
        try:
            rec = export_single(pack, aid, src, tdirs, tkws, ftex, args.out_dir)
            entries.append(rec) if rec else (failed := failed + 1)
        except Exception as exc:
            failed += 1
            print(f"ERR {pack}/{aid}: {exc}")
    counts = {}
    for e in entries:
        counts[e["pack"]] = counts.get(e["pack"], 0) + 1
    manifest = {"ok": failed == 0 and len(entries) >= 40, "elapsedSec": round(time.time() - t0, 2), "discoveredSourcesTotal": sum(discovered.values()), "discoveredByPack": discovered, "exportedTotal": len(entries), "failed": failed, "exportedByPack": counts, "assets": entries}
    mpath = os.path.join(args.out_dir, "urban-packs-manifest.json")
    with open(mpath, "w", encoding="utf-8") as fh:
        json.dump(manifest, fh, indent=2)
    print(f"URBAN_PACKS_EXPORT_DONE exported={len(entries)} discovered={manifest['discoveredSourcesTotal']} packs={len(counts)} failed={failed} sec={manifest['elapsedSec']} manifest={mpath}")


if __name__ == "__main__":
    main()
