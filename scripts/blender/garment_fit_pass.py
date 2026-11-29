"""Correct a skinned garment in rest space using contacts measured across poses."""

import numpy as np


_EPS = 0.001
# Match poke() in probe_pose_fit so left_inside uses the probe's depth and reach.
_INSIDE_TOL = 0.002
_INSIDE_REACH = 0.10


def _write_rest(obj, coords):
    obj.data.vertices.foreach_set("co", np.ascontiguousarray(coords, dtype=np.float32).ravel())
    obj.data.update()


def _posed_coords(obj):
    import bpy

    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    world = evaluated.matrix_world
    return np.array([world @ vertex.co for vertex in evaluated.data.vertices], dtype=float).reshape(-1, 3)


def _jacobians(obj, rest, posed):
    matrices = np.empty((len(rest), 3, 3))
    try:
        for axis, offset in enumerate(np.eye(3) * _EPS):
            _write_rest(obj, rest + offset)
            matrices[:, :, axis] = (_posed_coords(obj) - posed) / _EPS
    finally:
        _write_rest(obj, rest)
    return matrices


def _contacts(tree, points, clearance):
    from mathutils import Vector

    pushes = np.zeros_like(points)
    inside = np.zeros(len(points), dtype=bool)
    for i, coords in enumerate(points):
        point = Vector(coords)
        loc, normal, _, distance = tree.find_nearest(point, _INSIDE_REACH)
        if loc is None:
            continue
        signed = (point - loc).dot(normal)
        inside[i] = signed < 0 and distance > _INSIDE_TOL
        if signed < clearance[i]:
            pushes[i] = loc + normal * clearance[i] - point
    return pushes, inside


def _share(delta, weights):
    # Interpolating these three corner displacements reproduces the sample displacement.
    return delta[..., None, :] * (weights / (weights @ weights))[:, None]


def _pose_pushes(tree, coords, triangles, owners, weights, clearance):
    pushes, inside = _contacts(tree, coords, clearance)
    corners = coords[triangles]
    inside_faces = set()
    for bary in weights:
        delta, through = _contacts(tree, bary @ corners, clearance[triangles] @ bary)
        inside_faces.update(owners[through])
        active = np.any(delta, axis=1)
        indices = triangles[active].ravel()
        shared = _share(delta[active], bary).reshape(-1, 3)
        for index, push in zip(indices, shared):
            previous = pushes[index]
            if push @ push > previous @ previous:
                pushes[index] = push
    return pushes, [int(inside.sum()), len(inside_faces)]


def _rest_pushes(matrices, pushes, damping=0.0):
    # Damped least squares: a bent joint's blended skinning matrix is near-singular, and a plain
    # solve amplifies its push 2-4x until the clamp saturates (A10 wave 3: sleeve spike, knee depth).
    result = np.zeros_like(pushes)
    for i in np.flatnonzero(np.any(pushes, axis=1)):
        m = matrices[i]
        try:
            result[i] = np.linalg.solve(m.T @ m + damping * np.eye(3), m.T @ pushes[i])
        except np.linalg.LinAlgError:
            continue
    return result


def _longest(first, second):
    longer = np.sum(second * second, axis=1) > np.sum(first * first, axis=1)
    return np.where(longer[:, None], second, first)


def _spread(pushes, edges, passes, falloff=0.5):
    degree = np.bincount(edges.ravel(), minlength=len(pushes)).clip(min=1)
    a, b = edges.T
    for _ in range(passes):
        sums = np.zeros_like(pushes)
        np.add.at(sums, a, pushes[b])
        np.add.at(sums, b, pushes[a])
        # Falloff stops a full-strength push inflating whole rings (A10 c1 ballooned 1063 verts to the clamp).
        pushes = _longest(pushes, sums / degree[:, None] * falloff)
    return pushes


def _outward(pushes, normals):
    # A rest move along the rest body normal stays outward in every pose; a free solve fought between poses.
    return normals * np.maximum(np.sum(pushes * normals, axis=1), 0.0)[:, None]


def _rest_normals(tree, rest):
    from mathutils import Vector
    normals = np.zeros_like(rest)
    for i, coords in enumerate(rest):
        loc, normal, _, _ = tree.find_nearest(Vector(coords), _INSIDE_REACH)
        if loc is not None:
            normals[i] = normal
    return normals


def joint_weight(dist, radius):
    """Smoothstep falloff: 1 at a joint, 0 at `radius` and beyond."""
    t = np.clip(1.0 - np.asarray(dist, dtype=float) / radius, 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def smooth_weight_matrix(weights, edges, repeat, factor=0.5, limit=4):
    """Laplacian-blend skin weights over mesh edges, keep the `limit` largest per vertex, renormalise."""
    degree = np.bincount(edges.ravel(), minlength=len(weights)).clip(min=1)
    a, b = edges.T
    for _ in range(repeat):
        sums = np.zeros_like(weights)
        np.add.at(sums, a, weights[b])
        np.add.at(sums, b, weights[a])
        weights = (1 - factor) * weights + factor * sums / degree[:, None]
    if weights.shape[1] > limit:
        np.put_along_axis(weights, np.argsort(weights, axis=1)[:, :-limit], 0.0, axis=1)
    weights[weights < 1e-4] = 0.0
    return weights / weights.sum(axis=1, keepdims=True).clip(min=1e-9)


def _clamp(total, limit):
    # `limit` is a scalar or one cap per vertex (A10 wave 4: knees get more room than panels).
    lengths = np.linalg.norm(total, axis=1)
    return total * np.minimum(1.0, np.asarray(limit) / np.maximum(lengths, 1e-12))[:, None]


def _topology(mesh, fan):
    triangles, owners = [], []
    for polygon in mesh.polygons:
        pieces = fan([tuple(polygon.vertices)])
        triangles.extend(pieces)
        owners.extend([polygon.index] * len(pieces))
    edges = np.array([tuple(edge.vertices) for edge in mesh.edges], dtype=int).reshape(-1, 2)
    return np.array(triangles, dtype=int).reshape(-1, 3), np.array(owners, dtype=int), edges


def fit_pass(obj, rig, body, poses, set_pose, body_tree, fan, samples,
             clearance=0.004, iters=4, spread=2, max_push=0.02, max_step=0.008, extra_clearance=0.0, damping=0.0, log=print) -> dict:
    """Edit the candidate mesh and report residual poke-through on its final geometry."""
    poses = tuple(poses)
    origin = np.array([v.co for v in obj.data.vertices], dtype=float).reshape(-1, 3)
    triangles, owners, edges = _topology(obj.data, fan)
    weights = [np.array((u, v, 1 - u - v)) for u, v in samples]

    def scan(rest, correct):
        longest = np.zeros_like(rest)
        counts = {}
        for pose in poses:
            set_pose(rig, pose)
            tree = body_tree(body)
            posed = _posed_coords(obj)
            pushes, counts[pose] = _pose_pushes(tree, posed, triangles, owners, weights, clearance)
            if correct:
                matrices = _jacobians(obj, rest, posed)
                longest = _longest(longest, _rest_pushes(matrices, pushes, damping))
        return longest, counts

    # Per-vertex clearance: joints can ask for more room than the panels (A10 wave 2, tapered by the caller).
    clearance = clearance + np.broadcast_to(np.asarray(extra_clearance, dtype=float), (len(origin),))
    rest = origin
    completed = 0
    set_pose(rig, "apose")
    normals = _rest_normals(body_tree(body), origin)
    try:
        for completed in range(1, iters + 1):
            pushes, counts = scan(rest, True)
            step = _clamp(_spread(_outward(pushes, normals), edges, spread), max_step)
            total =_clamp((rest - origin) + step, max_push)
            # Use the same float32 rest positions that Blender will evaluate next iteration.
            rest = (origin + total).astype(np.float32).astype(float)
            _write_rest(obj, rest)
            log("FIT_PASS %s iteration=%d inside_before=%s" % (obj.name, completed, counts))
            if not any(vertices or faces for vertices, faces in counts.values()):
                break
        _, left_inside = scan(rest, False)
    finally:
        set_pose(rig, "apose")

    mm = np.linalg.norm(rest - origin, axis=1) * 1000
    return {"iters": completed, "moved": int(np.count_nonzero(mm)),
            "push_max_mm": float(mm.max(initial=0)), "push_p95_mm": float(np.percentile(mm, 95)) if mm.size else 0.0,
            "left_inside": left_inside}


def self_check():
    delta = np.array([0.003, -0.004, 0.012])
    for weights in (np.array([0.6, 0.2, 0.2]), np.array([0.5, 0.5, 0.0])):
        shared = _share(delta, weights)
        np.testing.assert_allclose(weights @ shared, delta)
        np.testing.assert_allclose(shared, np.outer(weights, delta) / np.sum(weights ** 2))
    prior = np.array([[0.018, 0, 0], [0, 0, 0], [0, 0, 0.01]])
    step = np.array([[0, 0.024, 0], [0, 0, 0], [0, 0, -0.004]])
    expected = np.array([[0.012, 0.016, 0], [0, 0, 0], [0, 0, 0.006]])
    np.testing.assert_allclose(_clamp(prior + step, 0.02), expected)
    np.testing.assert_allclose(_clamp(prior + step, np.array([0.03, 0.02, 0.02])), prior + step)
    normals = np.array([[0, 0, 1.0], [0, 0, 1.0]])
    pushes = np.array([[0.01, 0, 0.004], [0, 0, -0.003]])
    np.testing.assert_allclose(_outward(pushes, normals), [[0, 0, 0.004], [0, 0, 0]])
    chain = _spread(np.array([[0, 0, 0.008], [0, 0, 0], [0, 0, 0]]), np.array([[0, 1], [1, 2]]), 2)
    np.testing.assert_allclose(chain[:, 2], [0.008, 0.002, 0.001])
    hinge = smooth_weight_matrix(np.array([[1.0, 0], [1.0, 0], [0, 1.0]]), np.array([[0, 1], [1, 2]]), 1)
    np.testing.assert_allclose(hinge.sum(axis=1), 1.0)
    np.testing.assert_allclose(hinge[1], [0.75, 0.25])
    np.testing.assert_allclose(smooth_weight_matrix(np.array([[0.4, 0.3, 0.2, 0.1]]), np.zeros((0, 2), int), 0, limit=2), [[4 / 7, 3 / 7, 0, 0]])
    # A folded joint (singular value 0.3) amplifies a 5 mm push 3.3x undamped; damping 0.1 holds it near 1.5x.
    fold = np.diag([1.0, 1.0, 0.3])
    push = np.array([[0, 0, 0.005]])
    np.testing.assert_allclose(_rest_pushes(fold[None], push)[0], [0, 0, 0.005 / 0.3])
    np.testing.assert_allclose(_rest_pushes(fold[None], push, 0.1)[0], [0, 0, 0.005 * 0.3 / 0.19])
    falloff = joint_weight([0.0, 0.05, 0.1, 0.2], 0.1)
    assert falloff[0] == 1.0 and falloff[2] == 0.0 and falloff[3] == 0.0 and 0 < falloff[1] < 1
    print("SELF_CHECK ok=True", flush=True)


if __name__ == "__main__":
    self_check()
