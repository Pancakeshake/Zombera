"""Reduce a car's triangle count while keeping its look, in the order that actually preserves it.

THE ORDER IS THE WHOLE POINT, and it is not the obvious one.

    planar dissolve first   merges coplanar regions into large n-gons. A car is mostly flat panels and
                            gently curved skins, so this is where most of the reduction lives, and it is
                            also the ONLY reduction that is free: dissolving a flat region changes the
                            silhouette by nothing at all.
    collapse second         handles what is left - the genuinely curved areas - by moving vertices. This
                            is the step that costs accuracy, so it runs last and only over the remainder.

Doing collapse alone spends its budget evenly, rounding off the crisp panel edges that make a car read as
a car while leaving flat door skins at full density. Doing planar alone barely moves the number on a
smooth body. Together, planar takes the free wins and collapse is left with far less to do.

WHAT `delimit` IS FOR, and why dropping it silently ruins the texture. A dissolve that runs across a UV
seam merges two islands into one face, and the merged face can only carry one set of UVs - so the texture
breaks along that seam. `delimit={'UV'}` forbids dissolving across seams, and NORMAL/MATERIAL/SHARP do the
same for hard edges, material boundaries and marked sharp edges. It costs reduction (cars have many seams)
which is why the default angle is conservative.

COLLAPSE PRESERVES THE UVs, so the asset keeps the texture it already had and needs no re-bake. That is
the standard LOD approach and it is why this stage does not unwrap: re-unwrapping plus re-baking is the
right move when you want one consolidated atlas, and the wrong move when you just want fewer triangles.

Modifiers are applied by evaluating the depsgraph rather than with `bpy.ops.object.modifier_apply`, which
is context-sensitive and unreliable under `--background`.

Usage:
    blender -b --factory-startup --python decimate-car.py -- ^
        --blend <in.blend> --out <out.blend> ^
        [--body-tris 2500] [--wheel-tris 300] [--dissolve-angle 5.0] ^
        [--symmetry auto|none|X|Y|Z] [--weld 0.0] [--report <path.json>]
"""
import argparse
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

STATE = {"report": {}}


def log(m):
    print("[decimate] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="decimate-car")
    p.add_argument("--blend", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--body-tris", dest="body_tris", type=int, default=2500)
    p.add_argument("--wheel-tris", dest="wheel_tris", type=int, default=300)
    p.add_argument("--dissolve-angle", dest="dissolve_angle", type=float, default=5.0,
                   help="planar dissolve angle limit in degrees; 0 skips the pass")
    p.add_argument("--symmetry", default="auto", help="auto, none, X, Y or Z")
    p.add_argument("--weld", type=float, default=0.0, help="merge-by-distance first (0 = off)")
    p.add_argument("--max-parts", dest="max_parts", type=int, default=0,
                   help="keep only the N largest connected components before decimating (0 = keep all). "
                        "This is what makes a low tier possible at all - see the note in drop_small_parts")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def tri_count(mesh):
    return sum(len(p.vertices) - 2 for p in mesh.polygons)


def triangulate_ngons(obj):
    """Split faces of more than four sides into triangles; return how many were split.

    WHY THIS EXISTS ON THE SKIP PATH. `holes_fill` in fill-mesh-holes.py closes a boundary with ONE
    n-gon per loop, and the only thing in this stage that triangulates is the collapse modifier
    (`use_collapse_triangulate`). An object already under budget returns before that modifier, so the
    fill-stage n-gons reached the exporter - which refuses to compute tangent space for a mesh with a
    polygon of more than four vertices, and writes the FBX without tangents for that object. Measured
    on Sedan_LOD0: "Sedan_Body 6569 tris already at or below target 7200 - untouched", then
    "Warning: Mesh 'Sedan_Body' has polygons with more than 4 vertices, cannot compute/export tangent
    space for it"; LOD1/LOD2, where the body was collapsed, carry no warning.

    QUADS ARE LEFT ALONE. Both Blender's tangent computation and Unity's importer handle them, and
    splitting them would change topology that already exports correctly. Only a >4-sided face is the
    defect, so only those are split. The triangle total does not move either way: a face of N sides
    already counts as N-2 triangles, so this only changes how they are stored.
    """
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    ngons = [f for f in bm.faces if len(f.verts) > 4]
    if ngons:
        bmesh.ops.triangulate(bm, faces=ngons)
        bm.to_mesh(obj.data)
        obj.data.update()
    bm.free()
    return len(ngons)


def bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def apply_modifiers(obj):
    """Bake the modifier stack into the mesh via depsgraph evaluation - no operators, no context."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    new_mesh = bpy.data.meshes.new_from_object(ev)
    mats = [m for m in obj.data.materials]
    obj.modifiers.clear()
    old = obj.data
    obj.data = new_mesh
    new_mesh.materials.clear()
    for m in mats:
        new_mesh.materials.append(m)
    if old.users == 0:
        bpy.data.meshes.remove(old)


def drop_small_parts(obj, max_parts):
    """Keep only the N largest connected components, and report what went.

    WHY THE NUMBER OF PARTS IS THE REAL CONSTRAINT, NOT THE TRIANGLE BUDGET.

    Identical rules, opposite outcomes, and this is the measurement that separates them:

        join the parts    the parts become one shell, and the budget is then spent on SHAPE. A vehicle at
                          1,000 triangles is a blurry vehicle.
        keep them apart   each part needs a minimum number of triangles to exist at all, so the budget is
                          spent on PARTS instead. Measured on the Black_Jeep: 349 components, so collapse
                          could not go below 1,355 triangles - and spread over 349 pieces that is ~4
                          triangles each, which does not simplify the roof rack, it deletes it and leaves
                          the wreckage. The rendered LOD2 was a flat sheet with the rack floating detached.

    Dropping the small parts first is what converts the second case into the first. The parts removed here -
    badges, mirror stalks, jerry-can handles, bolt heads - are ones nobody can resolve at the distance a far
    LOD is used from, and they were not merely costing triangles, they were consuming the budget that the
    silhouette needed.

    Selection is by SURFACE AREA, keeping the largest, and that is not a detail.
    ---------------------------------------------------------------------------------------------
    The first version ranked parts by FACE COUNT. Face count is a bad proxy for how much a part matters,
    and it fails in exactly the direction that hurts: a large flat panel - a ute's tray floor, a door skin,
    a bonnet - is a handful of big quads, while a bolt bracket or a badge can be hundreds of tiny ones.
    Ranking by face count therefore DELETES the tray floor to keep the bolts.

    Measured on the White_Ute: LOD1 came back as a bare tray frame with the drop-sides intact and the floor
    gone, and LOD2 as a shell with debris. Nothing in the numbers said so - the tier hit its triangle
    budget, the drift was under 5%, and the part count was inside its cap.

    Area is the quantity that actually corresponds to "how much of the silhouette is this", and it is what
    the eye is judging. Ties break on face count, then on the lowest face index, so a re-run is stable.
    """
    if max_parts <= 0:
        return 0, 0, 0

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()

    parent = list(range(len(bm.verts)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for e in bm.edges:
        a, b = find(e.verts[0].index), find(e.verts[1].index)
        if a != b:
            parent[b] = a

    comps = {}
    for f in bm.faces:
        comps.setdefault(find(f.verts[0].index), []).append(f)

    found = len(comps)
    if found <= max_parts:
        bm.free()
        return found, 0, 0

    def rank(g):
        # Local area. These assets carry identity object matrices (the split and scale stages keep them so),
        # so local and world area agree; the note is here in case that ever stops being true.
        area = sum(f.calc_area() for f in g)
        return (-area, -len(g), min(f.index for f in g))

    ordered = sorted(comps.values(), key=rank)
    doomed = [f for g in ordered[max_parts:] for f in g]
    dropped_area = sum(f.calc_area() for f in doomed)
    total_area = sum(f.calc_area() for f in bm.faces)
    bmesh.ops.delete(bm, geom=doomed, context="FACES")
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(obj.data)
    obj.data.update()
    bm.free()
    if total_area > 0:
        log("  %-22s kept the %d largest parts by AREA; dropped %.1f%% of the surface"
            % (obj.name, max_parts, 100.0 * dropped_area / total_area))
    return found, len(doomed), max_parts


def decimate(obj, target_tris, dissolve_angle, delimit, symmetry_axis, weld, max_parts):
    before = tri_count(obj.data)
    lo0, hi0 = bounds(obj)
    size0 = hi0 - lo0

    if max_parts > 0:
        found, dropped, kept = drop_small_parts(obj, max_parts)
        if dropped:
            log("  %-22s parts %d -> %d, dropped %d face(s) of small detail before decimating"
                % (obj.name, found, kept, dropped))
        else:
            log("  %-22s %d parts, within the %d cap - nothing dropped" % (obj.name, found, max_parts))

    if before <= target_tris:
        ngons = triangulate_ngons(obj)
        log("  %-22s %d tris already at or below target %d - untouched%s"
            % (obj.name, before, target_tris,
               "" if not ngons else "; split %d n-gon(s) into triangles so the FBX can carry tangents"
               % ngons))
        return {"name": obj.name, "before": before, "after": before, "skipped": True,
                "ngons_triangulated": ngons}

    if weld > 0:
        m = obj.modifiers.new("Weld", "WELD")
        m.merge_threshold = weld
        apply_modifiers(obj)

    if dissolve_angle > 0:
        m = obj.modifiers.new("Dissolve", "DECIMATE")
        m.decimate_type = "DISSOLVE"
        m.angle_limit = math.radians(dissolve_angle)
        m.delimit = delimit
        m.use_dissolve_boundaries = False
        apply_modifiers(obj)
    after_dissolve = tri_count(obj.data)

    current = after_dissolve
    ratio = min(1.0, float(target_tris) / float(current)) if current else 1.0
    m = obj.modifiers.new("Collapse", "DECIMATE")
    m.decimate_type = "COLLAPSE"
    m.ratio = ratio
    m.use_collapse_triangulate = True
    if symmetry_axis:
        m.use_symmetry = True
        m.symmetry_axis = symmetry_axis
    apply_modifiers(obj)

    after = tri_count(obj.data)
    lo1, hi1 = bounds(obj)
    size1 = hi1 - lo1
    # A decimation that changes the bounding box a lot has eaten the silhouette, which is the one thing
    # that must survive. Reported per axis so a collapse that only flattened the roof is visible.
    drift = [abs(size1[i] - size0[i]) / max(size0[i], 1e-9) * 100.0 for i in range(3)]
    worst = max(drift)
    log("  %-22s %5d -> dissolve %5d -> collapse %5d tris  (target %d, ratio %.3f)  "
        "bbox drift (%.2f%%, %.2f%%, %.2f%%)"
        % (obj.name, before, after_dissolve, after, target_tris, ratio, drift[0], drift[1], drift[2]))
    # A LOUD WARNING, because this number was already being printed and was already being ignored.
    # Measured at a 1000-tri LOD2 budget: the wheels were driven to an 80-tri target and came back with
    # 19%, 25%, 29% and 37% drift on their X axis - they were not simplified wheels any more, they were
    # debris - while every line of the log still said "collapse ... tris". A wheel is a circle, so it is
    # the first part of a car to break under reduction, and drift is what measures that.
    if worst > 10.0:
        log("  !! WARNING %s changed shape by %.1f%% on %s - that is not a simplification, it is damage. "
            "Raise its budget." % (obj.name, worst, "XYZ"[drift.index(worst)]))
        drifts = STATE["report"].setdefault("drift_warnings", [])
        drifts.append({"name": obj.name, "worst_pct": round(worst, 2), "target": target_tris})
    # Blender's collapse will not reach arbitrarily low ratios - it stops when further collapsing would
    # break the mesh. Measured on the Black_Jeep body: ratio 0.029 asked for 681 triangles and produced
    # 1413, so a tier's budget is a REQUEST and the achieved count is what ships.
    if after > target_tris * 1.35:
        log("  note: %s landed at %d against a %d target (Blender's collapse floor for this mesh)"
            % (obj.name, after, target_tris))
    return {"name": obj.name, "before": before, "after_dissolve": after_dissolve, "after": after,
            "target": target_tris, "ratio": round(ratio, 4),
            "bbox_drift_pct": [round(d, 3) for d in drift], "skipped": False}


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh objects in %s" % opts.blend)

    # Symmetry axis: a car mirrors about its AXLE axis, which is the SHORTER of the two horizontal axes.
    # Getting this wrong is not symmetric-but-wrong, it is destructive - mirrored collapse on the wrong axis
    # folds the nose onto the tail. Derived from the horizontal spans rather than hardcoded, because the
    # Sedan runs its length along X while the more usual convention is nose-along-Y. (An earlier version
    # tested span[0] against span[2] and returned the right answer for the Sedan by coincidence; it gave Y
    # for a car modelled along Y as well, where the correct answer is X.)
    sym = opts.symmetry.strip().upper()
    if sym == "AUTO":
        allpts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
        span = [max(p[i] for p in allpts) - min(p[i] for p in allpts) for i in range(3)]
        forward = 0 if span[0] >= span[1] else 1
        axle = 1 - forward
        sym = "XYZ"[axle]
        log("symmetry auto -> %s   (spans X=%.3f Y=%.3f Z=%.3f; forward=%s, axle=%s)"
            % (sym, span[0], span[1], span[2], "XYZ"[forward], "XYZ"[axle]))
    elif sym == "NONE":
        sym = None

    delimit = {"NORMAL", "MATERIAL", "SEAM", "SHARP", "UV"}
    log("delimit set: %s" % sorted(delimit))
    log("planar dissolve angle: %.1f deg" % opts.dissolve_angle)

    total_before = sum(tri_count(o.data) for o in meshes)
    results = []
    for obj in sorted(meshes, key=lambda o: o.name):
        is_wheel = "wheel" in obj.name.lower()
        target = opts.wheel_tris if is_wheel else opts.body_tris
        results.append(decimate(obj, target, opts.dissolve_angle, delimit, sym, opts.weld,
                                opts.max_parts))

    total_after = sum(tri_count(o.data) for o in meshes)
    log("TOTAL %d -> %d tris (%.1f%% of original, saved %d)"
        % (total_before, total_after, 100.0 * total_after / max(total_before, 1),
           total_before - total_after))

    # A DRIFTED TIER IS A FAILED STAGE, NOT A WARNING. Bounding-box drift is the only measurement here of
    # whether a tier is still the vehicle: the runner calls 19-37% "shredded, not simplified", and it used to
    # gate this stage on exit code + output alone, so the warning line above was the only trace and nothing
    # acted on it. Fail before anything is written - the caller sees a non-zero exit and re-budgets the tier
    # instead of exporting it, and `DONE_DECIMATE` is never printed for a damaged mesh.
    drifts = STATE["report"].get("drift_warnings") or []
    if drifts:
        log("!! FAILED: %s (worst per object) - decimated past the drift limit, which is damage rather "
            "than simplification. Raise the tier's budget. No blend written."
            % ", ".join("%s %.2f%%" % (d["name"], d["worst_pct"]) for d in drifts))
        raise SystemExit(1)

    rep.update({"total_before": total_before, "total_after": total_after,
                "symmetry": sym, "dissolve_angle": opts.dissolve_angle,
                "objects": results, "ok": True})

    os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    log("SAVED %s (%.1f MB)" % (opts.out, os.path.getsize(opts.out) / 1024 / 1024))
    log("DONE_DECIMATE")


def main():
    opts = parse_opts()
    run(opts)
    path = opts.report or (os.path.splitext(opts.out)[0] + ".decimate.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    print("[decimate] report: %s" % path)


main()
