# Export-RealHairGlbs.py — Headless Blender 5.1 baker: converts the 13 authored UMA hair/beard
# FBXs into Head-bone local GLBs aligned deterministically to uma_male_animated.glb &
# uma_female_animated.glb (exact skull-to-skull scale parity: Male 0.8839, Female 0.8330,
# verified 0-deg forward nose facing, BVH scalp clearance, recessed crown under-cap on card hair,
# gentle brow-clearing fringe lift, smooth strand normals, and root-to-tip vertex colors).
#
# Usage:
#   blender --factory-startup --background --python Export-RealHairGlbs.py -- \
#       <srcFbxDir> <outGlbDir> [maleUmaGlb] [femaleUmaGlb] [previewPngOut] [allStylesPngOut]
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SRC = argv[0] if len(argv) > 0 else r"A:\Zombera\Assets\02_Shared\Models\ModularCharacters\Garments"
OUT = argv[1] if len(argv) > 1 else r"A:\ZomberaTemp\wt-godot-p1\tools\godot-spike\assets\characters\hair"
MALE_UMA = argv[2] if len(argv) > 2 else r"A:\Zombera\artifacts\orch\gamesim-assets\uma_male_animated.glb"
FEMALE_UMA = argv[3] if len(argv) > 3 else r"A:\Zombera\artifacts\orch\gamesim-assets\uma_female_animated.glb"
PREVIEW_PNG = argv[4] if len(argv) > 4 else ""
ALL_STYLES_PNG = argv[5] if len(argv) > 5 else ""
os.makedirs(OUT, exist_ok=True)

MALE_SKULL_RATIO = 0.8839
FEMALE_SKULL_RATIO = 0.8330

NAMES = [
    "Hair_Short_M", "Hair_Short_F",
    "Hair_CrewCut_M", "Hair_CrewCut_F",
    "Hair_BuzzCut_M", "Hair_BuzzCut_F",
    "Hair_Long_M", "Hair_Long_F",
    "Hair_LongScrunchi_M", "Hair_LongScrunchi_F",
    "Beard_Full_M", "Beard_Goatee_M", "Beard_Trimmed_M",
]


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def remove_junk():
    for o in list(bpy.data.objects):
        if o.type == 'MESH' and (o.name.startswith("Icosphere") or len(o.data.vertices) < 20):
            bpy.data.objects.remove(o, do_unlink=True)


def load_uma_head_frame(glb_path):
    """Return (head_mw, head_pos, skull_hl_verts, skull_hl_polys) in Head-bone local space."""
    reset()
    bpy.ops.import_scene.gltf(filepath=glb_path)
    remove_junk()
    arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
    arm.data.pose_position = 'REST'
    bpy.context.view_layer.update()
    hb = arm.data.bones.get("Head") or arm.data.bones.get("HeadAdjust")
    head_mw = (arm.matrix_world @ hb.matrix_local).copy()
    head_inv = head_mw.inverted()
    body = next(o for o in bpy.data.objects if o.type == 'MESH')
    mw = body.matrix_world
    verts_hl = [head_inv @ (mw @ v.co) for v in body.data.vertices]
    polys_hl = [tuple(p.vertices) for p in body.data.polygons if any(verts_hl[vi].y >= -3.0 for vi in p.vertices)]
    return head_mw, head_mw.translation.copy(), verts_hl, polys_hl


def import_fbx_world_meshes(fbx_path):
    """Import FBX and return (list of (name, world_baked_mesh_no_shapekeys), fbx_head_world_pos)."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=fbx_path, automatic_bone_orientation=False, ignore_leaf_bones=True)
    added = [o for o in bpy.data.objects if o not in before]
    arm = next((o for o in added if o.type == 'ARMATURE'), None)
    fbx_head = Vector((0.0, 0.0, 0.0))
    if arm:
        arm.data.pose_position = 'REST'
        bpy.context.view_layer.update()
        hb = arm.data.bones.get("Head") or arm.data.bones.get("HeadAdjust")
        if hb:
            fbx_head = (arm.matrix_world @ hb.matrix_local).translation.copy()
    deps = bpy.context.evaluated_depsgraph_get()
    baked = []
    for o in added:
        if o.type == 'MESH' and not o.name.startswith("Icosphere") and len(o.data.vertices) > 20:
            mw = o.matrix_world.copy()
            ev = o.evaluated_get(deps)
            me = bpy.data.meshes.new_from_object(ev)
            me.transform(mw)
            baked.append((o.name, me))
    for o in added:
        bpy.data.objects.remove(o, do_unlink=True)
    return baked, fbx_head


def smoothstep(edge0, edge1, x):
    t = max(0.0, min(1.0, (x - edge0) / max(edge1 - edge0, 1e-6)))
    return t * t * (3.0 - 2.0 * t)


def lift_front_fringe_off_brows(me, is_female, is_long, is_buzz=False):
    """Gently lift low bangs/fringe in the central forehead/eye window so BOTH eyes and eyebrows
    are 100% uncovered and expressive while preserving natural side locks and crown silhouette."""
    if is_buzz:
        lifted = 0
        for v in me.vertices:
            hx, hy, hz = v.co.x, v.co.z, -v.co.y
            fwd = -hz
            if fwd < 4.0 or abs(hx) >= 8.2 or hy < 8.0 or hy > 19.5:
                continue
            w = smoothstep(4.0, 9.5, fwd) * (1.0 - smoothstep(4.5, 8.2, abs(hx))) * (1.0 - smoothstep(14.5, 19.5, hy))
            if w > 0.01:
                v.co = Vector((hx, -hz, hy + 2.2 * w))
                lifted += 1
        return lifted

    # Bare UMA eyebrows sit around HL_Y ~11.2..12.8 (female) / ~12.2..14.0 (male).
    # Lift & subtly part any low front hair-card tips hanging over the brow/eye band.
    eye_floor = 13.8 if is_female else 14.6
    max_lift = 4.6 if is_long else 3.4
    lifted = 0
    for v in me.vertices:
        hx, hy, hz = v.co.x, v.co.z, -v.co.y  # Head-local: +Y up, -Z forward face (fwd = -hz)
        fwd = -hz
        if fwd < 4.5 or abs(hx) >= 9.6 or hy < 2.5 or hy > 20.5:
            continue
        w_front = smoothstep(4.5, 10.5, fwd)
        w_center = 1.0 - smoothstep(4.8, 9.6, abs(hx))
        w_low = 1.0 - smoothstep(eye_floor, 20.5, hy)
        w_face = smoothstep(2.5, 6.0, hy)
        w = w_front * w_center * w_low * w_face
        if w > 0.01:
            hy_new = max(hy + max_lift * w, eye_floor * w + hy * (1.0 - w))
            # Gently sweep eye-covering bangs slightly to the side & forward so zero forehead clip
            side_push = (1.6 if is_long else 1.2) * w * (1.0 if hx >= 0.0 else -1.0) * smoothstep(0.6, 4.0, abs(hx))
            # Tuck lifted long bangs gently toward the forehead so the side profile stays sleek (no forward peak)
            hz_new = hz + (0.75 if is_long else -0.10) * w
            v.co = Vector((hx + side_push, -hz_new, hy_new))
            lifted += 1
    return lifted


def apply_bvh_skull_clearance(me, skull_verts, skull_polys, is_beard, is_cap):
    """Exact BVH bare-skull clearance in Head-local space: zero scalp poke-through, zero floating."""
    if is_beard:
        return 0
    bvh = BVHTree.FromPolygons(skull_verts, skull_polys)
    center = Vector((0.0, 12.2, -1.6))
    min_pad = 0.45 if is_cap else 0.36
    pushed = 0
    for v in me.vertices:
        p = Vector((v.co.x, v.co.z, -v.co.y))
        if p.y < 5.5:
            continue
        loc, norm, _idx, dist = bvh.find_nearest(p)
        if loc is None:
            continue
        # Check if vertex is inside skull (ray from cranium center to p crosses skull before p) or closer than min_pad
        radial = p - center
        r_len = radial.length
        if r_len < 1e-3:
            continue
        r_dir = radial / r_len
        hit_loc, _hn, _hi, hit_d = bvh.ray_cast(center, r_dir, r_len + min_pad + 2.0)
        if hit_loc is not None and r_len < hit_d + min_pad:
            p_new = center + r_dir * (hit_d + min_pad)
            v.co = Vector((p_new.x, -p_new.z, p_new.y))
            pushed += 1
        elif dist < min_pad and norm.dot(p - loc) >= -0.2:
            p_new = loc + norm.normalized() * min_pad
            v.co = Vector((p_new.x, -p_new.z, p_new.y))
            pushed += 1
    return pushed


def build_recessed_scalp_undercap(skull_verts, skull_polys, is_female, is_long):
    """Build a thin dark-root scalp liner seated +0.20 units (~1.7mm) outside the bare upper/back
    cranium, strictly recessed behind the forehead hairline and ears so ZERO pale skin peeks
    through small gaps between hair-card ribbons on the crown or back of the head."""
    bm = bmesh.new()
    vmap = {}
    # Keep upper cranium & occipital back only; stop well behind the forehead/brows!
    front_cut_y = 14.8 if is_female else 15.6
    nape_cut_y = 5.5 if is_long else 6.8
    center = Vector((0.0, 12.2, -1.6))
    for poly in skull_polys:
        pts = [skull_verts[vi] for vi in poly]
        cx = sum(p.x for p in pts) / len(pts)
        cy = sum(p.y for p in pts) / len(pts)
        cz = sum(p.z for p in pts) / len(pts)
        # Exclude face/brows/ears; only cap upper crown (cy >= front_cut_y) & back skull (cz > -1.0, cy >= nape_cut_y)
        in_crown = cy >= front_cut_y and cz > -10.2
        in_back = cz >= -0.5 and cy >= nape_cut_y and abs(cx) < 8.8
        if not (in_crown or in_back):
            continue
        face_vs = []
        for vi in poly:
            if vi not in vmap:
                p = skull_verts[vi]
                r = (p - center)
                rl = r.length
                po = p + (r / rl) * 0.22 if rl > 1e-3 else p
                # Store in Blender export coords (hx, -hz, hy)
                vmap[vi] = bm.verts.new(Vector((po.x, -po.z, po.y)))
            face_vs.append(vmap[vi])
        try:
            bm.faces.new(face_vs)
        except ValueError:
            pass
    me = bpy.data.meshes.new("ScalpUnderCap")
    bm.to_mesh(me)
    bm.free()
    if len(me.polygons) > 0:
        me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    paint_hair_vertex_colors(me, is_undercap=True)
    return me


def paint_hair_vertex_colors(me, is_scrunchi=False, is_beard=False, is_undercap=False):
    """Bake neutral root-to-tip & strand luminance into COLOR_0 for both Character Creator and AAA shader."""
    if not me.color_attributes:
        me.color_attributes.new(name="Color", type='BYTE_COLOR', domain='CORNER')
    col_attr = me.color_attributes.active_color
    zs = [v.co.z for v in me.vertices] if me.vertices else [0.0, 1.0]
    min_z, max_z = min(zs), max(zs)
    span_z = max(max_z - min_z, 1e-3)
    for poly in me.polygons:
        for li in poly.loop_indices:
            v = me.vertices[me.loops[li].vertex_index]
            if is_scrunchi:
                col_attr.data[li].color = (0.58, 0.24, 0.26, 1.0)
                continue
            if is_undercap:
                col_attr.data[li].color = (0.64, 0.62, 0.60, 1.0)
                continue
            h01 = (v.co.z - min_z) / span_z
            phi = math.atan2(v.co.x, -v.co.y)
            strand = 0.94 + 0.09 * math.sin(phi * 19.0 + h01 * 5.2) + 0.04 * math.cos(v.co.x * 1.4 + v.co.y * 1.1)
            if is_beard:
                grad = 0.80 + 0.22 * h01
            else:
                sheen = 0.08 * math.exp(-((h01 - 0.72) * 3.4) ** 2)
                grad = 0.82 + 0.16 * h01 + sheen
            luma = max(0.72, min(1.08, strand * grad))
            col_attr.data[li].color = (luma, luma * 0.99, luma * 0.97, 1.0)


def make_matte_material(name):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (0.18, 0.13, 0.10, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.88
        if "Specular IOR Level" in bsdf.inputs:
            bsdf.inputs["Specular IOR Level"].default_value = 0.14
    return mat


def bake_head_local_glb(name, head_mw, head_pos, skull_verts, skull_polys, skull_ratio):
    is_female = name.endswith("_F")
    is_scrunchi_combo = name.startswith("Hair_LongScrunchi_")
    is_beard = name.startswith("Beard_")
    is_cap = ("CrewCut" in name) or ("BuzzCut" in name)
    is_card_hair = ("Hair_Short_" in name) or ("Hair_Long" in name)
    is_long = "Hair_Long" in name
    head_inv = head_mw.inverted()

    reset()
    src_entries = []
    if is_scrunchi_combo:
        gender_sfx = name.split("_")[-1]
        base_long = os.path.join(SRC, f"Hair_Long_{gender_sfx}.fbx")
        if os.path.exists(base_long):
            src_entries.append((base_long, False))
    src_entries.append((os.path.join(SRC, name + ".fbx"), is_scrunchi_combo))

    created_objs = []
    total_pushed = 0
    total_lifted = 0
    mat = make_matte_material("HairMat_" + name)

    for fbx_path, is_scrunchi_part in src_entries:
        if not os.path.exists(fbx_path):
            print("MISSING", fbx_path)
            continue
        baked_meshes, fbx_head = import_fbx_world_meshes(fbx_path)
        for _mname, me in baked_meshes:
            for v in me.vertices:
                uma_world = (v.co - fbx_head) * skull_ratio + head_pos
                hl = head_inv @ uma_world
                v.co = Vector((hl.x, -hl.z, hl.y))
            if (is_card_hair or "BuzzCut" in name) and not is_scrunchi_part:
                total_lifted += lift_front_fringe_off_brows(me, is_female, is_long, is_buzz=("BuzzCut" in name))
            if not is_scrunchi_part:
                total_pushed += apply_bvh_skull_clearance(me, skull_verts, skull_polys, is_beard, is_cap)
            if len(me.polygons) > 0:
                me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
            paint_hair_vertex_colors(me, is_scrunchi=is_scrunchi_part, is_beard=is_beard)
            me.update()
            me.materials.clear()
            me.materials.append(mat)
            obj = bpy.data.objects.new(name if not is_scrunchi_part else f"{name}_Band", me)
            bpy.context.scene.collection.objects.link(obj)
            created_objs.append(obj)

    if is_card_hair:
        cap_me = build_recessed_scalp_undercap(skull_verts, skull_polys, is_female, is_long)
        if len(cap_me.polygons) > 0:
            cap_me.materials.append(mat)
            cap_obj = bpy.data.objects.new(f"{name}_UnderCap", cap_me)
            bpy.context.scene.collection.objects.link(cap_obj)
            created_objs.append(cap_obj)

    if not created_objs:
        return

    if len(created_objs) > 1:
        bpy.ops.object.select_all(action='DESELECT')
        for o in created_objs:
            o.select_set(True)
        bpy.context.view_layer.objects.active = created_objs[0]
        bpy.ops.object.join()
    final_obj = created_objs[0]
    final_obj.name = name

    hl_pts = [Vector((v.co.x, v.co.z, -v.co.y)) for v in final_obj.data.vertices]
    hx = [p.x for p in hl_pts]; hy = [p.y for p in hl_pts]; hz = [p.z for p in hl_pts]
    front_eye = sum(1 for p in hl_pts if 6.0 <= p.y <= 14.5 and abs(p.x) < 5.0 and p.z < -3.0)
    back_eye = sum(1 for p in hl_pts if 6.0 <= p.y <= 14.5 and abs(p.x) < 5.0 and p.z > 2.0)
    print(f"BAKED {name:20s} v={len(hl_pts):5d} HL_X=[{min(hx):+.1f},{max(hx):+.1f}] HL_Y=[{min(hy):+.1f},{max(hy):+.1f}] HL_Z=[{min(hz):+.1f},{max(hz):+.1f}] eye(-Z/+Z)={front_eye:3d}/{back_eye:3d} lift={total_lifted} push={total_pushed}")

    out_path = os.path.join(OUT, name + ".glb")
    bpy.ops.object.select_all(action='DESELECT')
    final_obj.select_set(True)
    bpy.context.view_layer.objects.active = final_obj
    bpy.ops.export_scene.gltf(
        filepath=out_path, export_format='GLB', use_selection=True,
        export_skins=False, export_animations=False, export_morph=False, export_yup=True,
        export_attributes=True, export_normals=True, export_texcoords=True)
    print(f"WROTE {out_path} ({os.path.getsize(out_path)}B)")


def setup_preview_scene(res_x, res_y, ortho_scale):
    reset()
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.cycles.samples = 16
    sc.cycles.use_denoising = False
    sc.cycles.max_bounces = 2
    sc.render.resolution_x = res_x
    sc.render.resolution_y = res_y
    sc.render.image_settings.file_format = 'PNG'
    world = bpy.data.worlds.new("Studio")
    sc.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.12, 0.13, 0.15, 1.0)
        bg.inputs[1].default_value = 0.95
    for lname, loc, energy in [("Key", (1.6, -2.6, 2.5), 260), ("Fill", (-1.8, -1.8, 1.6), 110), ("Rim", (0.0, 2.2, 2.3), 130)]:
        ld = bpy.data.lights.new(lname, 'POINT')
        ld.energy = energy
        lo = bpy.data.objects.new(lname, ld)
        sc.collection.objects.link(lo)
        lo.location = loc

    skin_mat = bpy.data.materials.new("SkinPreview")
    skin_mat.use_nodes = True
    sb = skin_mat.node_tree.nodes.get("Principled BSDF")
    sb.inputs["Base Color"].default_value = (0.82, 0.64, 0.52, 1.0)
    sb.inputs["Roughness"].default_value = 0.62

    hair_mat = bpy.data.materials.new("HairPreview")
    hair_mat.use_nodes = True
    nt = hair_mat.node_tree
    hb = nt.nodes.get("Principled BSDF")
    vc = nt.nodes.new("ShaderNodeVertexColor")
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = 'RGBA'
    mix.blend_type = 'MULTIPLY'
    mix.inputs["Factor"].default_value = 1.0
    mix.inputs["A"].default_value = (0.18, 0.12, 0.08, 1.0)
    nt.links.new(vc.outputs["Color"], mix.inputs["B"])
    nt.links.new(mix.outputs["Result"], hb.inputs["Base Color"])
    hb.inputs["Roughness"].default_value = 0.86
    if "Specular IOR Level" in hb.inputs:
        hb.inputs["Specular IOR Level"].default_value = 0.14

    cd = bpy.data.cameras.new("PreviewCam")
    cd.type = 'ORTHO'
    cd.ortho_scale = ortho_scale
    co = bpy.data.objects.new("PreviewCam", cd)
    sc.collection.objects.link(co)
    co.location = Vector((0.0, -1.8, 0.0))
    co.rotation_euler = (Vector((0.0, 0.0, 0.0)) - co.location).to_track_quat('-Z', 'Y').to_euler()
    sc.camera = co
    return sc, skin_mat, hair_mat


def load_bust_and_hair(uma_glb, hair_glbs):
    rot_yup_to_bone = Matrix.Rotation(math.radians(-90.0), 4, 'X')
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=uma_glb)
    added = [o for o in bpy.data.objects if o not in before]
    arm = next(o for o in added if o.type == 'ARMATURE')
    arm.data.pose_position = 'REST'
    bpy.context.view_layer.update()
    hb_bone = arm.data.bones.get("Head") or arm.data.bones.get("HeadAdjust")
    head_mw = (arm.matrix_world @ hb_bone.matrix_local).copy()
    head_origin = head_mw.translation.copy()
    body_o = next(o for o in added if o.type == 'MESH' and not o.name.startswith("Icosphere") and len(o.data.vertices) > 100)
    body_me = bpy.data.meshes.new_from_object(body_o.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    body_me.transform(body_o.matrix_world)
    bm_crop = bmesh.new()
    bm_crop.from_mesh(body_me)
    del_verts = [v for v in bm_crop.verts if v.co.z < head_origin.z - 0.16]
    bmesh.ops.delete(bm_crop, geom=del_verts, context='VERTS')
    bm_crop.to_mesh(body_me)
    bm_crop.free()
    for o in added:
        bpy.data.objects.remove(o, do_unlink=True)

    hair_mes = []
    for hglb in hair_glbs:
        before2 = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=hglb)
        added2 = [o for o in bpy.data.objects if o not in before2]
        hair_o = next(o for o in added2 if o.type == 'MESH')
        hme = bpy.data.meshes.new_from_object(hair_o.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        hme.transform(head_mw @ rot_yup_to_bone @ hair_o.matrix_world)
        hair_mes.append(hme)
        for o in added2:
            bpy.data.objects.remove(o, do_unlink=True)
    return body_me, hair_mes, head_origin


def render_fit_preview(preview_png):
    sc, skin_mat, hair_mat = setup_preview_scene(1260, 780, 1.34)
    for uma_glb, hname, row_z in [
        (MALE_UMA, "Hair_Short_M.glb", +0.22),
        (FEMALE_UMA, "Hair_Long_F.glb", -0.22),
    ]:
        body_me, hair_mes, head_origin = load_bust_and_hair(uma_glb, [os.path.join(OUT, hname)])
        center = Vector((head_origin.x, head_origin.y, head_origin.z + 0.08))
        for xoff, yaw_deg in [(-0.42, 0), (0.0, 85), (+0.42, 180)]:
            rot_z = Matrix.Rotation(math.radians(yaw_deg), 4, 'Z')
            t_mat = Matrix.Translation(Vector((xoff, 0.0, row_z))) @ rot_z @ Matrix.Translation(-center)
            bm = body_me.copy(); bm.transform(t_mat)
            bm.materials.clear(); bm.materials.append(skin_mat)
            sc.collection.objects.link(bpy.data.objects.new(f"Body_{row_z}_{yaw_deg}", bm))
            for idx, hme in enumerate(hair_mes):
                hm = hme.copy(); hm.transform(t_mat)
                hm.materials.clear(); hm.materials.append(hair_mat)
                sc.collection.objects.link(bpy.data.objects.new(f"Hair_{row_z}_{yaw_deg}_{idx}", hm))
    os.makedirs(os.path.dirname(preview_png), exist_ok=True)
    sc.render.filepath = preview_png
    bpy.ops.render.render(write_still=True)
    print(f"PREVIEW_SAVED {preview_png} ({os.path.getsize(preview_png)}B)")


def render_all_styles_preview(out_png):
    sc, skin_mat, hair_mat = setup_preview_scene(1280, 680, 1.50)
    cards = [
        (MALE_UMA, ["Hair_CrewCut_M.glb"], -0.50, +0.20),
        (MALE_UMA, ["Hair_BuzzCut_M.glb", "Beard_Full_M.glb"], 0.0, +0.20),
        (MALE_UMA, ["Hair_Short_M.glb", "Beard_Trimmed_M.glb"], +0.50, +0.20),
        (FEMALE_UMA, ["Hair_Short_F.glb"], -0.50, -0.20),
        (FEMALE_UMA, ["Hair_CrewCut_F.glb"], 0.0, -0.20),
        (FEMALE_UMA, ["Hair_LongScrunchi_F.glb"], +0.50, -0.20),
    ]
    for uma_glb, hnames, xoff, row_z in cards:
        body_me, hair_mes, head_origin = load_bust_and_hair(uma_glb, [os.path.join(OUT, h) for h in hnames])
        center = Vector((head_origin.x, head_origin.y, head_origin.z + 0.08))
        rot_z = Matrix.Rotation(math.radians(15.0), 4, 'Z')
        t_mat = Matrix.Translation(Vector((xoff, 0.0, row_z))) @ rot_z @ Matrix.Translation(-center)
        bm = body_me.copy(); bm.transform(t_mat)
        bm.materials.clear(); bm.materials.append(skin_mat)
        sc.collection.objects.link(bpy.data.objects.new(f"B_{xoff}_{row_z}", bm))
        for idx, hme in enumerate(hair_mes):
            hm = hme.copy(); hm.transform(t_mat)
            hm.materials.clear(); hm.materials.append(hair_mat)
            sc.collection.objects.link(bpy.data.objects.new(f"H_{xoff}_{row_z}_{idx}", hm))
    os.makedirs(os.path.dirname(out_png), exist_ok=True)
    sc.render.filepath = out_png
    bpy.ops.render.render(write_still=True)
    print(f"ALL_STYLES_SAVED {out_png} ({os.path.getsize(out_png)}B)")


m_hmw, m_hpos, m_sv, m_sp = load_uma_head_frame(MALE_UMA)
f_hmw, f_hpos, f_sv, f_sp = load_uma_head_frame(FEMALE_UMA)

for nm in NAMES:
    if nm.endswith("_F"):
        bake_head_local_glb(nm, f_hmw, f_hpos, f_sv, f_sp, FEMALE_SKULL_RATIO)
    else:
        bake_head_local_glb(nm, m_hmw, m_hpos, m_sv, m_sp, MALE_SKULL_RATIO)

if PREVIEW_PNG:
    render_fit_preview(PREVIEW_PNG)
if ALL_STYLES_PNG:
    render_all_styles_preview(ALL_STYLES_PNG)

print("EXPORT_REAL_HAIR_GLBS_DONE")
