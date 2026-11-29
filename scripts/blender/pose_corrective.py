"""Build a pose-specific garment correction on the probe's skinned candidate."""
import math
import os
import sys

import bpy
import numpy as np

if __name__ == "__main__":
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import garment_fit_pass as fit


def _skin_matrices(obj, basis):
    if obj.data.shape_keys is None:
        return fit._jacobians(obj, basis, fit._posed_coords(obj))

    # Later poses need the same armature and weights, but a keyless mesh for finite differences.
    probe = obj.copy()
    mesh = obj.data.copy()
    try:
        probe.data = mesh
        bpy.context.scene.collection.objects.link(probe)
        probe.shape_key_clear()
        fit._write_rest(probe, basis)
        return fit._jacobians(probe, basis, fit._posed_coords(probe))
    finally:
        bpy.data.objects.remove(probe, do_unlink=True)
        bpy.data.meshes.remove(mesh)


def _next_total(total, pushes, matrices, edges, spread, max_push):
    step = fit._rest_pushes(matrices, fit._spread(pushes, edges, spread))
    return fit._clamp(total + fit._clamp(step, 0.008), max_push)


def build_corrective(obj, rig, body, pose, set_pose, body_tree, fan, samples,
                     clearance=0.004, iters=6, spread=2, max_push=0.04, log=print) -> dict:
    """Fit corr_<pose> from Basis and count remaining contacts with that key at full value."""
    keys = obj.data.shape_keys
    points = keys.reference_key.data if keys else obj.data.vertices
    basis = np.array([point.co for point in points], dtype=float).reshape(-1, 3)
    triangles, owners, edges = fit._topology(obj.data, fan)
    weights = [np.array((u, v, 1 - u - v)) for u, v in samples]
    clearance = np.broadcast_to(clearance, (len(basis),))
    total = np.zeros_like(basis)
    completed = 0
    key = None
    try:
        set_pose(rig, pose)
        matrices = _skin_matrices(obj, basis)
        tree = body_tree(body)
        if keys is None:
            obj.shape_key_add(name="Basis", from_mix=False)
        key = obj.shape_key_add(name="corr_" + pose, from_mix=False)
        key.value = 1.0
        while True:
            pushes, inside = fit._pose_pushes(tree, fit._posed_coords(obj), triangles, owners, weights, clearance)
            if not any(inside) or completed >= iters:
                break
            delta = _next_total(total, pushes, matrices, edges, spread, max_push)
            coords = (basis + delta).astype(np.float32)
            key.data.foreach_set("co", coords.ravel())
            key.id_data.update_tag()
            total = coords - basis
            completed += 1
            log("CORRECTIVE %s %s iteration=%d inside_before=%s" % (obj.name, pose, completed, inside))
    finally:
        if key is not None:
            key.value = 0.0
        set_pose(rig, "apose")

    mm = np.linalg.norm(total, axis=1) * 1000
    return {"pose": pose, "iters": completed, "moved": int(np.count_nonzero(mm)),
            "delta_max_mm": float(mm.max(initial=0)), "delta_p95_mm": float(np.percentile(mm, 95)) if mm.size else 0.0,
            "left_inside": inside}


def build_smooth_corrective(obj, rig, pose, set_pose, iters=15, radius=0.15, max_push=0.03, log=print) -> dict:
    """A10 wave 7: Taubin-smooth the posed mesh within radius of both Arm bone heads and store it as corr_<pose>.

    It removes folds the skinning makes at the armholes (the raised-arm fin), not body contacts.
    """
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    from source_fair import taubin
    keys = obj.data.shape_keys
    points = keys.reference_key.data if keys else obj.data.vertices
    basis = np.array([point.co for point in points], dtype=float).reshape(-1, 3)
    edges = np.array([tuple(e.vertices) for e in obj.data.edges], dtype=int).reshape(-1, 2)
    rest = basis @ np.array(obj.matrix_world)[:3, :3].T + np.array(obj.matrix_world)[:3, 3]
    heads = [np.array(rig.matrix_world @ rig.data.bones[side + "Arm"].head_local) for side in ("Left", "Right")]
    region = np.min([np.linalg.norm(rest - h, axis=1) for h in heads], axis=0) < radius
    set_pose(rig, pose)
    try:
        matrices = _skin_matrices(obj, basis)
        posed = fit._posed_coords(obj)
        pushes = taubin(posed, edges, ~region, iters) - posed
        total = fit._clamp(fit._rest_pushes(matrices, pushes), max_push)
    finally:
        set_pose(rig, "apose")
    if keys is None:
        obj.shape_key_add(name="Basis", from_mix=False)
    key = obj.shape_key_add(name="corr_" + pose, from_mix=False)
    key.data.foreach_set("co", (basis + total).astype(np.float32).ravel())
    key.value = 0.0
    mm = np.linalg.norm(total, axis=1) * 1000
    log("SMOOTH_CORRECTIVE %s %s region=%d moved_max_mm=%.1f" % (obj.name, pose, int(region.sum()), mm.max(initial=0.0)))
    return {"pose": pose, "region_verts": int(region.sum()), "delta_max_mm": float(mm.max(initial=0.0)),
            "delta_p95_mm": float(np.percentile(mm[region], 95)) if region.any() else 0.0}


def knee_flexion(rig, side):
    """Degrees the knee is bent past rest: angle between the posed UpLeg and Leg bones minus the rest angle."""
    up, low = rig.pose.bones[side + "UpLeg"], rig.pose.bones[side + "Leg"]
    rest = (up.bone.tail_local - up.bone.head_local).angle(low.bone.tail_local - low.bone.head_local)
    return math.degrees((up.tail - up.head).angle(low.tail - low.head) - rest)


def knee_weight(flexion, lo=30.0, hi=110.0):
    """A10 wave 6 driver curve: linear from 0 at 30 deg knee flexion to 1 at 110 deg, clamped."""
    return min(1.0, max(0.0, (flexion - lo) / (hi - lo)))


def region_clearance(co, knees, forwards, base, back, front, radius=0.12):
    """A10 wave 7 per-vertex clearance: `back` behind the nearest knee, `front` in front of it, `base` past radius."""
    out, best = np.full(len(co), float(base)), np.full(len(co), np.inf)
    for knee, fwd in zip(knees, forwards):
        d = np.linalg.norm(co - knee, axis=1)
        reach = np.clip(1.0 - d / radius, 0.0, 1.0)
        lean = np.clip((co - knee) @ fwd / 0.04, -1.0, 1.0)  # full front/back share 4 cm off the knee's side plane
        value = base + reach * np.where(lean < 0, -lean * (back - base), lean * (front - base))
        near = d < best
        out[near], best[near] = value[near], d[near]
    return out


def knee_region_clearance(obj, rig, base, back, front):
    """region_clearance on obj's rest vertices, knees and horizontal foot-to-toe forward from rig's rest bones."""
    bones, mw = rig.data.bones, rig.matrix_world
    co = np.array([tuple(obj.matrix_world @ v.co) for v in obj.data.vertices])
    knees, forwards = [], []
    for side in ("Left", "Right"):
        knees.append(np.array(mw @ bones[side + "Leg"].head_local))
        fwd = np.array(mw.to_3x3() @ (bones[side + "ToeBase"].head_local - bones[side + "Foot"].head_local))
        fwd[2] = 0.0
        forwards.append(fwd / np.linalg.norm(fwd))
    return region_clearance(co, knees, forwards, base, back, front)


def arm_abduction(rig, side):
    """Degrees between the posed upper arm and straight down: about 45 in the A-pose, 150 in arms_up."""
    pb = rig.pose.bones[side + "Arm"]
    d = (rig.matrix_world.to_3x3() @ (pb.tail - pb.head)).normalized()
    return math.degrees(math.acos(max(-1.0, min(1.0, -d.z))))


def cuff_weight(abduction, lo=45.0, hi=150.0):
    """A10 wave 8 driver: linear from 0 at 45 deg shoulder abduction to 1 at 150 deg, clamped."""
    return min(1.0, max(0.0, (abduction - lo) / (hi - lo)))


def cuff_rings(faces, loop, rings):
    """{vertex: ring} for a boundary loop (ring 0) and `rings` edge rings inward."""
    nbr = {}
    for f in faces:
        for a, b in zip(f, f[1:] + f[:1]):
            nbr.setdefault(a, set()).add(b)
            nbr.setdefault(b, set()).add(a)
    ring, front = {v: 0 for v in loop}, list(loop)
    for r in range(1, rings + 1):
        front = {n for v in front for n in nbr[v] if n not in ring}
        ring.update((n, r) for n in front)
    return ring


def cuff_pull(rest, posed, rest_axis, posed_axis, falloff):
    """Posed-space pushes taking each point back to its rest distance from the arm axis; pulls only, never pushes out."""
    def radial(points, head, direction):
        v = points - head
        return v - np.outer(v @ direction, direction)
    r_rest = np.linalg.norm(radial(rest, *rest_axis), axis=1)
    rad = radial(posed, *posed_axis)
    r_pose = np.maximum(np.linalg.norm(rad, axis=1), 1e-9)
    excess = np.maximum(r_pose - r_rest, 0.0) * falloff
    return -rad / r_pose[:, None] * excess[:, None]


def surface_pull(tree, points, clearance, falloff):
    """Posed-space pushes taking points farther than `clearance` from the body to `clearance` off its nearest surface."""
    from mathutils import Vector
    out = np.zeros_like(points)
    for i, (point, share) in enumerate(zip(points, falloff)):
        loc, normal, _index, dist = tree.find_nearest(Vector(point))
        if loc is not None and dist > clearance:
            out[i] = (np.array(loc) + np.array(normal) * clearance - point) * share
    return out


def build_cuff_hug(obj, rig, pose, set_pose, rings=3, max_push=0.04, log=print, body=None, body_tree=None,
                   clearance=0.0) -> dict:
    """A10 wave 8: corr_cuffhug_L/R pull the two sleeve cuffs (the boundary loops with the smallest and largest x)
    and `rings` rings inward back to their rest distance from the upper-arm bone in <pose>, so the raised-arm cuff rim
    stops standing up beside the arm; with clearance > 0 they pull to that distance off the posed body instead.
    drive_correctives weights each key by that arm's abduction (cuff_weight)."""
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    from source_fair import boundary_loops
    keys = obj.data.shape_keys
    points = keys.reference_key.data if keys else obj.data.vertices
    basis = np.array([point.co for point in points], dtype=float).reshape(-1, 3)
    faces = [tuple(p.vertices) for p in obj.data.polygons]
    rest = basis @ np.array(obj.matrix_world)[:3, :3].T + np.array(obj.matrix_world)[:3, 3]
    loops = sorted(boundary_loops(faces), key=lambda l: rest[list(l)].mean(0)[0])

    def axis(head, tail):
        head, tail = np.array(head), np.array(tail)
        return head, (tail - head) / np.linalg.norm(tail - head)
    mw = rig.matrix_world
    rest_axes = {s: axis(mw @ rig.data.bones[s + "Arm"].head_local, mw @ rig.data.bones[s + "Arm"].tail_local)
                 for s in ("Left", "Right")}
    active = [k for k in (keys.key_blocks if keys else []) if k.name == "corr_" + pose]
    for k in active:
        k.value = 1.0  # build on top of the smoothing corrective when the row has one
    try:
        set_pose(rig, pose)
        matrices, posed = _skin_matrices(obj, basis), fit._posed_coords(obj)
        tree = body_tree(body) if clearance > 0 else None
        pushes = {}
        for loop in (loops[0], loops[-1]):
            center = rest[list(loop)].mean(0)
            side = min(rest_axes, key=lambda s: np.linalg.norm(center - rest_axes[s][0]))
            pb = rig.pose.bones[side + "Arm"]
            ring = cuff_rings(faces, list(loop), rings)
            idx = np.array(sorted(ring))
            falloff = 1.0 - np.array([ring[i] for i in idx]) / (rings + 1)
            push = np.zeros_like(posed)
            push[idx] = (surface_pull(tree, posed[idx], clearance, falloff) if tree is not None else
                         cuff_pull(rest[idx], posed[idx], rest_axes[side], axis(mw @ pb.head, mw @ pb.tail), falloff))
            pushes[side] = (push, len(idx))
        out = {}
        for side, (push, count) in pushes.items():
            total = fit._clamp(fit._rest_pushes(matrices, push), max_push)
            mm = np.linalg.norm(total, axis=1) * 1000
            out[side[0]] = {"verts": count, "moved": int(np.count_nonzero(mm > 0.1)),
                            "delta_max_mm": round(float(mm.max(initial=0.0)), 1)}
            pushes[side] = total
    finally:
        for k in active:
            k.value = 0.0
        set_pose(rig, "apose")
    if obj.data.shape_keys is None:
        obj.shape_key_add(name="Basis", from_mix=False)
    for side, total in pushes.items():
        key = obj.shape_key_add(name="corr_cuffhug_" + side[0], from_mix=False)
        key.data.foreach_set("co", (basis + total).astype(np.float32).ravel())
        key.value = 0.0
    log("CUFF_HUG %s %s rings=%d %s" % (obj.name, pose, rings, out))
    return out


def side_region(points, rig, side, radius, lateral=0.02):
    """A12: falloff (1 out to radius/2, 0 at `radius`) over the torso side panel below `side` Arm head; rest world."""
    mw = rig.matrix_world
    head = np.array(mw @ rig.data.bones[side + "Arm"].head_local)
    other = ("Right" if side == "Left" else "Left") + "Arm"
    # x relative to the shoulders' midline: Hips_Female sits ~1.78 m off the origin in x
    mid = 0.5 * (head[0] + np.array(mw @ rig.data.bones[other].head_local)[0]) if other in rig.data.bones else 0.0
    x, hx = points[:, 0] - mid, head[0] - mid
    d = np.linalg.norm(points - head, axis=1)
    # `lateral`: how far outboard of the arm head the panel may sit (the singlet's rest armhole flare is ~5 cm out)
    inside = (np.sign(x) == np.sign(hx)) & (points[:, 2] < head[2]) & (np.abs(x) < np.abs(hx) + lateral)
    # full weight over the near half: the fin verts sit ~13 cm from the arm head (a12c3 FIN diag)
    return np.where(inside, np.clip(2.0 * (1.0 - d / radius), 0.0, 1.0), 0.0)


def build_side_hug(obj, rig, pose, set_pose, radius=0.15, max_push=0.04, log=print, lateral=0.02) -> dict:
    """A12: corr_sidehug_L/R take the singlet side panel back to its rest world position in <pose> (the torso
    does not move when the arm rises, the arm-weighted side seam does), faded out over `radius` from the
    armpit. drive_correctives weights each key by that arm's abduction (cuff_weight), like the cuff hug."""
    keys = obj.data.shape_keys
    points = keys.reference_key.data if keys else obj.data.vertices
    basis = np.array([point.co for point in points], dtype=float).reshape(-1, 3)
    rest = basis @ np.array(obj.matrix_world)[:3, :3].T + np.array(obj.matrix_world)[:3, 3]
    active = [k for k in (keys.key_blocks if keys else []) if k.name == "corr_" + pose]
    for k in active:
        k.value = 1.0
    try:
        set_pose(rig, pose)
        matrices, posed = _skin_matrices(obj, basis), fit._posed_coords(obj)
        pushes = {s: (rest - posed) * side_region(rest, rig, s, radius, lateral)[:, None] for s in ("Left", "Right")}
        log_fin(rest, posed, rig, radius, lateral, log)
        totals = {s: fit._clamp(fit._rest_pushes(matrices, push), max_push) for s, push in pushes.items()}
    finally:
        for k in active:
            k.value = 0.0
        set_pose(rig, "apose")
    if obj.data.shape_keys is None:
        obj.shape_key_add(name="Basis", from_mix=False)
    out = {}
    for side, total in totals.items():
        key = obj.shape_key_add(name="corr_sidehug_" + side[0], from_mix=False)
        key.data.foreach_set("co", (basis + total).astype(np.float32).ravel())
        key.value = 0.0
        mm = np.linalg.norm(total, axis=1) * 1000
        out[side[0]] = {"verts": int(np.count_nonzero(mm > 0.1)), "delta_max_mm": round(float(mm.max(initial=0.0)), 1)}
    log("SIDE_HUG %s %s radius=%.2f %s" % (obj.name, pose, radius, out))
    return out


def log_fin(rest, posed, rig, radius, lateral, log):
    """A12 diag: where the Left-side verts that rise 5 cm in <pose> sat at rest (dz, outboard dx vs the arm head, weight)."""
    mw = rig.matrix_world
    head, other = (np.array(mw @ rig.data.bones[b].head_local) for b in ("LeftArm", "RightArm"))
    mid = 0.5 * (head[0] + other[0])
    fin = (np.sign(posed[:, 0] - mid) == np.sign(head[0] - mid)) & (posed[:, 2] > rest[:, 2] + 0.05)
    if not fin.any():
        return log("FIN none")
    dz, dx = rest[fin, 2] - head[2], np.abs(rest[fin, 0] - mid) - np.abs(head[0] - mid)
    w = side_region(rest[fin], rig, "Left", radius, lateral)
    pct = lambda a: "/".join("%.0f" % (q * 1000) for q in np.percentile(a, (5, 50, 95)))
    log("FIN verts=%d rest_dz_mm=%s rest_dx_mm=%s region_w=%s" % (fin.sum(), pct(dz), pct(dx), "/".join(
        "%.2f" % q for q in np.percentile(w, (5, 50, 95)))))


def side_flare(obj, rig, body_tree, radius, clearance, lateral=0.02, log=print) -> dict:
    """A12: pull the rest side panel (side_region) that flares off the ribs back to `clearance` off the body,
    on the base mesh before weighting, so the arms-up hold has no flap to keep."""
    from mathutils import Vector
    mw = np.array(obj.matrix_world)
    co = np.array([tuple(v.co) for v in obj.data.vertices])
    rest = co @ mw[:3, :3].T + mw[:3, 3]
    share = sum(side_region(rest, rig, s, radius, lateral) for s in ("Left", "Right"))
    push = surface_pull(body_tree, rest, clearance, share) @ np.linalg.inv(mw[:3, :3]).T
    for v, d in zip(obj.data.vertices, push):
        v.co = v.co + Vector(d)
    mm = np.linalg.norm(push, axis=1) * 1000
    out = {"verts": int(np.count_nonzero(mm > 0.1)), "delta_max_mm": round(float(mm.max(initial=0.0)), 1)}
    log("SIDE_FLARE %s radius=%.2f clearance=%.3f %s" % (obj.name, radius, clearance, out))
    return out


def split_knee(obj, name="corr_squat", prefix="corr_knee_"):
    """Split the symmetric squat corrective into corr_knee_L / corr_knee_R by each vertex's Left*/Right* skin share."""
    keys = obj.data.shape_keys
    whole = keys.key_blocks[name]
    count = len(obj.data.vertices)
    basis, posed = np.empty(count * 3), np.empty(count * 3)
    keys.reference_key.data.foreach_get("co", basis)
    whole.data.foreach_get("co", posed)
    basis, delta = basis.reshape(-1, 3), (posed - basis).reshape(-1, 3)
    names = [g.name for g in obj.vertex_groups]
    left = np.full(count, 0.5)
    for v in obj.data.vertices:
        lw = sum(g.weight for g in v.groups if names[g.group].startswith("Left"))
        rw = sum(g.weight for g in v.groups if names[g.group].startswith("Right"))
        if lw + rw > 0:
            left[v.index] = lw / (lw + rw)
    moved = np.linalg.norm(delta, axis=1) > 1e-6
    out = {}
    for suffix, share in (("L", left), ("R", 1.0 - left)):
        key = obj.shape_key_add(name=prefix + suffix, from_mix=False)
        key.data.foreach_set("co", (basis + delta * share[:, None]).astype(np.float32).ravel())
        key.value = 0.0
        out["moved_" + suffix] = int((moved & (share > 0.5)).sum())
    obj.shape_key_remove(whole)
    return out


def self_check():
    # Posed +Y is rest +X on the rotated vertex and rest +Y on its identity-skinned neighbour.
    matrices = np.array([[[0, -1, 0], [1, 0, 0], [0, 0, 1]], np.eye(3)])
    pushes = np.array([[0, 0.012, 0], [0, 0, 0]])
    edges = np.array([[0, 1]])
    total = _next_total(np.zeros_like(pushes), pushes, matrices, edges, 1, 0.010)
    np.testing.assert_allclose(total, [[0.008, 0, 0], [0, 0.006, 0]])
    total = _next_total(total, pushes, matrices, edges, 1, 0.010)
    np.testing.assert_allclose(total, [[0.010, 0, 0], [0, 0.010, 0]])
    co = np.array([[0, 0.05, 0.5], [0, -0.05, 0.5], [0, 0, 0.9], [0, 0, 0.5]])
    got = region_clearance(co, [np.array([0, 0, 0.5])], [np.array([0, -1.0, 0])], 0.004, 0.012, 0.002)
    np.testing.assert_allclose(got, [0.004 + (1 - 0.05 / 0.12) * 0.008, 0.004 - (1 - 0.05 / 0.12) * 0.002, 0.004, 0.004])
    assert (knee_weight(0.0), knee_weight(70.0), knee_weight(120.0)) == (0.0, 0.5, 1.0)
    assert (cuff_weight(45.0), cuff_weight(97.5), cuff_weight(160.0)) == (0.0, 0.5, 1.0)
    square = [(0, 1, 2, 3), (4, 5, 1, 0), (5, 6, 2, 1)]
    assert cuff_rings(square, [0, 4], 1) == {0: 0, 4: 0, 1: 1, 3: 1, 5: 1}
    # Arm along +x through the origin: a point 0.08 out in rest that flares to 0.10 is pulled 0.02 back, scaled by falloff.
    arm = (np.zeros(3), np.array([1.0, 0, 0]))
    got = cuff_pull(np.array([[0.1, 0, 0.08], [0.1, 0, 0.08]]), np.array([[0.1, 0, 0.10], [0.1, 0, 0.05]]), arm, arm,
                    np.array([0.5, 1.0]))
    np.testing.assert_allclose(got, [[0, 0, -0.01], [0, 0, 0]], atol=1e-12)
    from mathutils.bvhtree import BVHTree
    floor = BVHTree.FromPolygons([(-1, -1, 0), (1, -1, 0), (1, 1, 0), (-1, 1, 0)], [(0, 1, 2, 3)])
    got = surface_pull(floor, np.array([[0.2, 0, 0.05], [0, 0, 0.005]]), 0.01, np.array([0.5, 1.0]))
    np.testing.assert_allclose(got, [[0, 0, -0.02], [0, 0, 0]], atol=1e-6)
    # Left arm head at x=0.2, z=1.4 (rig shifted 1.78 m in x): the side panel below it fades over 0.1 m; other side, above, outboard get 0.
    from types import SimpleNamespace
    from mathutils import Matrix, Vector
    rig = SimpleNamespace(matrix_world=Matrix.Identity(4), data=SimpleNamespace(
        bones={"LeftArm": SimpleNamespace(head_local=Vector((0.2, 0, 1.4))),
               "RightArm": SimpleNamespace(head_local=Vector((-0.2, 0, 1.4)))}))
    rig.matrix_world = Matrix.Translation((1.78, 0, 0))  # Hips_Female offset
    pts = np.array([[0.15, 0, 1.35], [-0.15, 0, 1.35], [0.15, 0, 1.45], [0.3, 0, 1.35], [0.2, 0, 1.2]]) + [1.78, 0, 0]
    got = side_region(pts, rig, "Left", 0.1)
    np.testing.assert_allclose(got, [2 * (1 - np.hypot(0.05, 0.05) / 0.1), 0, 0, 0, 0], atol=1e-6)  # mathutils is float32
    print("SELF_CHECK ok=True", flush=True)


if __name__ == "__main__" and "--" in sys.argv and "--self-check" in sys.argv[sys.argv.index("--") + 1:]:
    self_check()
