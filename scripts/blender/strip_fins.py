"""Collapse remesh "fin" faces before the bake, so a near-zero-area sliver cannot own baked texels.

MEASURED REASON (2026-10-26 texture round + `artifacts/fins-basecolor/fins-*.json`): chest, knee and
shaft shards are faces whose MIN ALTITUDE (2*area/longest edge) is 0.27-0.99 mm while their good
neighbours' 1st percentile is 1.74-7.25 mm; their aspect (longest/altitude) is 14-181 against a good
99th percentile of 5.9-12.7; and the bake's unwrap gives each of them only 2.1e-7..9.7e-6 UV^2, so a
few texels take a colour from far across the atlas. The joint gate `alt < 1.5 mm AND aspect > 8 AND
UV area < 1e-5` selected exactly the 4/2/2/2 fin faces on Button_Up_Shirt, Denim_Shorts, Gym_Shorts
and Brown_Cowboy_Boots and nothing else on the 11 fitted controls. 1.5 mm is 1.52x above the worst
fin and below every garment's good 1st-percentile altitude.

The shortest edge is COLLAPSED rather than the face deleted: deleting a fin opens a hole, while a
collapse merges its two close ends into the neighbour and leaves the mesh closed. A face touching an
open boundary is SKIPPED, so the openings cannot move. Boundary loop count, per-loop vertex counts
and total rim length are compared before/after and the call refuses if any differ.

CLI (read-only source, writes a new blend):

    blender -b <file.blend> --python strip_fins.py -- --object G --out <out.blend> [--report J]

Pipeline: imported by `qr_bake_textures.py` immediately after `smart_project` and before the bake,
gated by env `QR_STRIP_FINS` (default `on`; `off` disables).
"""
import argparse
import json
import os
import sys

import bmesh
import bpy

ALT_M = 0.0015
ASPECT = 8.0
UV_AREA = 1e-5
MAX_SHARE = 0.03          # never remove more than 3% of faces: a threshold mistake must fail loudly


def _args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Collapse near-zero-altitude remesh fins.")
    parser.add_argument("--object", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--report", default="")
    parser.add_argument("--alt", type=float, default=ALT_M)
    parser.add_argument("--aspect", type=float, default=ASPECT)
    parser.add_argument("--uv-area", type=float, default=UV_AREA)
    return parser.parse_args(argv)


def _uv_area(face, uv_layer):
    total = 0.0
    loops = face.loops
    for i in range(1, len(loops) - 1):
        a, b, c = loops[0][uv_layer].uv, loops[i][uv_layer].uv, loops[i + 1][uv_layer].uv
        total += abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) * 0.5
    return total


def _measure(face, uv_layer):
    area = face.calc_area()
    longest = max((e.calc_length() for e in face.edges), default=0.0)
    alt = 2.0 * area / longest if longest > 0 else 0.0
    aspect = longest / alt if alt > 1e-12 else float("inf")
    uv = _uv_area(face, uv_layer) if uv_layer is not None else None
    return alt, aspect, uv


def _boundary_signature(bm):
    """(loops, per-loop vertex counts, total rim length) - the openings, in one comparable tuple."""
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    seen, loops = set(), []
    adjacent = {}
    for edge in boundary:
        for vert in edge.verts:
            adjacent.setdefault(vert, []).append(edge)
    for edge in boundary:
        if edge in seen:
            continue
        stack, loop_verts, total = [edge], set(), 0.0
        seen.add(edge)
        while stack:
            current = stack.pop()
            total += current.calc_length()
            for vert in current.verts:
                loop_verts.add(vert)
                for nxt in adjacent.get(vert, ()):
                    if nxt not in seen:
                        seen.add(nxt)
                        stack.append(nxt)
        loops.append((len(loop_verts), round(total, 6)))
    loops.sort()
    return {"loops": len(loops), "detail": loops}


def strip_fins(obj, alt_m=ALT_M, aspect=ASPECT, uv_area=UV_AREA, log=print):
    """Collapse every face matching the joint fin gate; return a report dict. Mutates obj.data."""
    mesh = obj.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.active
    before = _boundary_signature(bm)
    faces_before = len(bm.faces)
    candidates, blocked = [], []
    for face in bm.faces:
        alt, asp, uv = _measure(face, uv_layer)
        if alt < alt_m and asp > aspect and (uv is None or uv < uv_area):
            if any(len(e.link_faces) == 1 for e in face.edges):
                blocked.append(face.index)
            else:
                candidates.append(face)
    log("FINS object=%r faces=%d candidates=%d boundary_skipped=%d alt<%.4f aspect>%.1f uv<%.2g"
        % (obj.name, faces_before, len(candidates), len(blocked), alt_m, aspect, uv_area))
    report = {"object": obj.name, "faces_before": faces_before, "candidates": len(candidates),
              "boundary_skipped": len(blocked), "boundary_before": before}
    if not candidates:
        bm.free()
        return report
    if len(candidates) > MAX_SHARE * faces_before:
        bm.free()
        raise RuntimeError("fin gate matched %d of %d faces (> %.0f%%); refusing"
                           % (len(candidates), faces_before, MAX_SHARE * 100.0))
    edges = {min(face.edges, key=lambda e: e.calc_length()) for face in candidates}
    bmesh.ops.collapse(bm, edges=list(edges), uvs=True)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-6, edges=list(bm.edges))
    bm.faces.ensure_lookup_table()
    after = _boundary_signature(bm)
    report.update({"faces_after": len(bm.faces), "boundary_after": after})
    if after != before:
        bm.free()
        raise RuntimeError("fin collapse changed the openings: before=%s after=%s" % (before, after))
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    log("FINS removed=%d faces %d -> %d openings=%d unchanged"
        % (report["candidates"], faces_before, report["faces_after"], after["loops"]))
    return report


def main():
    opts = _args()
    obj = bpy.data.objects.get(opts.object)
    if obj is None or obj.type != "MESH":
        raise SystemExit("object %r is not a mesh" % opts.object)
    report = strip_fins(obj, opts.alt, opts.aspect, opts.uv_area)
    if opts.report:
        with open(opts.report, "w") as handle:
            json.dump(report, handle, indent=1)
    if opts.out:
        os.makedirs(os.path.dirname(os.path.abspath(opts.out)) or ".", exist_ok=True)
        bpy.ops.wm.save_as_mainfile(filepath=opts.out)
        print("FINS_SAVED %s" % opts.out)


if __name__ == "__main__":
    main()
