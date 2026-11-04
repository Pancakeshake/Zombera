"""Measure melee grip ends offline from the FBX assets. Read-only on Assets.

Reads the binary FBX 'Vertices' arrays directly: those are the mesh-local vertices Unity
stores (bakeAxisConversion=0), and they are the frame the item's slot offset is applied in.
Blender is used only to build the render mesh from the same raw vertices.

Run:
  blender.exe --background --factory-startup --python MeasureGripEnds.py
"""

import csv
import json
import math
import os
import re
import sys

import bpy
import numpy as np
from io_scene_fbx import parse_fbx
from mathutils import Matrix, Vector

LIVE = r"A:\Zombera\Assets\01_Game\05_Combat\Weapons\Melee"
OUT = r"A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee\grip-ends"

WEAPONS = [
    ("FryingPan", "FryingPan", "FryingPan"),
    ("Fire_Axe", "Fire_Axe", "Fire_Axe"),
    ("Pool_cue", "Pool_cue", "Pool_cue"),
    ("SledgeHammer", "SledgeHammer", "SledgeHammer"),
    ("Katana", "Katana_Blade", "Katana"),
]

HEAD_RULE = {
    "FryingPan": "head=end with larger median cross-section (outer 10% of length)",
    "Fire_Axe": "head=end with larger median cross-section (outer 10% of length)",
    "SledgeHammer": "head=end with larger median cross-section (outer 10% of length)",
    "Pool_cue": "butt=thicker end (larger median cross-section, outer 10%); tip=thin end",
    "Katana": "guard=largest-radius bin; compare median radius of the stretches either side; thicker stretch=handle; its far end=butt",
}


# ---------------------------------------------------------------- file readers

def read(path):
    with open(path, "r", encoding="utf-8", errors="replace") as fh:
        return fh.read()


def nums(text, pattern, count=1):
    m = re.search(pattern, text)
    return [float(v) for v in m.groups()[:count]] if m else None


def read_meta(path):
    text = read(path)
    def one(name):
        m = re.search(name + r":\s*([-\d.eE]+)", text)
        return float(m.group(1)) if m else None
    def flag(name):
        m = re.search(name + r":\s*(\d)", text)
        return int(m.group(1)) if m else None
    return {
        "globalScale": one("globalScale"),
        "useFileScale": flag("useFileScale"),
        "useFileUnits": flag("useFileUnits"),
        "bakeAxisConversion": flag("bakeAxisConversion"),
    }


def read_prefab(path):
    text = read(path)
    def comp(prop, axis):
        m = re.search(r"propertyPath: " + prop + r"\." + axis + r"\s*\n\s*value:\s*([-\d.eE]+)", text)
        return float(m.group(1)) if m else 0.0
    pos = [comp("m_LocalPosition", a) for a in "xyz"]
    quat = [comp("m_LocalRotation", a) for a in "wxyz"]
    scale = [comp("m_LocalScale", a) for a in "xyz"]
    if scale == [0.0, 0.0, 0.0]:
        scale = [1.0, 1.0, 1.0]
    return {"position": pos, "quaternion_wxyz": quat, "scale": scale}


def vec(pattern, text):
    m = re.search(pattern, text)
    if not m:
        return None
    return [float(m.group(1)), float(m.group(2)), float(m.group(3))]


def read_item_asset(path):
    text = read(path)
    offsets = []
    block = re.search(r"slotOffsets:\s*\n(.*?)(?:\n  muzzleLocalPosition:|\Z)", text, re.S)
    if block:
        chunks = re.split(r"\n  - slot:", block.group(1))
        for chunk in chunks:
            if not chunk.strip():
                continue
            chunk = chunk.strip()
            if chunk.startswith("- slot:"):
                chunk = chunk[len("- slot:"):].strip()
            slot = int(chunk.split("\n")[0].strip().rstrip(":"))
            offsets.append({
                "slot": slot,
                "position": vec(r"position:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+),\s*z:\s*([-\d.eE]+)\}", chunk),
                "rotation_euler": vec(r"rotation:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+),\s*z:\s*([-\d.eE]+)\}", chunk),
                "scale": vec(r"scale:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+),\s*z:\s*([-\d.eE]+)\}", chunk),
            })
    return {
        "offsets": offsets,
        "equipped_visual_position": vec(r"equippedVisualLocalPosition:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+),\s*z:\s*([-\d.eE]+)\}", text),
        "equipped_visual_scale": vec(r"equippedVisualLocalScale:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+),\s*z:\s*([-\d.eE]+)\}", text),
    }


def read_two_handed(path):
    m = re.search(r"twoHanded:\s*(\d)", read(path))
    return bool(int(m.group(1))) if m else None


# ---------------------------------------------------------------- FBX geometry

def fbx_children(elem, name):
    return [e for e in elem.elems if e.id == name]


def fbx_props(model):
    out = {}
    for p70 in fbx_children(model, b"Properties70"):
        for p in fbx_children(p70, b"P"):
            if p.props:
                key = p.props[0].decode("utf-8", "replace") if isinstance(p.props[0], bytes) else str(p.props[0])
                out[key] = [float(v) for v in p.props[3:] if isinstance(v, (int, float))]
    return out


def as_text(value):
    return value.decode("utf-8", "replace") if isinstance(value, bytes) else str(value)


def read_fbx(path):
    root, version = parse_fbx.parse(path)
    gs, verts, faces, models = {}, None, [], []
    for e in fbx_children(root, b"GlobalSettings"):
        for p70 in fbx_children(e, b"Properties70"):
            for p in fbx_children(p70, b"P"):
                if p.props:
                    gs[as_text(p.props[0])] = p.props[-1]
    for objs in fbx_children(root, b"Objects"):
        for m in fbx_children(objs, b"Model"):
            models.append({
                "name": as_text(m.props[1]).split("\x00")[0],
                "kind": as_text(m.props[2]),
                "props": fbx_props(m),
            })
        for g in fbx_children(objs, b"Geometry"):
            for v in fbx_children(g, b"Vertices"):
                verts = np.array(v.props[0], dtype=np.float64).reshape(-1, 3)
            for f in fbx_children(g, b"PolygonVertexIndex"):
                poly = [int(i) for i in f.props[0]]
                face = []
                for i in poly:
                    if i < 0:
                        face.append(-i - 1)
                        faces.append(face)
                        face = []
                    else:
                        face.append(i)
    return {
        "version": version,
        "global_settings": gs,
        "vertices": verts,
        "faces": faces,
        "models": models,
    }


def root_scale(models):
    for m in models:
        s = m["props"].get("Lcl Scaling")
        if s and len(s) >= 3:
            return [float(x) for x in s[:3]]
    return [1.0, 1.0, 1.0]


def root_rotation(models):
    for m in models:
        r = m["props"].get("Lcl Rotation")
        if r and len(r) >= 3:
            return [float(x) for x in r[:3]]
    return [0.0, 0.0, 0.0]


# ---------------------------------------------------------------- geometry math

def pca(points):
    centre = points.mean(axis=0)
    q = points - centre
    cov = q.T @ q / max(len(q), 1)
    vals, vecs = np.linalg.eigh(cov)
    order = np.argsort(vals)[::-1]
    return centre, vecs[:, order[0]], np.sort(vals)[::-1]


def end_stats(points, axis, centre, u, at_min):
    span = u.max() - u.min()
    sel = (u <= u.min() + 0.10 * span) if at_min else (u >= u.max() - 0.10 * span)
    p = points[sel]
    if len(p) < 3:
        return {"count": int(len(p)), "median_radius_m": None, "max_radius_m": None}
    q = p - centre
    q = q - np.outer(q @ axis, axis)
    r = np.linalg.norm(q, axis=1)
    return {"count": int(len(p)), "median_radius_m": float(np.median(r)),
            "max_radius_m": float(r.max())}


def profile(points, axis, base, tip, inset_samples):
    """10 mm max-radial bins from the butt tip; also radius at sample insets."""
    u = (points - tip) @ axis
    q = points - base
    q = q - np.outer(q @ axis, axis)
    radial = np.linalg.norm(q, axis=1)
    length = float(u.max())
    nbins = max(1, int(math.ceil(length / 0.010)))
    rows = []
    for i in range(nbins):
        lo, hi = i * 0.010, (i + 1) * 0.010
        sel = (u >= lo) & (u < hi)
        rows.append({
            "bin": i,
            "u_from_butt_m": round(lo, 4),
            "u_to_m": round(min(hi, length), 4),
            "radius_max_m": float(radial[sel].max()) if sel.any() else 0.0,
            "vertex_count": int(sel.sum()),
        })
    samples = []
    for s in inset_samples:
        near = np.abs(u - s) <= 0.008
        samples.append(float(np.median(radial[near])) if near.any() else None)
    return length, rows, samples


def radius_at(rows, u):
    if not rows:
        return None
    i = min(max(int(u / 0.010), 0), len(rows) - 1)
    return rows[i]["radius_max_m"]


def settle_inset(rows, start, handle_median, limit):
    if handle_median is None:
        return start, False
    def calm(u):
        r = radius_at(rows, u)
        return r is not None and r <= handle_median * 1.20
    u = start
    while u < limit:
        if calm(u) and all(calm(u + d) for d in (0.010, 0.020)):
            return float(u), u > start + 1e-9
        u += 0.005
    return start, False


def flare_start(rows, handle_median, length):
    if handle_median is None:
        return length
    start = length
    for row in reversed(rows):
        if row["radius_max_m"] > handle_median * 1.30:
            start = row["u_from_butt_m"]
        elif start < length:
            break
    return start


def axis_point(tip, base, axis, u):
    lateral = (base - tip) - axis * float((base - tip) @ axis)
    return tip + lateral + axis * u


def perp_basis(axis):
    ref = np.array([0.0, 0.0, 1.0])
    if abs(float(ref @ axis)) > 0.9:
        ref = np.array([1.0, 0.0, 0.0])
    e1 = np.cross(axis, ref)
    e1 /= np.linalg.norm(e1)
    e2 = np.cross(axis, e1)
    return e1, e2


def slab_centre(points, axis, tip, u, half=0.015):
    """Centre of the 2D bbox, across the axis, of the vertices in a +/-half slab."""
    e1, e2 = perp_basis(axis)
    for h in (half, 0.030):
        uu = (points - tip) @ axis
        p = points[np.abs(uu - u) <= h]
        if len(p) >= 4:
            a = (p - tip) @ e1
            b = (p - tip) @ e2
            return (tip + axis * u + e1 * (a.min() + a.max()) * 0.5
                    + e2 * (b.min() + b.max()) * 0.5, h)
    return None, 0.030


def median_stretch(rows, lo_bin, hi_bin):
    vals = [r["radius_max_m"] for r in rows[lo_bin:hi_bin] if r["radius_max_m"] > 0]
    return float(np.median(vals)) if vals else None


# ---------------------------------------------------------------- Unity math

def euler_to_matrix(euler_deg):
    x, y, z = [math.radians(v) for v in euler_deg]
    cx, sx, cy, sy, cz, sz = math.cos(x), math.sin(x), math.cos(y), math.sin(y), math.cos(z), math.sin(z)
    rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    return ry @ rx @ rz


def held_point(position, euler):
    if position is None:
        return np.zeros(3)
    t = np.array(position, dtype=float)
    if euler is None:
        return -t
    return -euler_to_matrix(euler).T @ t


def rnd(v):
    return None if v is None else [round(float(x), 6) for x in v]


# ---------------------------------------------------------------- render

def render_mesh(vertices, faces, markers, path, length):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh = bpy.data.meshes.new("weapon")
    mesh.from_pydata([tuple(v) for v in vertices], [], faces)
    mesh.validate()
    mesh.update()
    obj = bpy.data.objects.new("weapon", mesh)
    bpy.context.collection.objects.link(obj)

    mat = bpy.data.materials.new("weapon_mat")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (0.78, 0.78, 0.78, 1)
    bsdf.inputs["Roughness"].default_value = 0.5
    obj.data.materials.append(mat)

    pts = np.array(vertices)
    axis = markers["axis"]
    # View direction: perpendicular to the long axis, maximise projected 2D area.
    ref = np.array([0.0, 0.0, 1.0])
    if abs(float(ref @ axis)) > 0.9:
        ref = np.array([1.0, 0.0, 0.0])
    e1 = np.cross(axis, ref)
    e1 /= np.linalg.norm(e1)
    e2 = np.cross(axis, e1)
    best, view = -1.0, e2
    for deg in range(0, 180, 3):
        d = e1 * math.cos(math.radians(deg)) + e2 * math.sin(math.radians(deg))
        b1 = np.cross(axis, d)
        b1 /= np.linalg.norm(b1)
        p1 = pts @ b1
        p2 = pts @ axis
        area = (p1.max() - p1.min()) * (p2.max() - p2.min())
        if area > best:
            best, view = area, d
    view = view / np.linalg.norm(view)

    # Camera frame: long axis horizontal, view direction out of the screen.
    x_axis = axis
    y_axis = np.cross(view, x_axis)
    y_axis /= np.linalg.norm(y_axis)
    frame_pts = np.vstack([pts, np.zeros((1, 3))] + [np.array(m["position"]) for m in markers["items"]])
    sx = frame_pts @ x_axis
    sy = frame_pts @ y_axis
    depth = frame_pts @ view
    centre = (x_axis * (sx.min() + sx.max()) * 0.5
              + y_axis * (sy.min() + sy.max()) * 0.5
              + view * (depth.min() + depth.max()) * 0.5)
    aspect = 800.0 / 600.0
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = max(sx.max() - sx.min(),
                               (sy.max() - sy.min()) * aspect) * 1.18
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    cam.location = tuple(centre + view * max(length * 3.0, 2.0))
    rot = Matrix(((x_axis[0], y_axis[0], view[0]),
                  (x_axis[1], y_axis[1], view[1]),
                  (x_axis[2], y_axis[2], view[2]))).to_4x4()
    cam.matrix_world = Matrix.Translation(Vector(cam.location)) @ rot
    bpy.context.scene.camera = cam
    bpy.context.view_layer.update()

    bpy.context.scene.render.engine = "CYCLES"
    bpy.context.scene.cycles.device = "CPU"
    bpy.context.scene.cycles.samples = 24
    bpy.context.scene.cycles.use_denoising = True
    bpy.context.scene.render.resolution_x = 800
    bpy.context.scene.render.resolution_y = 600
    bpy.context.scene.render.film_transparent = False
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.10, 0.11, 0.12, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.5
    bpy.context.scene.world = world

    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 4.0
    sun_obj = bpy.data.objects.new("sun", sun)
    bpy.context.collection.objects.link(sun_obj)
    sun_obj.rotation_euler = (math.radians(50), math.radians(15), math.radians(30))

    cam_right = Vector(tuple(x_axis))
    cam_up = Vector(tuple(y_axis))
    for marker in markers["items"]:
        colour = marker["colour"]
        m = bpy.data.materials.new(marker["key"] + "_mat")
        m.use_nodes = True
        m.node_tree.nodes.clear()
        out = m.node_tree.nodes.new("ShaderNodeOutputMaterial")
        em = m.node_tree.nodes.new("ShaderNodeEmission")
        em.inputs[0].default_value = (*colour, 1)
        em.inputs[1].default_value = 3.0
        m.node_tree.links.new(em.outputs[0], out.inputs[0])
        pos = np.array(marker["position"]) + view * 1.0
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.009 * max(length, 0.2), location=tuple(pos))
        sphere = bpy.context.object
        sphere.data.materials.append(m)
        bpy.ops.object.shade_smooth()

        u = float(np.array(marker["position"]) @ axis) - float(sx.min())
        align_right = u > length * 0.55
        curve = bpy.data.curves.new(marker["key"] + "_txt", type="FONT")
        curve.body = marker["label"]
        curve.size = 0.024 * max(length, 0.2)
        curve.align_x = "RIGHT" if align_right else "LEFT"
        curve.align_y = "BOTTOM"
        text = bpy.data.objects.new(marker["key"] + "_txt", curve)
        bpy.context.collection.objects.link(text)
        dx = -0.014 if align_right else 0.014
        text.location = tuple(pos + np.array(cam_right) * dx * max(length, 0.2)
                              + np.array(cam_up) * marker["dy"] * max(length, 0.2)
                              + view * 0.010)
        text.rotation_euler = cam.matrix_world.to_euler()
        text.data.materials.append(m)

    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


# ---------------------------------------------------------------- per weapon

def weapon_prefab(name, model):
    if name == "Katana":
        return os.path.join(LIVE, name, model + ".prefab")
    return os.path.join(LIVE, name, "Model", model + "_Melee.prefab")


def measure(name, model, data_name):
    fbx_path = os.path.join(LIVE, name, "Model", model + ".fbx")
    meta_path = fbx_path + ".meta"
    prefab_path = weapon_prefab(name, model)
    asset_path = os.path.join(LIVE, name, "Data", data_name + ".asset")
    melee_path = os.path.join(LIVE, name, "Data", data_name + "_MeleeWeaponData.asset")

    record = {"weapon": name, "fbx": fbx_path, "prefab": prefab_path, "item_asset": asset_path}
    try:
        fbx = read_fbx(fbx_path)
        vertices = fbx["vertices"]
        if vertices is None or len(vertices) < 4:
            raise ValueError("no Vertices array")
    except Exception as exc:  # noqa: BLE001
        record["error"] = repr(exc)
        return record, None

    meta = read_meta(meta_path)
    unit = float(fbx["global_settings"].get("UnitScaleFactor", 1.0))
    node_scale = root_scale(fbx["models"])[0]
    net = unit * 0.01 * node_scale
    pts = vertices * net
    models = [{"name": m["name"], "kind": m["kind"],
               "lcl_rotation_deg": [float(x) for x in m["props"].get("Lcl Rotation", [0, 0, 0])[:3]],
               "lcl_scaling": [float(x) for x in m["props"].get("Lcl Scaling", [1, 1, 1])[:3]]}
              for m in fbx["models"]]
    record["transform_chain"] = {
        "fbx_version": fbx["version"],
        "fbx_models": models,
        "fbx_unit_scale_factor": unit,
        "fbx_up_axis": fbx["global_settings"].get("UpAxis"),
        "fbx_unit_to_metres": unit * 0.01,
        "fbx_root_node_scale": node_scale,
        "net_scale_applied_to_raw_vertices": net,
        "blender_import_object_scale": [1.0, 1.0, 1.0],
        "unity_prefab_root_scale": read_prefab(prefab_path)["scale"] if os.path.exists(prefab_path) else None,
        "unity_import_scale_chain": "UnitScaleFactor %.3f (cm) x useFileScale 0.01 x FBX node scale %.3f = %.3f" % (unit, node_scale, net),
        "meta_globalScale": meta["globalScale"],
        "meta_useFileScale": meta["useFileScale"],
        "meta_useFileUnits": meta["useFileUnits"],
        "meta_bakeAxisConversion": meta["bakeAxisConversion"],
        "prefab_root": read_prefab(prefab_path) if os.path.exists(prefab_path) else None,
        "prefab_root_note": "m_Modifications overrides only. If rotation is identity here, the FBX node rotation applies (Katana_Blade has no override; its FBX node is -90 deg X). The slot offset replaces the prefab root's rotation at runtime.",
        "item_asset_equipped_visual_position": None,
        "item_asset_equipped_visual_scale": None,
    }
    item = read_item_asset(asset_path) if os.path.exists(asset_path) else {"offsets": []}
    record["transform_chain"]["item_asset_equipped_visual_position"] = item.get("equipped_visual_position")
    record["transform_chain"]["item_asset_equipped_visual_scale"] = item.get("equipped_visual_scale")
    record["two_handed"] = read_two_handed(melee_path) if os.path.exists(melee_path) else None

    centre, axis, eig = pca(pts)
    u = (pts - centre) @ axis
    end_min = end_stats(pts, axis, centre, u, True)
    end_max = end_stats(pts, axis, centre, u, False)
    score_min = end_min["median_radius_m"] or 0.0
    score_max = end_max["median_radius_m"] or 0.0
    margin = (max(score_min, score_max) / min(score_min, score_max)
              if min(score_min, score_max) > 0 else None)
    weak = bool(margin is not None and margin < 1.5)
    katana_ends = None

    # Asymmetric landmark; never assume a direction from the axis sign.
    if name == "Katana":
        # Guarded blade: guard = largest-radius bin.  Compare the median radius of the
        # stretches either side; the thicker stretch is the handle, its far end is the butt.
        p_tip = pts[np.argmin((pts - centre) @ axis)]
        p_base = pts[((pts - p_tip) @ axis) <= 0.030].mean(axis=0)
        _, p_rows, _ = profile(pts, axis, p_base, p_tip, [])
        guard_bin = max(range(len(p_rows)), key=lambda i: p_rows[i]["radius_max_m"])
        med_lo = median_stretch(p_rows, 0, guard_bin)
        med_hi = median_stretch(p_rows, guard_bin + 1, len(p_rows))
        if med_lo is not None and med_hi is not None:
            butt_at_min = med_lo >= med_hi
            handle_med = max(med_lo, med_hi)
            blade_med = min(med_lo, med_hi)
            margin = handle_med / blade_med if blade_med > 0 else None
            weak = bool(margin is not None and margin < 1.5)
            katana_ends = {
                "method": "guard=largest-radius bin; thicker adjacent stretch=handle; its far end=butt",
                "guard_bin_provisional": guard_bin,
                "median_radius_handle_stretch_m": round(handle_med, 6),
                "median_radius_blade_stretch_m": round(blade_med, 6),
                "end_margin_ratio": round(margin, 6) if margin else None,
            }
        else:
            butt_at_min = score_min >= score_max
        head_label = "tip"
    elif name == "Pool_cue":
        butt_at_min = score_min >= score_max       # butt is the thicker end
        head_label = "tip"
    else:
        butt_at_min = score_min < score_max        # head is the wider end; butt is the narrow end
        head_label = "head"

    if butt_at_min:
        butt_end, head_end = end_min, end_max
    else:
        axis = -axis
        u = (pts - centre) @ axis
        butt_end, head_end = end_max, end_min

    # 60 mm from the butt tip, on a centreline anchored at the butt cross-section.
    tip = pts[np.argmin((pts - centre) @ axis)]
    near_butt = pts[(pts - tip) @ axis <= 0.030]
    base = near_butt.mean(axis=0)
    samples = [0.02, 0.04, 0.06, 0.08, 0.10, 0.15, 0.20]
    length, rows, radii = profile(pts, axis, base, tip, samples)
    handle_rows = [r["radius_max_m"] for r in rows
                   if 0.020 <= r["u_from_butt_m"] <= min(0.100, 0.35 * length)
                   and r["radius_max_m"] > 0]
    handle_median = float(np.median(handle_rows)) if handle_rows else None

    inset = 0.060
    moved = False
    r60 = radii[2]
    if handle_median and r60 and r60 > max(handle_median * 1.35, handle_median + 0.006):
        inset, moved = settle_inset(rows, 0.060, handle_median, min(0.35, length * 0.5))
    right_line = axis_point(tip, base, axis, inset)
    right_hand, right_slab = slab_centre(pts, axis, tip, inset)
    right_lateral_mm = (None if right_hand is None
                        else round(float(np.linalg.norm(right_hand - right_line)) * 1000.0, 3))
    if katana_ends is not None:
        gbin = max(range(len(rows)), key=lambda i: rows[i]["radius_max_m"])
        katana_ends["guard_bin"] = gbin
        katana_ends["guard_from_butt_m"] = round(rows[gbin]["u_from_butt_m"], 6)
        katana_ends["handle_span_butt_to_guard_m"] = round(rows[gbin]["u_from_butt_m"], 6)

    support_hand, support_note, support_slab, support_lateral_mm = None, None, None, None
    record["two_handed_asset"] = record["two_handed"]
    record["two_handed"] = name in ("Fire_Axe", "Pool_cue", "SledgeHammer")
    if record["two_handed"]:
        flare = flare_start(rows, handle_median, length)
        limit = max(inset + 0.02, flare - 0.040)
        support_u = min(inset + 0.300, limit)
        if support_u <= inset + 0.020:
            support_note = "support position would overlap rightHand after the head-flare limit"
        else:
            support_line = axis_point(tip, base, axis, support_u)
            support_hand, support_slab = slab_centre(pts, axis, tip, support_u)
            if support_hand is None:
                support_note = "no slab with >=4 vertices at the support station"
            else:
                support_lateral_mm = round(float(np.linalg.norm(support_hand - support_line)) * 1000.0, 3)
                support_note = "inset %.3f m; head flare starts %.3f m; slab +/-%.0f mm" % (
                    support_u, flare, support_slab * 1000.0)

    # Current Hand_R offset: slot 0.  A zero offset holds the mesh origin.
    h = next((o for o in item.get("offsets", []) if o["slot"] == 0), None)
    cur_pos = h["position"] if h else [0.0, 0.0, 0.0]
    cur_eul = h["rotation_euler"] if h else [0.0, 0.0, 0.0]
    held = held_point(cur_pos, cur_eul)
    distance = (None if right_hand is None
                else float(np.linalg.norm(held - right_hand)))
    control_parts = None
    if name == "Katana" and katana_ends is not None:
        guard_u = katana_ends["guard_from_butt_m"]
        u_held = float((held - tip) @ axis)
        centre_held, held_slab = slab_centre(pts, axis, tip, u_held)
        lateral_held = (None if centre_held is None
                        else round(float(np.linalg.norm(held - centre_held)) * 1000.0, 3))
        right_u = float(inset)
        if right_hand is not None:
            delta = held - right_hand
            axial_diff = round((u_held - right_u) * 1000.0, 3)
            lateral_diff = round(float(np.linalg.norm(delta - axis * float(delta @ axis))) * 1000.0, 3)
        else:
            axial_diff = lateral_diff = None
        control_parts = {
            "handle_span_butt_to_guard_m": guard_u,
            "shipped_held_point": rnd(held),
            "held_mm_from_butt": round(u_held * 1000.0, 3),
            "held_mm_from_guard": round((guard_u - u_held) * 1000.0, 3),
            "held_inside_handle": bool(0.0 <= u_held <= guard_u),
            "held_lateral_from_handle_centre_mm": lateral_held,
            "held_slab_half_width_mm": round(held_slab * 1000.0, 1),
            "right_hand_axial_mm": round(right_u * 1000.0, 3),
            "axial_diff_held_minus_right_hand_mm": axial_diff,
            "lateral_diff_held_vs_right_hand_mm": lateral_diff,
        }

    record.update({
        "axis_conversion": (
            "none: the FBX Vertices arrays are used as Unity mesh-local/root-child coordinates. "
            "Unity imports this Y-up FBX with bakeAxisConversion=0; the FBX root Model's -90 deg X "
            "rotation is the root GameObject transform (repeated by the prefab), not vertex data. "
            "Unit chain: UnitScaleFactor 1.0 (cm) x 0.01 x node scale 100 = 1.0, so raw values are metres. "
            "Verified by parse_fbx raw bbox == Blender import world bbox with identity object matrix."),
        "long_axis": {
            "method": "PCA (largest covariance eigenvector)",
            "direction_butt_to_head": rnd(axis),
            "eigenvalues_m2": rnd(eig),
            "length_m": round(length, 6),
            "bbox_extent_m": rnd(pts.max(axis=0) - pts.min(axis=0)),
        },
        "origin": {
            "position": [0.0, 0.0, 0.0],
            "origin_to_butt_axial_m": round(float((np.zeros(3) - tip) @ axis), 6),
            "origin_to_butt_3d_m": round(float(np.linalg.norm(tip)), 6),
            "origin_to_butt_fraction_of_length": round(float((np.zeros(3) - tip) @ axis) / length, 4),
            "origin_to_butt_vector": rnd(tip - np.zeros(3)),
            "origin_lateral_offset_m": round(float(np.linalg.norm(
                (np.zeros(3) - base) - axis * float((np.zeros(3) - base) @ axis))), 6),
        },
        "end_margin_ratio": round(margin, 6) if margin else None,
        "end_decision_weak": weak,
        "ends": {
            "rule": HEAD_RULE[name],
            "butt": {"position": rnd(tip), "end_stats": butt_end},
            head_label: {"position": rnd(axis_point(tip, base, axis, length)), "end_stats": head_end},
            "end_scores_note": "median radial extent in the outer 10% of the axial span",
            "end_margin_ratio": round(margin, 6) if margin else None,
            "end_decision_weak": weak,
            "katana_guard_landmark": katana_ends,
        },
        "right_hand": {
            "position": rnd(right_hand),
            "inset_from_butt_m": round(inset, 6),
            "flagged_moved": bool(moved),
            "on_handle_lateral_mm": right_lateral_mm,
            "slab_half_width_mm": round(right_slab * 1000.0, 1),
            "note": ("moved inward from 60 mm: flared butt cap; " if moved else "60 mm from butt; ")
                    + "position is the 2D bbox centre of the axial slab, not the PCA line",
        },
        "handle_median_radius_m": round(handle_median, 6) if handle_median else None,
        "support_hand": None if support_hand is None else {
            "position": rnd(support_hand),
            "on_handle_lateral_mm": support_lateral_mm,
            "slab_half_width_mm": round(support_slab * 1000.0, 1) if support_slab else None,
            "note": support_note,
        },
        "support_note": support_note,
        "current_hand_r_offset": {
            "slot": 0,
            "position": cur_pos,
            "rotation_euler_deg": cur_eul,
            "held_point_mesh_local": rnd(held),
            "distance_to_right_hand_m": None if distance is None else round(distance, 6),
            "distance_to_right_hand_mm": None if distance is None else round(distance * 1000.0, 3),
        },
        "control_parts": control_parts,
        "profile_csv": os.path.join(OUT, name + "_profile.csv"),
        "render_png": os.path.join(OUT, name + ".png"),
    })

    with open(record["profile_csv"], "w", newline="", encoding="utf-8") as fh:
        writer = csv.DictWriter(fh, fieldnames=["weapon", "bin", "u_from_butt_m", "u_to_m", "radius_max_m", "vertex_count"])
        writer.writeheader()
        for row in rows:
            writer.writerow({"weapon": name, **row})

    markers = {"axis": axis, "items": [
        {"key": "origin", "label": "origin", "position": [0, 0, 0], "colour": (1.0, 0.8, 0.0), "dy": 0.045},
        {"key": "butt", "label": "butt", "position": tip, "colour": (1.0, 0.15, 0.1), "dy": 0.060},
        {"key": head_label, "label": head_label, "position": axis_point(tip, base, axis, length), "colour": (0.0, 0.8, 1.0), "dy": -0.045},
    ]}
    if right_hand is not None:
        markers["items"].append({"key": "right", "label": "rightHand", "position": right_hand,
                                 "colour": (0.1, 1.0, 0.2), "dy": 0.022})
    if support_hand is not None:
        markers["items"].append({"key": "support", "label": "supportHand", "position": support_hand, "colour": (1.0, 0.1, 1.0), "dy": -0.040})
    try:
        render_mesh(pts, fbx["faces"], markers, record["render_png"], length)
    except Exception as exc:  # noqa: BLE001
        record["render_error"] = repr(exc)
    return record, rows


def main():
    os.makedirs(OUT, exist_ok=True)
    records = []
    for name, model, data_name in WEAPONS:
        record, _rows = measure(name, model, data_name)
        records.append(record)
        print("%-12s butt=%s rightHand=%s origin3d=%s margin=%s weak=%s lateralShift=%s" % (
            name,
            record.get("ends", {}).get("butt", {}).get("position"),
            record.get("right_hand", {}).get("position"),
            record.get("origin", {}).get("origin_to_butt_3d_m"),
            record.get("end_margin_ratio"),
            record.get("end_decision_weak"),
            record.get("right_hand", {}).get("on_handle_lateral_mm")))
    with open(os.path.join(OUT, "grip-ends.json"), "w", encoding="utf-8") as fh:
        json.dump(records, fh, indent=1)
    print("WROTE", os.path.join(OUT, "grip-ends.json"))


if __name__ == "__main__":
    main()
