"""Check the Meshy-textured body now in Master_with_UMA.blend, in isolation.

Two objects of interest share a name-space: `UMA_Human_Male` (the UMA body, UV layer `UVSet0`) and
whatever the Meshy import added (`8K UMA Mesh`, UV layer `UVMap`). They have identical topology, so
their UVs can be compared loop-for-loop - which answers the question that matters: is the 8K texture
bound to UMA's layout, or to a fresh unwrap Meshy made?

Everything else in Master sits at the origin, so the renders isolate the target with hide_render.

Run:
  blender --background "<master>.blend" --python AgentScripts/inspect_8k_body.py -- --a "UMA_Human_Male" --b "8K UMA Mesh" --out <dir>
"""

import argparse
import os
import sys

import bpy
import numpy as np
from mathutils import Vector


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--a", default="UMA_Human_Male")
    parser.add_argument("--b", default="8K UMA Mesh")
    parser.add_argument("--out", required=True)
    parser.add_argument("--res", type=int, default=512)
    return parser.parse_args(args)


def log(message):
    print("[check8k] %s" % message, flush=True)
    sys.stdout.flush()


def uv_array(obj):
    layer = obj.data.uv_layers.active
    return np.array([[d.uv[0], d.uv[1]] for d in layer.data], dtype=np.float64)


def rasterise(obj, res):
    """Owner list per cell, using the same strictly-inside test as the other probes."""
    layer = obj.data.uv_layers.active
    mesh = obj.data
    owners = [[None] * res for _ in range(res)]
    centroids = []
    for poly in mesh.polygons:
        loops = list(poly.loop_indices)
        pts = np.array([layer.data[i].uv[:] for i in loops], dtype=np.float64) * res
        co = [mesh.vertices[mesh.loops[i].vertex_index].co for i in loops]
        centroids.append((sum(c[0] for c in co) / len(co),
                          sum(c[1] for c in co) / len(co),
                          sum(c[2] for c in co) / len(co)))
        xs, ys = pts[:, 0], pts[:, 1]
        x0, x1 = max(int(np.floor(xs.min())), 0), min(int(np.ceil(xs.max())), res - 1)
        y0, y1 = max(int(np.floor(ys.min())), 0), min(int(np.ceil(ys.max())), res - 1)
        if x1 < x0 or y1 < y0:
            continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        ax, ay = pts[0]
        bx, by = pts[1]
        cx, cy = pts[2]
        d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(d) < 1e-12:
            continue
        w0 = ((by - cy) * (gx - cx) + (cx - bx) * (gy - cy)) / d
        w1 = ((cy - ay) * (gx - cx) + (ax - cx) * (gy - cy)) / d
        w2 = 1.0 - w0 - w1
        inside = (w0 > 0.0) & (w1 > 0.0) & (w2 > 0.0)
        index = len(centroids) - 1
        for yy, xx in zip(*np.nonzero(inside)):
            row = owners[y0 + int(yy)]
            cell = row[x0 + int(xx)]
            if cell is None:
                row[x0 + int(xx)] = [index]
            else:
                cell.append(index)
    return owners, centroids


def classify(obj, res, tol=0.012):
    owners, centroids = rasterise(obj, res)
    covered = stacked = unrelated_texels = 0
    for row in owners:
        for cell in row:
            if cell is None:
                continue
            covered += 1
            if len(cell) < 2:
                continue
            stacked += 1
            bad = False
            for i in range(len(cell)):
                for j in range(i + 1, len(cell)):
                    a = centroids[cell[i]]
                    b = centroids[cell[j]]
                    if abs(a[0] + b[0]) < tol and abs(a[1] - b[1]) < tol and abs(a[2] - b[2]) < tol:
                        continue
                    dist = sum((a[k] - b[k]) ** 2 for k in range(3)) ** 0.5
                    if dist >= 0.05:
                        bad = True
                        break
                if bad:
                    break
            if bad:
                unrelated_texels += 1
    total = res * res
    return {
        "coverage_percent": round(100.0 * covered / total, 2),
        "stacked_percent_of_covered": round(100.0 * stacked / max(1, covered), 2),
        "unrelated_percent_of_square": round(100.0 * unrelated_texels / total, 2),
        "unrelated_percent_of_stacked": round(100.0 * unrelated_texels / max(1, stacked), 2),
    }


def material_rows(material):
    rows = []
    if material is None or not material.use_nodes or material.node_tree is None:
        return rows
    tree = material.node_tree
    for node in tree.nodes:
        if node.type != "TEX_IMAGE" or node.image is None:
            continue
        consumers = []
        for link in tree.links:
            # `==`, not `is`: Blender hands back a fresh wrapper per access, so identity fails.
            if link.from_node == node:
                consumers.append("%s.%s" % (link.to_node.type, link.to_socket.name))
        rows.append((node.image.name, tuple(node.image.size),
                     node.image.colorspace_settings.name,
                     node.image.packed_file is not None, consumers))
    return rows


def main():
    opts = parse_opts()
    log("file: %s" % bpy.data.filepath)
    a = bpy.data.objects.get(opts.a)
    b = bpy.data.objects.get(opts.b)
    if a is None or b is None:
        raise SystemExit("need both %r and %r" % (opts.a, opts.b))

    log("A %-22s verts=%d polys=%d uv=%s" % (a.name, len(a.data.vertices), len(a.data.polygons),
                                             [l.name for l in a.data.uv_layers]))
    log("B %-22s verts=%d polys=%d uv=%s" % (b.name, len(b.data.vertices), len(b.data.polygons),
                                             [l.name for l in b.data.uv_layers]))

    same_topology = (len(a.data.vertices) == len(b.data.vertices)
                     and len(a.data.polygons) == len(b.data.polygons)
                     and len(a.data.loops) == len(b.data.loops))
    log("identical topology (verts/polys/loops): %s" % same_topology)

    if same_topology:
        ua, ub = uv_array(a), uv_array(b)
        delta = np.abs(ua - ub)
        moved = (delta.max(axis=1) > 1e-4).sum()
        log("UV comparison, loop for loop:")
        log("   max per-loop delta   %.6f" % float(delta.max()))
        log("   mean per-loop delta  %.6f" % float(delta.mean()))
        log("   loops differing >1e-4: %d of %d (%.2f%%)"
            % (moved, len(ua), 100.0 * moved / len(ua)))
        log("   -> %s" % ("SAME layout as UMA (name differs only)"
                          if moved == 0 else "DIFFERENT layout: Meshy re-unwrapped"))

    for label, obj in (("A " + a.name, a), ("B " + b.name, b)):
        stats = classify(obj, opts.res)
        log("%s UV layout: coverage %.2f%%  stacked %.2f%% of covered  UNRELATED %.2f%% of square (%.2f%% of stacked)"
            % (label, stats["coverage_percent"], stats["stacked_percent_of_covered"],
               stats["unrelated_percent_of_square"], stats["unrelated_percent_of_stacked"]))

    log("material on %r:" % b.name)
    for slot in b.material_slots:
        if slot.material is None:
            continue
        log("   material %r" % slot.material.name)
        for name, size, space, packed, consumers in material_rows(slot.material):
            log("      %-16s %sx%s  %-9s packed=%-5s -> %s"
                % (name[:16], size[0], size[1], space, packed, consumers or "NOT WIRED"))

    os.makedirs(opts.out, exist_ok=True)
    scene = bpy.context.scene
    available = [i.identifier for i in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES"):
        if candidate in available:
            scene.render.engine = candidate
            break
    scene.render.resolution_x = 620
    scene.render.resolution_y = 860

    for obj in bpy.data.objects:
        obj.hide_render = obj != b
    b.hide_render = False

    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.16, 0.18, 1.0)
    scene.world = world
    sun_data = bpy.data.lights.new("sun", type="SUN")
    sun_data.energy = 3.2
    sun = bpy.data.objects.new("sun", sun_data)
    sun.rotation_euler = (0.9, 0.2, 0.7)
    bpy.context.collection.objects.link(sun)
    sun.hide_render = False

    camera_data = bpy.data.cameras.new("cam")
    camera_data.lens = 60
    camera = bpy.data.objects.new("cam", camera_data)
    bpy.context.collection.objects.link(camera)
    scene.camera = camera
    camera.hide_render = False

    points = [b.matrix_world @ Vector(c) for c in b.bound_box]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))
    log("target bounds: x %.2f..%.2f  y %.2f..%.2f  z %.2f..%.2f"
        % (low[0], high[0], low[1], high[1], low[2], high[2]))

    views = {"front": Vector((0.0, -1.0, 0.0)), "back": Vector((0.0, 1.0, 0.0))}
    for name, direction in views.items():
        camera.location = centre + direction.normalized() * reach * 1.9
        camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(opts.out, "8k-body-%s.png" % name)
        bpy.ops.render.render(write_still=True)
        log("rendered %s" % scene.render.filepath)

    head_target = Vector((centre.x, centre.y, high[2] - 0.14))
    camera.location = head_target + Vector((0.30, -1.0, 0.05)).normalized() * reach * 0.5
    camera.rotation_euler = (head_target - camera.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(opts.out, "8k-body-head.png")
    bpy.ops.render.render(write_still=True)
    log("rendered %s" % scene.render.filepath)


main()
