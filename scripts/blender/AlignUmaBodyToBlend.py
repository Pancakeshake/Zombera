r"""Align UMA's shipped body onto the blend's own body, and report how close the two actually are.

THE QUESTION. The shirt is a good fit for UMA_Human_Male inside Master_with_UMA.blend, and a bad fit for
the body UMA wears in Unity. Before refitting anything, establish whether those two bodies are the same
mesh in a different coordinate frame, or genuinely different surfaces:

  small median nearest-neighbour distance  -> same body, frame problem, fix the transform
  large median nearest-neighbour distance  -> different body, the garment was fitted to a stand-in

The answer decides the fix, so it is worth one measurement rather than an assumption.

HOW. The Unity body arrives as JSON in UMA slot space (metres, no FBX unit/axis pass). Neither side's
orientation is trusted: all 48 signed axis permutations are tried, each translated so the two bounding
boxes share a centre, and the one with the lowest median nearest-neighbour distance wins. If no
permutation gets close, that is itself the answer.

Run:
    blender --background <master.blend> --python scripts\blender\AlignUmaBodyToBlend.py -- \
        --json A:\Zombera\master-shirt-export\uma-body.json
"""

import itertools
import json
import sys

import bpy
from mathutils import Vector, kdtree

BODY_NAME = "UMA_Human_Male"


def log(message):
    print("[align] %s" % message)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    opts = {}
    key = None
    for token in argv:
        if token.startswith("--"):
            key = token[2:]
            opts[key] = True
        elif key:
            opts[key] = token
            key = None
    return opts


def blend_body_points(name):
    """World-space points of the named body, as the modifiers leave it."""
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("missing mesh object '%s' in the blend" % name)
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    matrix = evaluated.matrix_world
    try:
        return [matrix @ vertex.co for vertex in mesh.vertices]
    finally:
        evaluated.to_mesh_clear()


def json_body_points(path):
    with open(path, "r", encoding="utf-8") as handle:
        payload = json.load(handle)
    points = []
    for slot in payload["slots"]:
        log("  %-22s verts=%d" % (slot["name"], len(slot["vertices"])))
        for vertex in slot["vertices"]:
            points.append(Vector(vertex))
    return points


def bounds(points):
    low = Vector((min(p[i] for p in points) for i in range(3)))
    high = Vector((max(p[i] for p in points) for i in range(3)))
    return low, high


def centre_of(points):
    low, high = bounds(points)
    return (low + high) * 0.5


def transform(points, axes, signs, offset):
    out = []
    for point in points:
        out.append(Vector((
            point[axes[0]] * signs[0] + offset[0],
            point[axes[1]] * signs[1] + offset[1],
            point[axes[2]] * signs[2] + offset[2],
        )))
    return out


def build_tree(points):
    tree = kdtree.KDTree(len(points))
    for index, point in enumerate(points):
        tree.insert(point, index)
    tree.balance()
    return tree


def median_distance(points, tree):
    distances = sorted(tree.find(point)[2] for point in points)
    return distances[len(distances) // 2]


def main():
    opts = parse_args()
    path = opts.get("json")
    if not path:
        raise SystemExit("--json is required")

    reference = blend_body_points(BODY_NAME)
    log("blend body '%s' verts=%d bounds=%s .. %s"
        % (BODY_NAME, len(reference), *[tuple(round(v, 3) for v in b) for b in bounds(reference)]))

    source = json_body_points(path)
    log("uma body (unity slot space) verts=%d bounds=%s .. %s"
        % (len(source), *[tuple(round(v, 3) for v in b) for b in bounds(source)]))

    tree = build_tree(reference)
    reference_centre = centre_of(reference)

    results = []
    for axes in itertools.permutations(range(3)):
        for signs in itertools.product((1.0, -1.0), repeat=3):
            rotated = transform(source, axes, signs, Vector((0, 0, 0)))
            offset = reference_centre - centre_of(rotated)
            moved = transform(source, axes, signs, offset)
            results.append((median_distance(moved, tree), axes, signs, offset))

    results.sort(key=lambda entry: entry[0])
    log("best 5 of 48 axis permutations (median nearest-neighbour distance):")
    for distance, axes, signs, offset in results[:5]:
        log("  %.4f m  axes=%s signs=%s offset=(%.3f, %.3f, %.3f)"
            % (distance, axes, signs, offset[0], offset[1], offset[2]))

    best = results[0]
    log("VERDICT median=%.4f m (%s)" % (best[0], "SAME BODY" if best[0] < 0.01 else "DIFFERENT SURFACE"))

    ruler = max(bounds(reference)[1][i] - bounds(reference)[0][i] for i in range(3))
    log("reference largest dimension=%.3f m, so the best median is %.2f%% of it"
        % (ruler, 100.0 * best[0] / ruler))

    # ------------------------------------------------------------------ the decisive measurement
    #
    # The bodies being the same rules out "the garment was fitted to a stand-in". So measure the garment
    # against THIS body, in the blend's own frame. Two outcomes, and they need opposite fixes:
    #
    #   the shirt fits here   -> the garment is fine and the FBX transform into slot space is what moves
    #                            it; fix the export, do not touch the mesh.
    #   the shirt does not    -> the shirt genuinely does not fit the body UMA wears, whatever it looks
    #                            like in Blender, and it has to be refitted.
    #
    # Both top mappings are measured, because a left/right symmetric body scores (1,-1,1) and (-1,-1,1)
    # identically and the tie cannot be broken by the body alone.
    shirt_name = opts.get("shirt")
    if isinstance(shirt_name, str):
        seen = set()
        for distance, axes, signs, offset in results:
            key = (axes, signs[1])
            if key in seen:
                continue
            seen.add(key)
            _measure_shirt(shirt_name, axes, signs, offset, distance)
            if len(seen) == 2:
                break


def _measure_shirt(shirt_name, axes, signs, offset, body_distance):
    """Signed distance from every shirt vertex to the transformed UMA body surface."""
    shirt = bpy.data.objects.get(shirt_name)
    if shirt is None or shirt.type != "MESH":
        log("shirt '%s' not found - skipping" % shirt_name)
        return

    with open(parse_args().get("json"), "r", encoding="utf-8") as handle:
        payload = json.load(handle)

    verts = []
    faces = []
    for slot in payload["slots"]:
        base = len(verts)
        for vertex in slot["vertices"]:
            verts.append(Vector((
                vertex[axes[0]] * signs[0] + offset[0],
                vertex[axes[1]] * signs[1] + offset[1],
                vertex[axes[2]] * signs[2] + offset[2],
            )))
        tris = slot["triangles"]
        for i in range(0, len(tris) - 2, 3):
            faces.append((tris[i] + base, tris[i + 1] + base, tris[i + 2] + base))

    mesh = bpy.data.meshes.new("uma_body_mapped")
    mesh.from_pydata([tuple(v) for v in verts], [], faces)
    mesh.update()
    body_obj = bpy.data.objects.new("uma_body_mapped", mesh)
    bpy.context.collection.objects.link(body_obj)

    try:
        matrix = shirt.matrix_world
        normal_matrix = matrix.to_3x3().inverted().transposed()
        inverse = body_obj.matrix_world.inverted()
        body_normal_matrix = inverse.transposed().to_3x3()

        signed = []
        for vertex in shirt.data.vertices:
            world = matrix @ vertex.co
            ok, location, normal, _index = body_obj.closest_point_on_mesh(inverse @ world)
            if not ok:
                continue
            closest = body_obj.matrix_world @ location
            body_normal = (body_normal_matrix @ normal).normalized()
            signed.append((world - closest).dot(body_normal))

        if not signed:
            log("  no samples")
            return

        signed.sort()
        inside = sum(1 for value in signed if value < 0.0)
        at = lambda p, o=signed: o[max(0, min(len(o) - 1, int(len(o) * p)))]
        log("  SHIRT vs uma body  axes=%s signs=%s  median=%.1f mm  p05=%.1f  p95=%.1f  "
            "min=%.1f  max=%.1f  inside=%.1f%%"
            % (axes, signs, at(0.5) * 1000, at(0.05) * 1000, at(0.95) * 1000,
               signed[0] * 1000, signed[-1] * 1000, 100.0 * inside / len(signed)))
    finally:
        bpy.data.objects.remove(body_obj, do_unlink=True)


main()
