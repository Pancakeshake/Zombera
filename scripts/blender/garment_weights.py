"""Skin-weight passes for a fitted garment copy (A10): joint smoothing and body-driven weights near joints."""
import collections

import bpy
import numpy as np

import garment_fit_pass

# Knees, hips and shoulder joints: where nearest-poly authored weights fold the cloth in squat / arms up (A10 critic).
JOINT_BONES = ("LeftLeg", "RightLeg", "LeftUpLeg", "RightUpLeg", "LeftArm", "RightArm")


def _read(obj):
    me = obj.data
    weights = np.zeros((len(me.vertices), len(obj.vertex_groups)))
    for v in me.vertices:
        for g in v.groups:
            weights[v.index, g.group] = g.weight
    return weights


def _write(obj, weights):
    everyone = list(range(len(obj.data.vertices)))
    for gi, vg in enumerate(obj.vertex_groups):
        vg.remove(everyone)
        for i in np.flatnonzero(weights[:, gi]):
            vg.add([int(i)], float(weights[i, gi]), "REPLACE")


def smooth_weights(obj, repeat, rig=None, band=0.0):
    # numpy, not vertex_group_smooth: that operator's poll fails under --background.
    edges = np.array([tuple(e.vertices) for e in obj.data.edges], dtype=int).reshape(-1, 2)
    before = _read(obj)
    smoothed = garment_fit_pass.smooth_weight_matrix(before, edges, repeat)
    if band:
        # A10 w5: smooth only the armhole band; panels keep their authored weights.
        t = joint_falloff(obj, rig, band)[:, None]
        smoothed = garment_fit_pass.smooth_weight_matrix(t * smoothed + (1 - t) * before, np.zeros((0, 2), int), 0)
    _write(obj, smoothed)


def densify_near_joints(obj, rig, radius):
    """Split every edge with both ends within `radius` of a JOINT_BONES head, so a bend has rows to fold on."""
    import bmesh
    near = joint_falloff(obj, rig, radius) > 0
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    edges = [e for e in bm.edges if near[e.verts[0].index] and near[e.verts[1].index]]
    # Vertex groups and UVs are interpolated onto the new vertices by bmesh.
    bmesh.ops.subdivide_edges(bm, edges=edges, cuts=1, use_grid_fill=True, quad_corner_type="INNER_VERT")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return len(edges)


def _transferred(obj, body):
    tmp = bpy.data.objects.new(obj.name + "_bodyw", obj.data.copy())
    bpy.context.scene.collection.objects.link(tmp)
    try:
        mod = tmp.modifiers.new("bodyw", "DATA_TRANSFER")
        mod.object = body
        mod.use_vert_data = True
        mod.data_types_verts = {"VGROUP_WEIGHTS"}
        mod.vert_mapping = "POLYINTERP_NEAREST"
        mod.layers_vgroup_select_src = "ALL"
        mod.layers_vgroup_select_dst = "NAME"
        with bpy.context.temp_override(object=tmp, active_object=tmp):
            bpy.ops.object.modifier_apply(modifier=mod.name)
        return _read(tmp)
    finally:
        mesh = tmp.data
        bpy.data.objects.remove(tmp)
        bpy.data.meshes.remove(mesh)


def rigid_openings(obj, rings):
    """One-hot (dominant bone) weights on limb openings and `rings` loops inward, so sleeve/leg cuffs keep their shape."""
    # Blended cuff weights fold a sleeve opening into a spike with arms raised (A10 c7 critic); a rigid hem or
    # waistband on a torso bone pokes into the thighs in squat (A10 c8 sweep), so torso-dominated verts are left alone.
    me = obj.data
    edges = np.array([tuple(e.vertices) for e in me.edges], dtype=int).reshape(-1, 2)
    uses = collections.Counter(k for p in me.polygons for k in p.edge_keys)
    ring = {v for e in me.edges if uses[e.key] == 1 for v in e.vertices}
    for _ in range(rings):
        ring |= {int(b) for a, b in np.vstack([edges, edges[:, ::-1]]) if a in ring}
    weights = _read(obj)
    limb = np.array([_is_limb(vg.name) for vg in obj.vertex_groups], dtype=bool)
    idx = np.array(sorted(ring), dtype=int)
    idx = idx[limb[weights[idx].argmax(axis=1)]] if idx.size else idx
    if idx.size:
        top = weights[idx].argmax(axis=1)
        weights[idx] = 0.0
        weights[idx, top] = 1.0
    _write(obj, weights)
    return len(idx)


def rigid_cuffs(obj, rings):
    """A10 wave 7: one limb bone for a whole opening loop and `rings` loops inward.

    rigid_openings leaves torso-dominated cuff verts alone, so the head-side edge of a short sleeve lags the raised arm
    and stands up as a fin (Codex locate run, a10w7c2). Here every vert of a limb loop takes the loop's summed top limb bone.
    """
    me = obj.data
    edges = np.array([tuple(e.vertices) for e in me.edges], dtype=int).reshape(-1, 2)
    both = np.vstack([edges, edges[:, ::-1]])
    uses = collections.Counter(k for p in me.polygons for k in p.edge_keys)
    links = collections.defaultdict(set)
    for e in me.edges:
        if uses[e.key] == 1:
            links[e.vertices[0]].add(e.vertices[1])
            links[e.vertices[1]].add(e.vertices[0])
    weights = _read(obj)
    limb = np.flatnonzero([_is_limb(vg.name) for vg in obj.vertex_groups])
    seen, moved = set(), 0
    for start in links:
        if start in seen:
            continue
        ring, todo = {start}, [start]
        while todo:
            for w in links[todo.pop()] - ring:
                ring.add(w)
                todo.append(w)
        seen |= ring
        for _ in range(rings):
            ring |= {int(b) for a, b in both if a in ring}
        idx = np.array(sorted(ring))
        total = weights[idx].sum(axis=0)
        if limb.size == 0 or total[limb].sum() <= 0.5 * total.sum():
            continue
        weights[idx] = 0.0
        weights[idx, limb[total[limb].argmax()]] = 1.0
        moved += len(idx)
    _write(obj, weights)
    return moved


def _is_limb(bone):
    return "UpLeg" not in bone and any(part in bone for part in ("Arm", "Leg", "Foot"))


def joint_falloff(obj, rig, radius, bones=None):
    """Per-vertex smoothstep weight (rest pose): 1 at the nearest `bones` (default JOINT_BONES) head, 0 at `radius` m."""
    heads = np.array([tuple(rig.matrix_world @ rig.data.bones[b].head_local) for b in bones or JOINT_BONES])
    coords = np.array([tuple(obj.matrix_world @ v.co) for v in obj.data.vertices])
    dist = np.linalg.norm(coords[:, None, :] - heads[None], axis=2).min(axis=1)
    return garment_fit_pass.joint_weight(dist, radius)


def body_weights(obj, body, rig, radius):
    """Blend body-surface weights in near the joints (smoothstep falloff over `radius` m); authored weights elsewhere."""
    for vg in body.vertex_groups:
        if vg.name not in obj.vertex_groups:
            obj.vertex_groups.new(name=vg.name)
    authored, transferred = _read(obj), _transferred(obj, body)
    t = joint_falloff(obj, rig, radius)[:, None]
    blended = t * transferred + (1 - t) * authored
    _write(obj, garment_fit_pass.smooth_weight_matrix(blended, np.zeros((0, 2), int), 0))
    return {"radius_m": radius, "verts_blended": int(np.count_nonzero(t))}


def side_weights(obj, rig, radius, share=1.0, lateral=0.02):
    """A12: on the singlet side panel (pose_corrective.side_region) hand `share` of the Shoulder/Arm weight to the
    nearer of Spine/Spine1, so raising the arm stops dragging the side seam off the torso."""
    from pose_corrective import side_region
    co = np.array([tuple(obj.matrix_world @ v.co) for v in obj.data.vertices])
    mw = rig.matrix_world
    # UMA garments are weighted to the *Adjust bones (Spine1Adjust, LeftArmAdjust, ...)
    torso = [b for b in ("Spine", "Spine1", "SpineAdjust", "Spine1Adjust") if b in obj.vertex_groups and b in rig.data.bones]
    torso = torso or [b for b in ("Spine", "Spine1") if b in rig.data.bones]
    heads = np.array([tuple(mw @ rig.data.bones[b].head_local) for b in torso])
    for b in torso:
        if b not in obj.vertex_groups:
            obj.vertex_groups.new(name=b)
    weights = _read(obj)
    index = {vg.name: vg.index for vg in obj.vertex_groups}
    nearest = np.linalg.norm(co[:, None, :] - heads[None], axis=2).argmin(axis=1)
    moved = 0
    for side in ("Left", "Right"):
        t = side_region(co, rig, side, radius, lateral) * share
        for b in [n for n in index if n.startswith((side + "Shoulder", side + "Arm"))]:
            take = weights[:, index[b]] * t
            weights[:, index[b]] -= take
            for k, name in enumerate(torso):
                weights[nearest == k, index[name]] += take[nearest == k]
            moved += int(np.count_nonzero(take > 1e-4))
    _write(obj, weights)
    return {"radius_m": radius, "share": share, "verts_moved": moved}

