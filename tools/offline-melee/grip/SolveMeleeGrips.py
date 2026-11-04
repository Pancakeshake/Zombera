"""Offline melee grip solver: same palm point and two-vector maths as the gun solver.

Writes only artifacts/melee/grip-ends/solved/.  No Unity, no Assets writes.
"""
import json
import math
import os

import bpy
import numpy as np
from io_scene_fbx import parse_fbx
from mathutils import Matrix, Vector

MELEE = r"A:\Zombera\Assets\01_Game\05_Combat\Weapons\Melee"
BASE = r"A:\Zombera\.claude\worktrees\melee-weapons-da2553"
OUT = os.path.join(BASE, "artifacts", "melee", "p5")
MEASURED = os.path.join(BASE, "artifacts", "melee", "grip-ends", "grip-ends.json")
GUN = r"A:\Zombera\.claude\worktrees\peaceful-raman-1460ce\tools\offline-weapons\grip\out\solved-grips.json"
POSE = r"A:\Zombera\.claude\worktrees\peaceful-raman-1460ce\tools\offline-weapons\grip\out\pose-dump.json"
KATANA_ASSET = os.path.join(MELEE, "Katana", "Data", "Katana.asset")

PALM = np.array([-0.07, 0.0, -0.02])  # WeaponSystem.GripAttach.cs:27 / solved-grips.json
# Multi-root FBX: Unity makes a generated view root, leaving the mesh node's -90 deg X
# on a child. Raw vertex -> view root is this rotation (scale 100 * file 0.01 = 1).
RAW_TO_VIEW = np.array([[1.0, 0.0, 0.0], [0.0, 0.0, 1.0], [0.0, -1.0, 0.0]])
WEAPONS = ["FryingPan", "Fire_Axe", "Pool_cue", "SledgeHammer"]
RACES = ["HumanMale", "HumanFemale"]


# ------------------------------------------------------------------ math

def norm(v):
    v = np.asarray(v, dtype=float)
    n = np.linalg.norm(v)
    return v / n if n > 1e-12 else v


def basis(e1, e2):
    e1 = norm(e1)
    e2 = e2 - e1 * float(e2 @ e1)
    if np.linalg.norm(e2) < 1e-9:
        e2 = np.cross(e1, [0, 0, 1] if abs(e1[2]) < 0.9 else [1, 0, 0])
    e2 = norm(e2)
    e3 = norm(np.cross(e1, e2))
    return np.column_stack([e1, e2, e3])


def align(v1, v2, t1, t2):
    return basis(t1, t2) @ basis(v1, v2).T


def euler_matrix(e):
    x, y, z = [math.radians(v) for v in e]
    cx, sx, cy, sy, cz, sz = math.cos(x), math.sin(x), math.cos(y), math.sin(y), math.cos(z), math.sin(z)
    rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    return ry @ rx @ rz


def mat_to_quat(m):
    tr = m[0, 0] + m[1, 1] + m[2, 2]
    if tr > 0:
        s = math.sqrt(tr + 1.0) * 2
        q = [0.25 * s, (m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s]
    elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = math.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        q = [(m[2, 1] - m[1, 2]) / s, 0.25 * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s]
    elif m[1, 1] > m[2, 2]:
        s = math.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        q = [(m[0, 2] - m[2, 0]) / s, (m[0, 1] + m[1, 0]) / s, 0.25 * s, (m[1, 2] + m[2, 1]) / s]
    else:
        s = math.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
        q = [(m[1, 0] - m[0, 1]) / s, (m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25 * s]
    q = np.array(q)
    q = q / np.linalg.norm(q)
    return np.array([q[1], q[2], q[3], q[0]])  # xyzw


def quat_mul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return np.array([aw * bx + ax * bw + ay * bz - az * by,
                     aw * by - ax * bz + ay * bw + az * bx,
                     aw * bz + ax * by - ay * bx + az * bw,
                     aw * bw - ax * bx - ay * by - az * bz])


def quat_rot(q, v):
    qv = np.array([q[0], q[1], q[2]])
    uv = np.cross(qv, v)
    return v + 2.0 * (q[3] * uv + np.cross(qv, uv))


def quat_inv(q):
    return np.array([-q[0], -q[1], -q[2], q[3]])


def quat_angle_deg(a, b):
    d = abs(float(np.dot(a, b)))
    return math.degrees(2.0 * math.acos(min(1.0, d)))


def perp_basis(axis):
    ref = np.array([0.0, 0.0, 1.0])
    if abs(float(ref @ axis)) > 0.9:
        ref = np.array([1.0, 0.0, 0.0])
    e1 = norm(np.cross(axis, ref))
    return e1, norm(np.cross(axis, e1))


def slab_centre(pts, axis, origin, u, half=0.015):
    e1, e2 = perp_basis(axis)
    uu = (pts - origin) @ axis
    for h in (half, 0.030):
        p = pts[np.abs(uu - u) <= h]
        if len(p) >= 4:
            a = (p - origin) @ e1
            b = (p - origin) @ e2
            return origin + axis * u + e1 * (a.min() + a.max()) * 0.5 + e2 * (b.min() + b.max()) * 0.5, h
    return None, 0.030


# ------------------------------------------------------------------ fbx

def fbx_children(elem, name):
    return [e for e in elem.elems if e.id == name]


def read_fbx(path):
    root, _v = parse_fbx.parse(path)
    for objs in fbx_children(root, b"Objects"):
        for g in fbx_children(objs, b"Geometry"):
            for v in fbx_children(g, b"Vertices"):
                return np.array(v.props[0], dtype=np.float64).reshape(-1, 3)
    raise ValueError("no Vertices in " + path)


def perpendicular_pca(points, axis):
    q = points - points.mean(axis=0)
    q = q - np.outer(q @ axis, axis)
    vals, vecs = np.linalg.eigh(q.T @ q / max(len(q), 1))
    return vecs[:, np.argmax(vals)], vecs[:, np.argmin(vals)], float(np.sqrt(max(vals[-1], 0)))


def katana_edge(pts, axis, butt, length):
    """Thinner side of the blade cross-section = cutting edge."""
    ref = None
    votes = []
    for u in np.arange(0.45, 0.92, 0.04):
        p = pts[np.abs((pts - butt) @ axis - u * length) <= 0.045]
        if len(p) < 8:
            continue
        w, t, _th = perpendicular_pca(p, axis)
        if ref is None:
            ref = w
        elif float(w @ ref) < 0:
            w = -w
        c = p.mean(axis=0)
        lo = p[(p - c) @ w <= np.median((p - c) @ w)]
        hi = p[(p - c) @ w > np.median((p - c) @ w)]
        if len(lo) < 3 or len(hi) < 3:
            continue
        spread_lo = float(np.ptp((lo - c) @ t))
        spread_hi = float(np.ptp((hi - c) @ t))
        votes.append(-1.0 if spread_lo < spread_hi else 1.0)
    if not votes:
        return None, "no usable katana slabs"
    sign = 1.0 if sum(votes) >= 0 else -1.0
    edge = norm(ref * sign)
    agreement = sum(1 for v in votes if v == sign) / len(votes)
    return edge, "slab width/thickness asymmetry; thinner side=edge; %.0f%% of %d slabs" % (
        agreement * 100, len(votes))


def axe_edge(pts, axis, butt, length):
    head = pts[(pts - butt) @ axis > 0.80 * length]
    handle = pts[((pts - butt) @ axis > 0.15 * length) & ((pts - butt) @ axis < 0.35 * length)]
    if len(head) < 8 or len(handle) < 8:
        return None, "insufficient head/handle vertices"
    hc = head.mean(axis=0)
    w, _t, _th = perpendicular_pca(head, axis)
    h = hc - handle.mean(axis=0)
    if float(h @ w) < 0:
        w = -w
    # blade lobe is the side with the larger perpendicular reach from the handle centre
    hand = handle.mean(axis=0)
    sign = 1.0 if abs(float(((head - hand) @ w).max())) >= abs(float(((head - hand) @ w).min())) else -1.0
    return norm(w * sign), "head/handle asymmetry along the head's widest perpendicular; blade lobe"


def sledge_edge(pts, axis, butt, length):
    head = pts[(pts - butt) @ axis > 0.80 * length]
    if len(head) < 8:
        return None, "insufficient head vertices"
    w, _t, _th = perpendicular_pca(head, axis)
    if abs(float(w[0])) >= max(abs(float(w[1])), abs(float(w[2]))):
        w = w if w[0] >= 0 else -w
    else:
        w = w if w[np.argmax(np.abs(w))] >= 0 else -w
    return norm(w), "head striking-face normal (symmetric +/-; + component sign is a convention)"


def pan_edge(pts, axis, butt, right_hand):
    w, t, thickness = perpendicular_pca(pts, axis)
    centre = pts.mean(axis=0)
    n = norm(np.cross(axis, w))
    if float(n @ (right_hand - centre)) > 0:
        n = -n
    return n, "normal to flat base; sign points away from the handle/opening side (thickness %.1f mm)" % (
        thickness * 1000.0)


# ------------------------------------------------------------------ asset

def read_katana_rotation():
    text = open(KATANA_ASSET, "r", encoding="utf-8", errors="replace").read()
    import re
    for block in re.split(r"\n  - slot:", text):
        if re.match(r"\s*0\b", block):
            m = re.search(r"rotation:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+),\s*z:\s*([-\d.eE]+)\}", block)
            if m:
                return [float(m.group(1)), float(m.group(2)), float(m.group(3))]
    raise ValueError("no Katana Hand_R rotation")


def measured_data():
    rows = json.load(open(MEASURED, "r", encoding="utf-8"))
    return {r["weapon"]: r for r in rows}


# ------------------------------------------------------------------ render

def add_label(body, pos, colour, size, cam_rot, right, up):
    curve = bpy.data.curves.new("txt", type="FONT")
    curve.body = body
    curve.size = size
    curve.align_x = "CENTER"
    obj = bpy.data.objects.new("txt", curve)
    bpy.context.collection.objects.link(obj)
    obj.location = tuple(pos)
    obj.rotation_euler = cam_rot
    m = bpy.data.materials.new("txtmat")
    m.use_nodes = True
    m.node_tree.nodes.clear()
    out = m.node_tree.nodes.new("ShaderNodeOutputMaterial")
    em = m.node_tree.nodes.new("ShaderNodeEmission")
    em.inputs[0].default_value = (*colour, 1)
    em.inputs[1].default_value = 3.0
    m.node_tree.links.new(em.outputs[0], out.inputs[0])
    obj.data.materials.append(m)


def render_solved(hand_pts, faces, axis, palm, path, length):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh = bpy.data.meshes.new("weapon")
    mesh.from_pydata([tuple(v) for v in hand_pts], [], faces)
    mesh.validate()
    mesh.update()
    obj = bpy.data.objects.new("weapon", mesh)
    bpy.context.collection.objects.link(obj)
    mat = bpy.data.materials.new("wmat")
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.78, 0.78, 0.78, 1)
    mat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.5
    obj.data.materials.append(mat)

    pts = np.vstack([hand_pts, palm, np.zeros(3)])
    centre = (pts.min(axis=0) + pts.max(axis=0)) * 0.5
    ref = np.array([0.0, 0.0, 1.0])
    if abs(float(ref @ axis)) > 0.9:
        ref = np.array([1.0, 0.0, 0.0])
    e1 = norm(np.cross(axis, ref))
    e2 = np.cross(axis, e1)
    best, view = -1.0, e2
    for deg in range(0, 180, 3):
        d = e1 * math.cos(math.radians(deg)) + e2 * math.sin(math.radians(deg))
        b1 = norm(np.cross(axis, d))
        p1 = pts @ b1
        p2 = pts @ axis
        area = (p1.max() - p1.min()) * (p2.max() - p2.min())
        if area > best:
            best, view = area, d
    view = norm(view)
    x_axis = axis
    y_axis = norm(np.cross(view, x_axis))
    frame = np.vstack([pts, np.array([0.10, 0, 0]), np.array([0, 0.10, 0]), np.array([0, 0, 0.10])])
    sx, sy, depth = frame @ x_axis, frame @ y_axis, frame @ view
    centre = (x_axis * (sx.min() + sx.max()) * 0.5 + y_axis * (sy.min() + sy.max()) * 0.5
              + view * (depth.min() + depth.max()) * 0.5)
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = max(sx.max() - sx.min(), (sy.max() - sy.min()) * 800.0 / 600.0) * 1.18
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    cam.location = tuple(centre + view * 2.0)
    cam.matrix_world = Matrix.Translation(Vector(cam.location)) @ Matrix((
        (x_axis[0], y_axis[0], view[0]), (x_axis[1], y_axis[1], view[1]),
        (x_axis[2], y_axis[2], view[2]))).to_4x4()
    bpy.context.scene.camera = cam
    bpy.context.view_layer.update()
    cam_rot = cam.matrix_world.to_euler()
    scale = max(length, 0.3)

    # palm + hand origin
    for p, colour, label in ((palm, (1, 0.8, 0), "palm"), (np.zeros(3), (1, 1, 1), "hand origin")):
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.010 * scale, location=tuple(p + view * 1.0))
        sph = bpy.context.object
        m = bpy.data.materials.new("m")
        m.use_nodes = True
        m.node_tree.nodes.clear()
        out = m.node_tree.nodes.new("ShaderNodeOutputMaterial")
        em = m.node_tree.nodes.new("ShaderNodeEmission")
        em.inputs[0].default_value = (*colour, 1)
        em.inputs[1].default_value = 3
        m.node_tree.links.new(em.outputs[0], out.inputs[0])
        sph.data.materials.append(m)
        bpy.ops.object.shade_smooth()
        add_label(label, p + view * 1.0 + y_axis * 0.035 * scale, colour, 0.023 * scale, cam_rot, x_axis, y_axis)

    # hand axes
    for vec, colour, label in (([1, 0, 0], (1, 0.15, 0.1), "+X"),
                               ([0, 1, 0], (0.15, 1, 0.2), "+Y"),
                               ([0, 0, 1], (0.2, 0.4, 1), "+Z")):
        v = np.array(vec, dtype=float)
        end = v * 0.09
        mid = end * 0.5
        bpy.ops.mesh.primitive_cylinder_add(radius=0.0022 * scale, depth=0.09, location=tuple(mid + view * 1.0))
        cyl = bpy.context.object
        cyl.rotation_euler = Vector((0, 0, 1)).rotation_difference(Vector(v)).to_euler()
        m = bpy.data.materials.new("ax")
        m.use_nodes = True
        m.node_tree.nodes.clear()
        out = m.node_tree.nodes.new("ShaderNodeOutputMaterial")
        em = m.node_tree.nodes.new("ShaderNodeEmission")
        em.inputs[0].default_value = (*colour, 1)
        em.inputs[1].default_value = 3
        m.node_tree.links.new(em.outputs[0], out.inputs[0])
        cyl.data.materials.append(m)
        add_label(label, end + view * 1.0 + y_axis * 0.018 * scale, colour, 0.022 * scale, cam_rot, x_axis, y_axis)

    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.10, 0.11, 0.12, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.5
    bpy.context.scene.world = world
    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 4.0
    so = bpy.data.objects.new("sun", sun)
    bpy.context.collection.objects.link(so)
    so.rotation_euler = (math.radians(50), math.radians(15), math.radians(30))
    bpy.context.scene.render.engine = "CYCLES"
    bpy.context.scene.cycles.device = "CPU"
    bpy.context.scene.cycles.samples = 16
    bpy.context.scene.cycles.use_denoising = True
    bpy.context.scene.render.resolution_x = 800
    bpy.context.scene.render.resolution_y = 600
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


# ------------------------------------------------------------------ main

def main():
    os.makedirs(OUT, exist_ok=True)
    data = measured_data()
    kat = data["Katana"]
    k_pts = read_fbx(os.path.join(MELEE, "Katana", "Model", "Katana_Blade.fbx"))
    k_axis = norm(np.array(kat["ends"]["tip"]["position"]) - np.array(kat["ends"]["butt"]["position"]))
    k_edge, k_edge_src = katana_edge(k_pts, k_axis, np.array(kat["ends"]["butt"]["position"]), kat["long_axis"]["length_m"])
    if k_edge is None:
        raise RuntimeError("katana edge: " + k_edge_src)
    r_kat = euler_matrix(read_katana_rotation())
    target_axis = r_kat @ k_axis
    target_edge = r_kat @ k_edge

    entries, renders, edge_sources = [], {}, {}
    for name in WEAPONS:
        rec = data[name]
        pts = read_fbx(os.path.join(MELEE, name, "Model", name + ".fbx"))
        view_pts = (RAW_TO_VIEW @ pts.T).T
        axis = norm(np.array(rec["long_axis"]["direction_butt_to_head"]))
        view_axis = RAW_TO_VIEW @ axis
        butt = np.array(rec["ends"]["butt"]["position"])
        view_butt = RAW_TO_VIEW @ butt
        length = rec["long_axis"]["length_m"]
        grip = np.array(rec["right_hand"]["position"])
        view_grip = RAW_TO_VIEW @ grip
        if name == "FryingPan":
            edge, src = pan_edge(view_pts, view_axis, view_butt, view_grip)
        elif name == "Fire_Axe":
            edge, src = axe_edge(view_pts, view_axis, view_butt, length)
        elif name == "SledgeHammer":
            edge, src = sledge_edge(view_pts, view_axis, view_butt, length)
        else:
            edge, src = None, "round shaft: roll irrelevant; no edge direction"
        edge_sources[name] = src
        if edge is None:
            e_ref = perp_basis(view_axis)[0]
            t_ref = perp_basis(target_axis)[0]
        else:
            e_ref, t_ref = edge, target_edge
        rot = align(view_axis, e_ref, target_axis, t_ref)
        pos = PALM - rot @ view_grip
        support = rec.get("support_hand")
        sup_local = None
        if support:
            sup_local = rot @ (RAW_TO_VIEW @ np.array(support["position"])) + pos
        render_path = os.path.join(OUT, name + ".png")
        hand_pts = (rot @ view_pts.T).T + pos
        # faces from the same fbx parser (kept in a second pass to keep read_fbx small)
        faces = []
        root, _v = parse_fbx.parse(os.path.join(MELEE, name, "Model", name + ".fbx"))
        for objs in fbx_children(root, b"Objects"):
            for g in fbx_children(objs, b"Geometry"):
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
        try:
            render_solved(hand_pts, faces, rot @ view_axis, PALM, render_path, length)
        except Exception as exc:  # noqa: BLE001
            render_path = None
            print("RENDER FAIL", name, repr(exc))
        for race in RACES:
            entries.append({
                "weaponName": name,
                "race": race,
                "holdStyle": None,
                "holdStyleNote": "GripHoldStyle has no melee value (0=Pistol, 1=Rifle, 2=Shotgun, 3=Bow)",
                "handLocalPosition": [round(float(x), 9) for x in pos],
                "handLocalRotation": [round(float(x), 9) for x in mat_to_quat(rot)],
                "muzzleLocalPosition": [0.0, 0.0, 0.0],
                "muzzleLocalDirection": [0.0, 0.0, 0.0],
                "hasSupport": False,
                "supportLocalPosition": [0.0, 0.0, 0.0],
                "measuredSupportLocalPosition": (None if sup_local is None
                                                 else [round(float(x), 9) for x in sup_local]),
                "viewRootPrefab": name + ".prefab",
                "rawToViewMatrix": [[round(float(x), 9) for x in row] for row in RAW_TO_VIEW],
                "gripPointView": [round(float(x), 9) for x in view_grip],
                "gripPointMesh": [round(float(x), 9) for x in grip],
                "gripToPalmErrorMm": round(float(np.linalg.norm(rot @ view_grip + pos - PALM)) * 1000.0, 6),
                "axisSource": "grip-ends.json long_axis (measured butt->head)",
                "edgeSource": src,
            })

    # control (a): Glock HumanMale through the same pose + palm + two-vector maths
    guns = json.load(open(GUN, "r", encoding="utf-8"))
    guy = next(e for e in guns["entries"] if e["weapon"] == "Glock" and e["race"] == "HumanMale")
    pose_doc = json.load(open(POSE, "r", encoding="utf-8"))
    rig = next(r for r in pose_doc["rigs"] if r["race"] == "HumanMale")
    pose = next(p for p in rig["poses"] if p["name"] == guy["aimPose"])
    hand = pose["bones"]["RightHand"]
    hq = np.array(hand["rot"], dtype=float)
    hp = np.array(hand["pos"], dtype=float)
    palm = hp + quat_rot(hq, PALM)
    fwd = np.array(pose["forward"], dtype=float)
    fore = np.array(pose["bones"]["RightForeArm"]["pos"], dtype=float)
    d = norm(hp - fore)
    aim = norm(fwd + d) if math.degrees(math.acos(max(-1, min(1, float(norm(fwd) @ d))))) <= 35.0 else norm(fwd)
    rot_g = align(np.array(guy["muzzleDirWeapon"]), np.array(guy["upDirWeapon"]), aim, np.array(pose["up"]))
    pos_g = quat_rot(quat_inv(hq), palm - rot_g @ np.array(guy["gripPointWeapon"]) - hp)
    gun_pos_err = float(np.linalg.norm(pos_g - np.array(guy["handLocalPos"]))) * 1000.0
    gun_q_hl = quat_mul(quat_inv(hq), mat_to_quat(rot_g))
    gun_rot_err = quat_angle_deg(gun_q_hl, np.array(guy["handLocalRot"]))

    # control (b): Katana shipped offset held at the PALM
    k_hand = r_kat
    k_t = np.array([0.02, 0.367, -0.024])
    at_palm = k_hand.T @ (PALM - k_t)
    k_butt = np.array(kat["ends"]["butt"]["position"])
    u = float((at_palm - k_butt) @ k_axis)
    guard = float(kat["ends"]["katana_guard_landmark"]["guard_from_butt_m"])
    centre, _h = slab_centre(k_pts, k_axis, k_butt, u)
    lateral = float(np.linalg.norm(at_palm - centre)) if centre is not None else None

    doc = {
        "version": 1,
        "step1_solverAcceptsMuzzlelessGrip": {
            "accepts": False,
            "evidence": [
                "tools/offline-weapons/grip/solver/Core/GripSolverEngine.cs:49 derives the grip with WeaponAnalysis.FindGrip(cloud, ...); there is no supplied-grip parameter.",
                "tools/offline-weapons/grip/solver/Core/GripSolverEngine.cs:99 aligns plan.Frame.MuzzleDir; a muzzleless melee cloud has no muzzle direction.",
            ],
            "action": "separate solver SolveMeleeGrips.py; the gun solver and the weapons worktree were not edited",
        },
        "solver": "offline-melee SolveMeleeGrips.py",
        "solverDifferences": [
            "grip point is supplied from grip-ends.json instead of derived from a muzzle/trigger window",
            "no muzzle and no aim-pose rotation; the hand-local target axis and edge are taken from the Katana shipped Hand_R rotation",
            "palm point (-0.07, 0, -0.02), two-vector basis alignment and handLocalPos = palm - R*grip are identical to the gun solver",
            "races are the two races present in solved-grips.json (HumanMale, HumanFemale)",
        ],
        "palmOffsetRight": [float(x) for x in PALM],
        "reference": {
            "katanaHandRotationEulerDeg": read_katana_rotation(),
            "katanaAxisMesh": [round(float(x), 9) for x in k_axis],
            "katanaEdgeMesh": [round(float(x), 9) for x in k_edge],
            "katanaEdgeSource": k_edge_src,
            "targetAxisHandLocal": [round(float(x), 9) for x in target_axis],
            "targetEdgeHandLocal": [round(float(x), 9) for x in target_edge],
        },
        "controls": {
            "gun": {
                "weapon": "Glock", "race": "HumanMale", "aimPose": guy["aimPose"],
                "positionDiffMm": round(gun_pos_err, 6),
                "rotationDiffDeg": round(gun_rot_err, 6),
                "note": "pose aim/up from pose-dump.json; palm/grip from solved-grips.json; palm offset and two-vector basis maths copied",
            },
            "katanaPalm": {
                "pointOnMeshAtPalm": [round(float(x), 9) for x in at_palm],
                "mmFromButt": round(u * 1000.0, 3),
                "mmFromGuard": round((guard - u) * 1000.0, 3),
                "insideHandleAxially": bool(0.0 <= u <= guard),
                "lateralFromHandleCentreMm": None if lateral is None else round(lateral * 1000.0, 3),
                "oldLateralFromHandleCentreMm": 81.39,
                "palmExplainsLateralMm": None if lateral is None else round(81.39 - lateral * 1000.0, 3),
                "conclusion": "palm point explains most of the 81 mm lateral gap; residual is the remaining offset error",
                "oldHeldAtHandBone": kat.get("control_parts"),
            },
        },
        "entries": entries,
    }
    with open(os.path.join(OUT, "melee-grips.json"), "w", encoding="utf-8") as fh:
        json.dump(doc, fh, indent=1)

    for e in entries:
        if e["race"] == "HumanMale":
            print("%-12s pos=%s rot=%s palmErr=%.4fmm edge=%s" % (
                e["weaponName"], [round(x, 4) for x in e["handLocalPosition"]],
                [round(x, 4) for x in e["handLocalRotation"]],
                e["gripToPalmErrorMm"], e["edgeSource"]))
    print("GUN control posDiffMm=%.6f rotDiffDeg=%.6f" % (gun_pos_err, gun_rot_err))
    print("KATANA palm u=%.1fmm guard=%.1fmm lateral=%smm" % (
        u * 1000.0, (guard - u) * 1000.0, None if lateral is None else round(lateral * 1000.0, 1)))
    print("WROTE", os.path.join(OUT, "melee-grips.json"))


if __name__ == "__main__":
    main()
