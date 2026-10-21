"""Compare a mesh's UV layout against the texture its material samples.

Diagnoses "will this mesh show its texture correctly?" without baking anything. A decimated mesh keeps the
UV coordinates its dense original was unwrapped with, and those coordinates still index the original
texture correctly - so the fastest correct path is often to sample the source texture directly rather than
bake a new atlas. This reports the UV coverage that decides it, plus the layout's island structure.

Usage:
    blender -b --factory-startup --python scripts/blender/check_uv_vs_texture.py -- ^
        --blend <file.blend> [--object char1] [--res 256]
"""
import argparse
import sys

import bpy


def log(m):
    print("[uv] %s", flush=True)
    print("[uv] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="check_uv_vs_texture")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--res", type=int, default=256)
    return p.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"
                    and len(o.data.uv_layers) > 0), None)
    if obj is None:
        raise SystemExit("no mesh with UVs")

    log("mesh '%s' verts=%d polys=%d uv layers=%s"
        % (obj.name, len(obj.data.vertices), len(obj.data.polygons),
           [l.name for l in obj.data.uv_layers]))

    for mat in obj.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        log("material '%s' texture nodes:" % mat.name)
        for n in mat.node_tree.nodes:
            if n.type != "TEX_IMAGE" or n.image is None:
                continue
            img = n.image
            log("   %-14s <- '%s' %dx%d colorspace=%s packed=%s"
                % (n.label or n.name, img.name, img.size[0], img.size[1],
                   img.colorspace_settings.name, bool(img.packed_file)))

    # UV coverage at a coarse grid: how much of the 0..1 square the islands occupy.
    res = opts.res
    uv = obj.data.uv_layers.active.data
    grid = bytearray(res * res)
    for poly in obj.data.polygons:
        pts = [uv[li].uv for li in poly.loop_indices]
        us = [p[0] for p in pts]
        vs = [p[1] for p in pts]
        x0 = max(0, int(min(us) * res))
        x1 = min(res - 1, int(max(us) * res))
        y0 = max(0, int(min(vs) * res))
        y1 = min(res - 1, int(max(vs) * res))
        for gy in range(y0, y1 + 1):
            for gx in range(x0, x1 + 1):
                grid[gy * res + gx] = 1

    covered = sum(grid)
    # Islands = runs of non-empty cells that touch, counted as a coarse proxy.
    seen = bytearray(res * res)
    islands = 0
    for idx in range(res * res):
        if not grid[idx] or seen[idx]:
            continue
        islands += 1
        stack = [idx]
        while stack:
            i = stack.pop()
            if seen[i]:
                continue
            seen[i] = 1
            y, x = divmod(i, res)
            for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):
                nx, ny = x + dx, y + dy
                if 0 <= nx < res and 0 <= ny < res:
                    j = ny * res + nx
                    if grid[j] and not seen[j]:
                        stack.append(j)

    log("UV coverage: %d/%d cells (%.1f%%)   island clusters=%d"
        % (covered, res * res, 100.0 * covered / (res * res), islands))

    us = [d.uv[0] for d in uv]
    vs = [d.uv[1] for d in uv]
    log("UV range: u[%.3f..%.3f] v[%.3f..%.3f]" % (min(us), max(us), min(vs), max(vs)))
    log("loops=%d  (a dense original had its own layout; these coordinates still index the same texture)")
    log("DONE_UV")


main()
