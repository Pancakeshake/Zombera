"""Cut a garment shell out of a body mesh by proximity to an existing garment.

The body surface under a shirt sits a centimetre or two inside that shirt; every other part
of the body (bare arms, head, legs) is far from it. So "within N of the shirt" selects the
covered region. N is NOT guessed -- `--dry-run` prints the distribution of distances first,
and the gap between the covered cluster and everything else is visible in it.

Three steps turn that patch into a garment rather than a coincident second skin:

  * BOUNDARY RELAXATION. Selecting faces on a quad grid gives a staircase edge, which on a
    collar or cuff reads as damage. Boundary vertices are relaxed toward the midpoint of
    their two boundary neighbours and re-projected onto the body after each pass, so the
    edge becomes a smooth curve that still lies on the surface.
  * PUSHED OUT along its normals, so it sits on the body instead of inside it.
  * THICKNESS, grown inward from the pushed-out shell, so hem and cuffs have an edge
    instead of being paper-thin and single-sided.

Usage:
  blender --background <file.blend> --python AgentScripts/cut_shirt_shell.py \
      -- --body UMA_Human_Male --shirt Shirt_Fix [--dry-run] \
      [--threshold 0.02] [--smooth-boundary 20] [--offset 0.005] [--solidify 0.004] \
      [--out other.blend] [--json report.json]
"""

import argparse
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="cut_shirt_shell")
p.add_argument("--body", required=True, help="body mesh to cut from (remeshed)")
p.add_argument("--shirt", default=None,
               help="garment mesh defining the covered region by proximity. Optional: pass "
                    "--region-groups instead when the reference garment is itself deformed.")
p.add_argument("--region-groups", default="",
               help="comma-separated vertex-group names; a face belongs to the shell when its "
                    "dominant group is one of these. Uses the rig's own semantics, so it does "
                    "not care how well any existing garment happens to fit. Needed for the camo "
                    "pants: Camo_pants_Retopo is twisted, the body's right leg passes through "
                    "it, and its distance histogram has no bimodal gap to threshold.")
p.add_argument("--region-path", default="",
               help="polylines in WORLD metres; separate points with ';', coordinates with ',', "
                    "and separate multiple paths with '|'. A face joins the shell when it lies "
                    "within --region-radius of any path. Use this for shapes that are BANDS "
                    "rather than regions -- backpack straps: the shoulder vertex groups cover "
                    "only 190 verts because shoulder verts are mostly weighted to the spine, so "
                    "group selection gives shoulder pads instead of straps.")
p.add_argument("--region-radius", type=float, default=0.035,
               help="band half-width in metres for --region-path")
p.add_argument("--dry-run", action="store_true", help="report the distance histogram only")
p.add_argument("--threshold", type=float, default=None,
               help="metres; vertices within this of the shirt are 'covered'")
p.add_argument("--smooth-boundary", type=int, default=20,
               help="boundary relaxation passes; 0 leaves the raw staircase edge")
p.add_argument("--offset", type=float, default=0.005,
               help="push the shell this far out along its normals")
p.add_argument("--solidify", type=float, default=0.004,
               help="shell thickness, grown inward; 0 disables")
p.add_argument("--out", default=None)
p.add_argument("--json", default=None)
p.add_argument("--name", default="Shirt_Shell")
opts = p.parse_args(raw)

body = bpy.data.objects.get(opts.body)
if body is None or body.type != "MESH":
    raise SystemExit("no mesh %r" % opts.body)

GROUP_MODE = bool(opts.region_groups.strip())
PATH_MODE = bool(opts.region_path.strip())
shirt = None
if not GROUP_MODE and not PATH_MODE:
    if not opts.shirt:
        raise SystemExit("pass --shirt, --region-groups or --region-path")
    shirt = bpy.data.objects.get(opts.shirt)
    if shirt is None or shirt.type != "MESH":
        raise SystemExit("no mesh %r" % opts.shirt)

mw_b = body.matrix_world
mwi_b = mw_b.inverted()
unit = mw_b.to_scale().x  # local units per metre for this object

shirt_pts = []
shirt_tris = []
shirt_tree = None
if not GROUP_MODE and not PATH_MODE:
    shirt_pts = [shirt.matrix_world @ v.co for v in shirt.data.vertices]
    shirt_tris = [tuple(poly.vertices) for poly in shirt.data.polygons]
    shirt_tree = BVHTree.FromPolygons(shirt_pts, shirt_tris, all_triangles=False)

body_pts = [mw_b @ v.co for v in body.data.vertices]
body_tree = BVHTree.FromPolygons(body_pts, [tuple(q.vertices) for q in body.data.polygons],
                                 all_triangles=False)

distances = []
for pt in body_pts:
    if GROUP_MODE or PATH_MODE:
        distances.append(0.0)
        continue
    hit = shirt_tree.find_nearest(pt)
    distances.append(hit[3] if hit and hit[3] is not None else float("inf"))

finite = sorted(d for d in distances if math.isfinite(d))
report = {
    "body": opts.body, "shirt": opts.shirt,
    "region_groups": opts.region_groups if GROUP_MODE else None,
    "body_verts": len(body_pts), "body_polys": len(body.data.polygons),
    "shirt_verts": len(shirt_pts), "shirt_polys": len(shirt.data.polygons) if shirt else 0,
}

# Region by vertex group: each vertex joins the shell region when its heaviest influence is
# one of the named groups. That is the rig's own opinion of which body part it is.
dominant_group = [None] * len(body_pts)
if GROUP_MODE:
    wanted = {n.strip() for n in opts.region_groups.split(",") if n.strip()}
    known = {g.name for g in body.vertex_groups}
    report["region_groups_missing"] = sorted(wanted - known)
    index_to_name = {g.index: g.name for g in body.vertex_groups}
    for v in body.data.vertices:
        best, best_w = None, -1.0
        for g in v.groups:
            if g.weight > best_w:
                best, best_w = g.group, g.weight
        dominant_group[v.index] = index_to_name.get(best) if best is not None else None
    in_region = [1 if g in wanted else 0 for g in dominant_group]
    report["verts_in_region"] = sum(in_region)
    report["region_mix"] = {}
    for name in sorted(wanted):
        n = sum(1 for g in dominant_group if g == name)
        if n:
            report["region_mix"][name] = n

# Region by path: a band of the given half-width around one or more polylines, in world metres.
if PATH_MODE:
    paths = []
    for raw_path in opts.region_path.split("|"):
        pts = []
        for chunk in raw_path.split(";"):
            chunk = chunk.strip()
            if not chunk:
                continue
            parts = [float(x) for x in chunk.split(",")]
            if len(parts) != 3:
                raise SystemExit("path point %r is not x,y,z" % chunk)
            pts.append(Vector(parts))
        if len(pts) >= 2:
            paths.append(pts)
    if not paths:
        raise SystemExit("--region-path parsed to no usable path (need >=2 points each)")

    # Snap each point onto the body surface. A hand-written path is given in world metres from
    # landmarks and will run inside or outside the skin by several centimetres; measured, an
    # unsnapped strap path selected only 28 vertices because most of it floated off the body.
    # Snapping makes the band follow the surface regardless of how the path was eyeballed.
    snapped = []
    snap_moves = []
    for path in paths:
        out_path = []
        for pt in path:
            hit = body_tree.find_nearest(pt)
            if hit and hit[0] is not None:
                snap_moves.append((hit[0] - pt).length)
                out_path.append(hit[0].copy())
            else:
                out_path.append(pt.copy())
        snapped.append(out_path)
    paths = snapped

    def point_segment_distance(p, a, b):
        ab = b - a
        if ab.length_squared < 1e-12:
            return (p - a).length
        t = max(0.0, min(1.0, (p - a).dot(ab) / ab.length_squared))
        return (p - (a + ab * t)).length

    in_region = []
    for pt in body_pts:
        best = min(min(point_segment_distance(pt, a, b)
                       for a, b in zip(path, path[1:])) for path in paths)
        in_region.append(1 if best <= opts.region_radius else 0)
    report["region_path_mode"] = {
        "paths": len(paths),
        "radius_m": opts.region_radius,
        "points_per_path": [len(p) for p in paths],
        "verts_in_region": sum(in_region),
        "snap_distance_max_m": round(max(snap_moves), 4) if snap_moves else 0.0,
        "snap_distance_mean_m": round(sum(snap_moves) / len(snap_moves), 4) if snap_moves else 0.0,
    }
    report["verts_in_region"] = sum(in_region)

buckets = {}
for d in finite:
    b = min(int(d * 1000 // 5), 30)
    buckets[b] = buckets.get(b, 0) + 1
report["histogram_5mm"] = [
    {"from_mm": b * 5, "to_mm": b * 5 + 5, "verts": buckets.get(b, 0)}
    for b in range(31)]
report["histogram_5mm"].append({"from_mm": 155, "to_mm": None,
                                "verts": sum(1 for d in finite if d > 0.155)})

print("CUT_JSON_BEGIN")
if PATH_MODE:
    info = report["region_path_mode"]
    print("region by path: %d path(s), radius %.3f m" % (info["paths"], info["radius_m"]))
    print("  %-24s %6d verts in region" % ("TOTAL", info["verts_in_region"]))
elif GROUP_MODE:
    print("region by vertex group: %s" % opts.region_groups)
    for name, n in sorted(report.get("region_mix", {}).items(), key=lambda kv: -kv[1]):
        print("  %-24s %6d verts" % (name, n))
    print("  %-24s %6d verts in region" % ("TOTAL", report.get("verts_in_region", 0)))
else:
    print("distance from each body vertex to the %s surface:" % opts.shirt)
    for row in report["histogram_5mm"]:
        if row["verts"]:
            bar = "#" * min(60, int(row["verts"] / max(1, len(finite)) * 200))
            print("  %4s-%4s mm  %6d  %s" % (row["from_mm"], row["to_mm"], row["verts"], bar))
print("CUT_JSON_END")

if opts.dry_run:
    report["dry_run"] = True
    print("CUT dry-run: nothing changed")
    if opts.json:
        os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
        with open(opts.json, "w", encoding="utf-8") as fh:
            json.dump(report, fh, indent=2)
    raise SystemExit(0)

if GROUP_MODE or PATH_MODE:
    covered = [bool(x) for x in in_region]
    report["region_mode"] = "vertex_group" if GROUP_MODE else "path"
else:
    if opts.threshold is None:
        raise SystemExit("--threshold is required unless --dry-run or --region-groups")
    covered = [d <= opts.threshold for d in distances]
    report["threshold_m"] = opts.threshold
    report["region_mode"] = "proximity"
report["covered_verts"] = sum(covered)

bm = bmesh.new()
bm.from_mesh(body.data)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()

# A face belongs to the shell when at least half its corners are covered, which puts the
# boundary on the face that straddles the edge rather than sawtoothing around it.
keep = {f for f in bm.faces
        if sum(1 for v in f.verts if covered[v.index]) * 2 >= len(f.verts)}
report["selected_faces"] = len(keep)
if not keep:
    bm.free()
    raise SystemExit("threshold %s selected no faces" % opts.threshold)

bmesh.ops.delete(bm, geom=[f for f in bm.faces if f not in keep], context="FACES")
bm.verts.ensure_lookup_table()
bm.edges.ensure_lookup_table()
bm.faces.ensure_lookup_table()
bm.normal_update()


def boundary_stats(mesh_bm):
    edges = [e for e in mesh_bm.edges if e.is_boundary]
    verts = {v for v in mesh_bm.verts if v.is_boundary}
    length = sum(e.calc_length() for e in edges) * unit
    return {"boundary_edges": len(edges), "boundary_verts": len(verts),
            "perimeter_m": round(length, 4)}


report["before_smoothing"] = boundary_stats(bm)

# Boundary relaxation: pull each boundary vertex toward the midpoint of its two boundary
# neighbours, then put it back on the body surface. Without the re-projection the edge
# shrinks away from the skin; without the relaxation it stays a staircase.
if opts.smooth_boundary > 0:
    for _ in range(opts.smooth_boundary):
        targets = []
        for v in bm.verts:
            if not v.is_boundary:
                continue
            nbrs = [e.other_vert(v) for e in v.link_edges if e.is_boundary]
            if len(nbrs) != 2:
                continue  # corner or junction: leave it where it is
            mid = (nbrs[0].co + nbrs[1].co) * 0.5
            targets.append((v, v.co.lerp(mid, 0.5)))
        for v, co in targets:
            v.co = co
        # Re-project onto the body so the smoothed edge still lies on the skin.
        for v, _ in targets:
            hit = body_tree.find_nearest(mw_b @ v.co)
            if hit and hit[0] is not None:
                v.co = mwi_b @ hit[0]
        bm.normal_update()
    bm.normal_update()

report["after_smoothing"] = boundary_stats(bm)

shell_mesh = bpy.data.meshes.new(opts.name)
bm.to_mesh(shell_mesh)
bm.free()
shell = bpy.data.objects.new(opts.name, shell_mesh)
body.users_collection[0].objects.link(shell)
shell.matrix_world = mw_b.copy()
report["raw_shell"] = {"verts": len(shell_mesh.vertices),
                       "polys": len(shell_mesh.polygons)}

# Offset outward along normals so the garment sits ON the body, not inside it.
if opts.offset:
    normals = [v.normal.copy() for v in shell_mesh.vertices]
    for i, v in enumerate(shell_mesh.vertices):
        v.co += normals[i] * (opts.offset / unit)

# Thickness, grown INWARD from the offset shell, so the inner face clears the body.
if opts.solidify:
    mod = shell.modifiers.new("Solidify", "SOLIDIFY")
    mod.thickness = opts.solidify / unit
    mod.offset = -1.0
    mod.use_even_offset = True
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    baked = bpy.data.meshes.new_from_object(shell.evaluated_get(dg))
    shell.modifiers.clear()
    shell.data = baked

report["shell"] = {"verts": len(shell.data.vertices),
                   "polys": len(shell.data.polygons),
                   "uv_layers": [uv.name for uv in shell.data.uv_layers],
                   "materials": [m.name if m else None for m in shell.data.materials]}

# Confirm the shell really sits outside the body and is not coincident with it.
clearance = []
for v in shell.data.vertices:
    hit = body_tree.find_nearest(shell.matrix_world @ v.co)
    clearance.append(hit[3] if hit and hit[3] is not None else 0.0)
clearance.sort()
report["shell_clearance_from_body_m"] = {
    "min": round(clearance[0], 6),
    "median": round(clearance[len(clearance) // 2], 6),
    "max": round(clearance[-1], 6),
    "coincident_under_0.5mm": sum(1 for d in clearance if d < 0.0005),
}
report["failures"] = []
if report["shell_clearance_from_body_m"]["coincident_under_0.5mm"] > len(clearance) * 0.02:
    report["failures"].append("more than 2% of shell vertices are coincident with the body")

print("CUT_JSON_BEGIN")
print(json.dumps({k: v for k, v in report.items() if k != "histogram_5mm"}, indent=2))
print("CUT_JSON_END")

if opts.out:
    bpy.ops.wm.save_as_mainfile(filepath=opts.out, compress=True)
    print("CUT saved %s" % opts.out)

if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)

if report["failures"]:
    raise SystemExit("CUT FAILED: %s" % "; ".join(report["failures"]))
