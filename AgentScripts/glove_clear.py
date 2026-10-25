"""Push the glove out wherever the hand pokes through it, then re-export.

    blender -b clothes-fit\\gloves\\perfect-glove-unwrapped.blend --python AgentScripts\\glove_clear.py -- \
        --outdir clothes-fit/gloves/deliver --clearance 0.0045

WHY THIS IS NEEDED AT ALL. The rebuilt glove is a copy of the hand's own faces offset outward, so wherever the
hand is concave - the valleys between fingers - the offset surface folds and its inside edge dips back under the
skin. Measured on the delivered mesh: signed minimum -2.6 mm and 4 vertices more than 2 mm inside, which renders
as thin pink strips of bare hand along the finger gaps. The shell itself is watertight apart from the cuff (20 and
18 boundary edges, all in one plane), so nothing is missing; the geometry simply sits in the wrong place.

WHY IT IS SAFE HERE. Vertices move outward only, the change is a few millimetres, and the UV layer is untouched -
so the paint template, the FBX and the fit measurements all remain valid. Topology is not modified, which is the
point: the alternative (rebuilding the shell with a larger clearance) would need a fresh unwrap and template.
"""

import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import glove_fit_dev  # noqa: E402


def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def body_tree(body):
    matrix = body.matrix_world
    points = [matrix @ v.co for v in body.data.vertices]
    tris = []
    for poly in body.data.polygons:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
    return BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)


def signed_stats(points, tree):
    signed = []
    for point in points:
        hit = tree.find_nearest(point, 0.12)
        if hit[0] is None:
            continue
        signed.append((point - hit[0]).dot(hit[1]))
    signed.sort()
    inside = sum(1 for value in signed if value < 0.0)
    return signed[len(signed) // 2], signed[int(len(signed) * 0.05)], signed[0], inside, len(signed)


def smooth_pushed(points, adjacency, mask, passes, body_tree, clearance):
    """Relax the 1-ring of every moved vertex, then re-push anything that relaxing pulled back inside."""
    current = list(points)
    for _ in range(passes):
        merged = list(current)
        for index, moved in enumerate(mask):
            if not moved or not adjacency.get(index):
                continue
            acc = [current[j] for j in adjacency[index]]
            average = sum(acc, acc[0] * 0.0) / len(acc)
            merged[index] = current[index].lerp(average, 0.5)
        current = merged
        current, _pushed = glove_fit_dev.clear_penetration(current, body_tree, clearance)
    return current


def distance_to_body(tree, point, limit=0.05):
    hit = tree.find_nearest(point, limit)
    if hit[0] is None:
        return limit, None
    return (point - hit[0]).length, hit[0]


def inside_by_parity(tree, point, reach=2.0, max_hits=24):
    """Containment in a CLOSED mesh: one long ray, odd crossing count means inside.

    Needs no normals, which is the point - the signed-distance alternative (`(p - nearest).dot(face_normal)`)
    disagreed with the geometry over the whole glove here because UMA ships custom split normals.
    """
    direction = Vector((0.0, 0.0, 1.0))
    origin = point.copy()
    hits = 0
    for _ in range(max_hits):
        hit = tree.ray_cast(origin, direction, reach)
        if hit[0] is None:
            break
        hits += 1
        origin = hit[0] + direction * 1e-4
    return hits % 2 == 1


def sample_points(corners):
    """Centroid plus the three edge midpoints of a triangle.

    These matter because a hand ridge bulges through the MIDDLE of a coarse face while all three corners still
    sit outside - which is why a per-vertex penetration test reported 6 vertices while the render showed whole
    pale patches of bare hand.
    """
    centre = sum(corners, corners[0] * 0.0) / float(len(corners))
    samples = [centre]
    for index in range(len(corners)):
        samples.append((corners[index] + corners[(index + 1) % len(corners)]) * 0.5)
    return samples


def face_pokes(glove, tree):
    """Face index -> depth of the deepest interior sample, for every face the hand pokes through."""
    matrix = glove.matrix_world
    world = [matrix @ v.co for v in glove.data.vertices]
    pokes = {}
    for poly in glove.data.polygons:
        corners = [world[i] for i in poly.vertices]
        depth = 0.0
        for sample in sample_points(corners):
            if not inside_by_parity(tree, sample):
                continue
            distance, _nearest = distance_to_body(tree, sample)
            depth = max(depth, distance)
        if depth > 0.0:
            pokes[poly.index] = depth
    return pokes, world


def main(argv):
    box = options(argv, {"outdir": "clothes-fit/gloves/deliver", "apply": "0",
                         "margin": "0.0015", "cap": "0.006", "rounds": "3"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    margin = float(box["margin"])
    cap = float(box["cap"])

    for suffix, body_name in (("M", "UMA_Human_Male"), ("F", "UMA_Human_Female")):
        glove = bpy.data.objects.get("Swat Gloves_" + suffix)
        body = bpy.data.objects.get(body_name)
        if glove is None or body is None:
            say("SKIP %s glove=%s body=%s" % (suffix, glove, body))
            continue
        tree = body_tree(body)
        matrix = glove.matrix_world
        points = [matrix @ v.co for v in glove.data.vertices]
        for round_index in range(int(box["rounds"])):
            pokes, world = face_pokes(glove, tree)
            if not pokes:
                say("ROUND %s %d: no face pokes" % (suffix, round_index + 1))
                break
            deepest = max(pokes.values())
            push = {}
            for face_index, depth in pokes.items():
                poly = glove.data.polygons[face_index]
                amount = min(depth + margin, cap)
                corners = [world[i] for i in poly.vertices]
                centre = sum(corners, corners[0] * 0.0) / float(len(corners))
                nearest = tree.find_nearest(centre, 0.2)[0]
                if nearest is None:
                    continue
                direction = (centre - nearest)
                if direction.length < 1e-6:
                    continue
                direction = direction.normalized()
                for index in poly.vertices:
                    push[index] = max(push.get(index, 0.0), amount)
            say("ROUND %s %d: faces=%d deepest=%.4f m vertices=%d max_push=%.4f"
                % (suffix, round_index + 1, len(pokes), deepest, len(push), max(push.values())))
            # the vertex is moved along the body's own outward direction at that face, so a raised face stays
            # parallel to the skin under it instead of ballooning sideways
            for face_index in pokes:
                poly = glove.data.polygons[face_index]
                corners = [world[i] for i in poly.vertices]
                centre = sum(corners, corners[0] * 0.0) / float(len(corners))
                nearest = tree.find_nearest(centre, 0.2)[0]
                if nearest is None:
                    continue
                direction = (centre - nearest)
                if direction.length < 1e-6:
                    continue
                direction.normalize()
                for index in poly.vertices:
                    world[index] = world[index] + direction * min(pokes[face_index] + margin, cap)
            inverse = matrix.inverted()
            for vertex, point in zip(glove.data.vertices, world):
                vertex.co = inverse @ point
            glove.data.update()
            points = [matrix @ v.co for v in glove.data.vertices]
        pokes, world = face_pokes(glove, tree)
        inside = sum(1 for point in points if inside_by_parity(tree, point))
        gaps = sorted(distance_to_body(tree, point)[0] for point in points)
        say("RESULT %s face_pokes=%d vertices_inside=%d of %d gap median=%.4f p05=%.4f min=%.4f max=%.4f"
            % (suffix, len(pokes), inside, len(points), gaps[len(gaps) // 2],
               gaps[int(len(gaps) * 0.05)], gaps[0], gaps[-1]))
        glove["face_pokes"] = len(pokes)
        glove["vertices_inside"] = inside

    if box["apply"] == "1":
        out = os.path.abspath(os.path.join("clothes-fit", "gloves", "perfect-glove-final.blend"))
        bpy.ops.wm.save_as_mainfile(filepath=out)
        say("SAVED %s (%.2f MB)" % (out, os.path.getsize(out) / 1048576.0))
        for suffix in ("M", "F"):
            glove = bpy.data.objects.get("Swat Gloves_" + suffix)
            if glove is None:
                continue
            for other in bpy.data.objects:
                other.select_set(False)
            glove.select_set(True)
            bpy.context.view_layer.objects.active = glove
            fbx = os.path.join(outdir, "Swat Gloves_%s.fbx" % suffix)
            bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"MESH"},
                                     mesh_smooth_type="FACE", use_mesh_modifiers=True)
            say("EXPORTED %s (%.2f MB)" % (fbx, os.path.getsize(fbx) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)


