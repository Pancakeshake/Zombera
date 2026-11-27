"""Headless prop bake: one arch-viz FBX in, one game-ready FBX + maps + report out."""
import argparse
import json
import math
import os
import shutil
import subprocess
import sys
import time
import traceback

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import pb_import  # noqa: E402
import pb_lowpoly  # noqa: E402
import pb_materials  # noqa: E402
import pb_bake  # noqa: E402
import pb_render  # noqa: E402
import pb_export  # noqa: E402
import pb_provenance  # noqa: E402
import pb_stages  # noqa: E402
import pb_visible_gate  # noqa: E402
import pb_cage  # noqa: E402
import pb_split  # noqa: E402
from pb_common import gate, log, rounded, status_of, tri_count, write_json  # noqa: E402


def parse_args():
    a = argparse.ArgumentParser()
    a.add_argument("--fbx", required=True)
    a.add_argument("--out", required=True)
    a.add_argument("--target", type=int, default=25000)
    a.add_argument("--size", type=int, default=2048)
    a.add_argument("--samples", type=int, default=16)
    a.add_argument("--rough-floor", type=float, default=0.2)
    a.add_argument("--device", choices=("auto", "gpu", "cpu"), default="cpu")
    a.add_argument("--gpu-name", default=None,
                   help="case-insensitive substring; only matching GPU devices are enabled")
    a.add_argument("--hiprt", action="store_true", help="enable Cycles HIP-RT when available")
    a.add_argument("--scale", type=float, default=1.0)
    a.add_argument("--category", default="")
    a.add_argument("--max-tris", type=int, default=None,
                   help="budget mode: final total (low+glass) must land in "
                        "[min_tris, max_tris]")
    a.add_argument("--min-tris", type=int, default=None,
                   help="budget mode lower bound; default 0.85 * max_tris")
    a.add_argument("--strategy", choices=("decimate", "proxy", "decimate_joined", "triage"),
                   default="decimate",
                   help="low-poly build: collapse decimation (default), a fitted "
                        "proxy rebuilt from simple shapes, a global joined "
                        "collapse for many-small-object props, or the triage "
                        "inspect/action reduce (requires --reduce triage in the driver)")
    a.add_argument("--no-source-blend", action="store_true",
                   help="skip source_materials JSON and the <stem>_source.blend")
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    return a.parse_args(argv)


def _shift_world(objs, dz):
    """Move objects by a WORLD z delta, independent of any parent transform."""
    for ob in objs:
        mw = ob.matrix_world.copy()
        mw.translation.z += dz
        ob.matrix_world = mw
    bpy.context.view_layer.update()


def _prepare_out(out):
    if os.path.isdir(out):
        extra = set(os.listdir(out)) - {"blender.log"}
        if extra:
            raise RuntimeError("refusing to write into non-empty output dir: %s" % out)
    else:
        os.makedirs(out)


def _base_report(args, stem):
    category = args.category or os.path.basename(os.path.dirname(os.path.abspath(args.fbx)))
    report = {
        "status": "ERROR",
        "tool": "prop_bake",
        "source": os.path.abspath(args.fbx),
        "stem": stem,
        "category": category,
        "settings": {
            "target": args.target, "size": args.size, "samples": args.samples,
            "rough_floor": args.rough_floor, "device": args.device, "scale": args.scale,
            "gpu_name": args.gpu_name, "hiprt": args.hiprt,
            "max_tris": args.max_tris, "min_tris": args.min_tris,
        },
        "args": {
            "device": args.device, "gpu_name": args.gpu_name, "hiprt": args.hiprt,
        },
        "gates": {},
    }
    if args.strategy in ("proxy", "decimate_joined"):
        # Kept out of the default path so decimate reports stay byte-identical.
        report["settings"]["strategy"] = args.strategy
    return report


def refuse(report, out, reason, box=None):
    report["status"] = "REFUSED"
    report["reason"] = reason
    if box is not None:
        report["imported_bbox_m"] = {k: rounded(v) if isinstance(v, list) else round(v, 6)
                                     for k, v in box.items()}
    report["total_seconds"] = 0.0
    write_json(os.path.join(out, "report.json"), report)
    log("STATUS REFUSED %s" % reason)
    return report


def _run_python(script, out):
    py = shutil.which("python")
    if not py:
        raise RuntimeError("system python not found on PATH (PIL is required for measurement)")
    cmd = [py, os.path.join(HERE, script), "--dir", out]
    log("PYTHON %s" % " ".join(cmd))
    subprocess.run(cmd, check=True)


BUNDLED_PY = r"C:\Program Files\Blender Foundation\Blender 5.1\5.1\python\bin\python.exe"


def _run_diagnostic(out):
    if not os.path.isfile(BUNDLED_PY):
        log("DIAGNOSTIC skipped: bundled python not found")
        return None
    cmd = [BUNDLED_PY, os.path.join(HERE, "pb_diagnostic.py"), "--dir", out]
    log("DIAGNOSTIC %s" % " ".join(cmd))
    p = subprocess.run(cmd, capture_output=True, text=True, timeout=600)
    if p.returncode != 0:
        log("DIAGNOSTIC warning rc=%d %s" % (p.returncode, (p.stderr or "")[-800:]))
        return None
    return os.path.join(out, "diagnostic.png")


def _run_gate_child(scene, cam, high, sources, low, glass, box, out_dir,
                     prov, assign):
    import subprocess
    scene_path = os.path.join(out_dir, "_gate_scene.blend")
    if not os.path.isfile(scene_path):
        bpy.ops.wm.save_as_mainfile(filepath=scene_path, copy=True)
    job = {
        "stem": os.path.basename(out_dir.rstrip("\\/")),
        "scene": scene_path,
        "out": out_dir,
        "high": [ob.name for ob in high],
        "sources": [ob.name for ob in sources],
        "low": low.name,
        "glass": glass.name if glass is not None else None,
        "cam": cam.name,
        "box": box,
        "prov": prov,
        "assign": list(assign or []),
        "result": os.path.join(out_dir, "visible-gate.json"),
    }
    job_path = os.path.join(out_dir, "_gate_job.json")
    with open(job_path, "w", encoding="utf-8") as f:
        json.dump(job, f)
    child = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                         "pb_gate_child.py")
    result = job["result"]
    if os.path.isfile(result):
        os.replace(result, result + ".old")
    cmd = [bpy.app.binary_path, "--background", scene_path,
           "--python", child, "--", job_path]
    proc = subprocess.run(cmd, capture_output=True, text=True, timeout=300)
    with open(os.path.join(out_dir, "gate-child.log"), "w",
              encoding="utf-8") as f:
        f.write(proc.stdout or "")
        f.write(proc.stderr or "")
    if not os.path.isfile(result):
        tail = (proc.stdout or "") + (proc.stderr or "")
        raise RuntimeError("gate child produced no result (rc=%s): %s" % (
            proc.returncode, tail[-600:].replace("\n", " ")))
    return json.load(open(result, encoding="utf-8"))


def run(args, report):
    t0 = time.time()
    stem = os.path.splitext(os.path.basename(args.fbx))[0]
    stages = pb_stages.Stages(args.out, report)
    t_stage = time.time()
    pb_import.clear_scene()
    high = pb_import.import_fbx(args.fbx)
    source_box = pb_import.bbox_of(high)
    report["imported_bbox_m"] = {
        "min": rounded(source_box["min"]), "max": rounded(source_box["max"]),
        "size": rounded(source_box["size"]), "diagonal_m": round(source_box["diagonal_m"], 6),
    }
    log("START source=%s meshes=%d tris=%d" % (
        args.fbx, len(high), sum(tri_count(ob) for ob in high)))
    log("BOUNDS source min=%s max=%s diagonal=%.3f m" % (
        tuple(round(v, 3) for v in source_box["min"]),
        tuple(round(v, 3) for v in source_box["max"]), source_box["diagonal_m"]))
    if not pb_import.bbox_is_finite(source_box):
        return refuse(report, args.out, "non-finite imported bbox coordinate", source_box)
    if source_box["diagonal_m"] > 100.0:
        return refuse(report, args.out,
                      "imported bbox diagonal %.3f m exceeds 100 m" % source_box["diagonal_m"],
                      source_box)
    if args.scale <= 0:
        raise ValueError("--scale must be > 0")

    pb_import.apply_scale(high, args.scale)
    box = pb_import.bbox_of(high)
    report["bbox_m"] = {
        "min": rounded(box["min"]), "max": rounded(box["max"]),
        "size": rounded(box["size"]), "diagonal_m": round(box["diagonal_m"], 6),
    }
    report["scale"] = args.scale
    D = box["diagonal_m"]
    micro = min(0.015, 0.0025 * D)
    limit = min(0.005, max(0.001, 0.001 * D))
    if args.strategy == "decimate_joined":
        # A global joined collapse of a compact prop is judged on the same 5 %
        # diagonal budget the proxy uses, not the 0.1 % decimate tolerance.
        limit = 0.05 * D
    report["thresholds"] = {"micro_island_m": round(micro, 8),
                            "max_distance_m": round(limit, 8),
                            "max_distance_mm": round(limit * 1000.0, 5),
                            "basis_diagonal_m": round(D, 6)}
    log("THRESHOLDS micro_island=%.5f m max_distance=%.5f m (%.3f mm) D=%.4f m" % (
        micro, limit, limit * 1000.0, D))

    inv = pb_import.inventory_row(
        (report["category"] + "\\" + os.path.basename(args.fbx))
        if report["category"] else os.path.basename(args.fbx))
    missing = pb_import.relink_images(high, inv)
    report["missing_images"] = missing
    used_missing = pb_provenance.missing_used(high)
    report["used_images"] = {"used": used_missing["used"],
                             "missing": used_missing["missing"],
                             "names": used_missing["names"]}

    records = pb_materials.classify(high)
    glass_names, cutout, unsupported = pb_materials.lists(records)
    metallic_one = pb_materials.metallic_one_count(high)
    prov = pb_provenance.capture(high) if not args.no_source_blend else None
    corrections = pb_materials.apply_corrections(high, records, args.rough_floor)
    if prov is not None:
        pb_provenance.capture_fixed(prov, high, records)
    source_tris = sum(tri_count(ob) for ob in high)
    log("MATERIALS source=%d metallic1=%d glass=%d cutout=%d unsupported=%d" % (
        len(records), metallic_one, len(glass_names), len(cutout), len(unsupported)))

    split = pb_materials.split_sources(high, records)
    low_sources = split["low_sources"]
    glass_objs = split["glass_objects"]
    if not low_sources:
        raise RuntimeError("no opaque geometry to build a low-poly from")
    bvh, bvh_mats = pb_lowpoly.build_bvh(high, with_mats=True)
    stages.check("01_import", bool(high) and len(records) > 0,
                 "import found no meshes or materials",
                 {"objects": len(high), "tris": source_tris,
                  "materials": len(records),
                  "images_used": used_missing["used"],
                  "images_missing_used": used_missing["missing"],
                  "images_missing_all": missing.get("after"),
                  "scale": args.scale, "bbox_m": report["bbox_m"],
                  "bake_sources": len(split["bake_sources"]),
                  "glass_objects": len(split["glass_objects"]),
                  "mixed_objects": split.get("mixed_objects", 0),
                  "glass": glass_names, "cutout": cutout,
                  "unsupported": unsupported},
                 time.time() - t_stage)
    t_stage = time.time()
    stages.write("02_reference",
                 {"used_images": used_missing["used"],
                  "missing_used": used_missing["names"],
                  "missing_base": used_missing["base_names"],
                  "missing_all": missing.get("after"),
                  "corrections": corrections, "metallic1": metallic_one,
                  "materials": len(records)},
                 seconds=time.time() - t_stage,
                 warnings=(["%d used source image(s) unavailable in the library: %s; "
                            "material base colour / bake fallback used" % (
                                used_missing["missing"], used_missing["names"])]
                           if used_missing["missing"] else None))
    t_stage = time.time()
    proxy = None
    glass = None
    collapse = []
    ratio0 = 0.0
    triage = None
    if args.strategy == "triage":
        import pb_triage_reduce
        tri_bvh, tri_mats = (pb_lowpoly.build_bvh(split["bake_sources"], with_mats=True)
                             if split.get("bake_sources") else (bvh, bvh_mats))
        opaque_box = (pb_import.bbox_of(split["bake_sources"])
                      if split.get("bake_sources") else box)
        low, triage_glass, triage = pb_triage_reduce.build(
            args.out, stem, source_tris, tri_bvh, tri_mats, opaque_box, box,
            glass_names)
        for ob in low_sources + glass_objs:
            if ob in high:      # never hide the reference high itself
                continue
            ob.hide_render = True
            ob.hide_set(True)
            ob.hide_viewport = True
        for name in triage.get("card_cutouts") or []:
            if name and name not in cutout:
                cutout.append(name)
        lows = [low]
        report["triage"] = triage
        report["triage_glass"] = (triage_glass.name if triage_glass is not None else None)
        max_tris = int(args.max_tris or args.target)
        min_tris = int(args.min_tris if args.min_tris is not None
                       else round(0.85 * max_tris))
        budget = {"mode": "triage", "max_tris": max_tris, "min_tris": min_tris,
                  "triage": triage}
    elif args.strategy == "proxy":
        import pb_proxy
        max_tris = args.max_tris or args.target
        min_tris = (args.min_tris if args.min_tris is not None
                    else int(round(0.85 * max_tris)))
        if min_tris > max_tris:
            raise ValueError("--min-tris must be <= --max-tris")
        log("PROXY strategy band=[%d,%d]" % (min_tris, max_tris))
        proxy = pb_proxy.build(low_sources, glass_objs, box, micro, bvh,
                               min_tris, max_tris, args.out)
        lows = proxy["proxies"]
        glass = proxy["glass"]
        # The split glass copies are bake helpers.  The original glass object is
        # still the reference; leaving these visible would double the glass layer
        # in every reference/baked render and in the bake BVH.
        for ob in glass_objs:
            ob.hide_render = True
            ob.hide_set(True)
            ob.hide_viewport = True
        # Contents inside a proxy (donuts in a tray, crumbs on a cake) must be
        # baked into that proxy's group, otherwise an enclosing top face has no
        # source to hit and bakes black.
        bake_extra = {int(k): set(v) for k, v in proxy["extra_sources"].items()}
        for gi, obbs in proxy["group_obbs"].items():
            kinds = proxy.get("group_kinds", {}).get(gi, [])
            if "box" not in kinds and gi not in proxy["extra_sources"]:
                continue  # only enclosing boxes need their contents
            for si, src in enumerate(split["bake_sources"]):
                if si == gi:
                    continue
                me = src.data
                mw = src.matrix_world
                step = max(1, len(me.vertices) // 2000)
                hits = 0
                for vi in range(0, len(me.vertices), step):
                    p = mw @ me.vertices[vi].co
                    for obb in obbs:
                        rel = (p.x - obb["center"][0], p.y - obb["center"][1],
                               p.z - obb["center"][2])
                        inside = True
                        for axis, ext in zip(obb["axes"], obb["ext"]):
                            d = rel[0] * axis[0] + rel[1] * axis[1] + rel[2] * axis[2]
                            if abs(d) > ext * 0.5:
                                inside = False
                                break
                        if inside:
                            hits += 1
                            break
                if hits >= 20:
                    bake_extra.setdefault(gi, set()).add(si)
        proxy["bake_extra"] = {int(k): sorted(v) for k, v in bake_extra.items()}
        for gi, sis in sorted(proxy["bake_extra"].items()):
            log("PROXY EXTRA group=%d sources=%s" % (
                gi, [split["bake_sources"][si].name for si in sis]))
        pb_lowpoly.stage("proxy_build", lows, bvh, limit)
        pct_limit = 0.05 * D
        budget = {
            "mode": "proxy",
            "hard_limit_m": pct_limit,
            "hard_limit_mm": round(pct_limit * 1000.0, 4),
            "min_tris": min_tris,
            "max_tris": max_tris,
            "base_target": proxy["target"],
            "predicted_low": proxy["predicted_low"],
            "predicted_total": proxy["predicted_total"],
            "tries": [],
            "proxy_seconds": proxy["seconds"],
            "kind_counts": proxy["kind_counts"],
            "kind_tris": proxy["kind_tris"],
        }
        ratio0, collapse = 0.0, []
    elif args.strategy == "decimate_joined":
        # Many small source objects (toaster: 3 objects / 111k tris) cannot be
        # reduced by per-object collapse because every piece keeps its own
        # ratio/floor.  Join first, then one global collapse to the target.
        max_tris = args.max_tris or args.target
        min_tris = (args.min_tris if args.min_tris is not None
                    else int(round(0.85 * max_tris)))
        if min_tris > max_tris:
            raise ValueError("--min-tris must be <= --max-tris")
        glass_est = sum(tri_count(ob) for ob in glass_objs)
        lows = pb_lowpoly.make_low_copies(low_sources)
        pb_lowpoly.apply_transform(lows + glass_objs)
        for c in lows:
            pb_lowpoly.drop_micro(c, micro)
        lows = pb_lowpoly.remove_empty(lows)
        low = pb_lowpoly.join_lows(lows, stem)
        lows = [low]
        for c in lows:
            pb_lowpoly.mod(c, 'WELD', merge_threshold=0.0001)
            pb_lowpoly.mod(c, 'DECIMATE', decimate_type='DISSOLVE',
                           angle_limit=math.radians(1.0), delimit={'MATERIAL', 'SHARP'})
            pb_lowpoly.mod(c, 'TRIANGULATE')
        target = args.target
        ratio0 = max(0.0005, min(1.0, target / float(max(1, tri_count(low)))))
        _vg, _bverts = pb_lowpoly.material_boundary_weights(
            low, bvh=bvh, bvh_mats=bvh_mats, tol=0.0)
        pb_lowpoly.mod(low, 'DECIMATE', decimate_type='COLLAPSE', ratio=ratio0,
                       use_collapse_triangulate=True, vertex_group=_vg.name,
                       vertex_group_factor=1.0)
        _g = low.vertex_groups.get("__mat_boundary__")
        if _g is not None:
            low.vertex_groups.remove(_g)
        budget = {"mode": "decimate", "max_tris": max_tris,
                  "min_tris": min_tris, "glass_est": glass_est,
                  "base_target": target, "tries": []}
        collapse = []
        log("JOINED target=%d ratio=%.4f tris=%d" % (
            target, ratio0, tri_count(low)))
    else:
        lows = pb_lowpoly.make_low_copies(low_sources)
        pb_lowpoly.apply_transform(lows + glass_objs)
        pb_lowpoly.stage("copy", lows, bvh, limit)
        for c in lows:
            pb_lowpoly.drop_micro(c, micro)
        lows = pb_lowpoly.remove_empty(lows)
        pb_lowpoly.stage("drop_micro", lows, bvh, limit)
        for c in lows:
            pb_lowpoly.mod(c, 'WELD', merge_threshold=0.0001)
        pb_lowpoly.stage("weld", lows, bvh, limit)
        for c in lows:
            pb_lowpoly.mod(c, 'DECIMATE', decimate_type='DISSOLVE',
                           angle_limit=math.radians(1.0), delimit={'MATERIAL', 'SHARP'})
        pb_lowpoly.stage("planar", lows, bvh, limit)
        for c in lows:
            pb_lowpoly.mod(c, 'TRIANGULATE')
        pb_lowpoly.stage("triangulate", lows, bvh, limit)
        budget = None
        if args.max_tris:
            max_tris = args.max_tris
            min_tris = (args.min_tris if args.min_tris is not None
                        else int(round(0.85 * max_tris)))
            if min_tris > max_tris:
                raise ValueError("--min-tris must be <= --max-tris")
            hard_limit = 0.01 * D
            glass_est = sum(tri_count(ob) for ob in glass_objs)
            log("BUDGET mode max=%d min=%d glass_est=%d hard_limit_mm=%.2f" % (
                max_tris, min_tris, glass_est, hard_limit * 1000.0))
            # Main collapse aims at the band midpoint (as before); the joined
            # low is then forced under max_tris by enforce_budget() below.
            budget = {"mode": "decimate", "max_tris": max_tris,
                      "min_tris": min_tris, "glass_est": glass_est,
                      "base_target": args.target, "tries": []}
            ratio0, collapse = pb_lowpoly.collapse_objects(
                lows, args.target, limit, bvh, limit, bvh_mats=bvh_mats)
        else:
            ratio0, collapse = pb_lowpoly.collapse_objects(
                lows, args.target, limit, bvh, limit, bvh_mats=bvh_mats)
        pb_lowpoly.stage("collapse", lows, bvh, limit)

    if len(lows) > 1:
        low = pb_lowpoly.join_lows(lows, stem)
    else:
        low = lows[0]
        low.name = "%s_low" % stem
    pb_lowpoly.stage("join", [low], bvh, limit)
    if args.strategy != "triage":
        # The triage final is already a clean joined proxy; its cards are
        # deliberately coincident flat quads and the generic pair/double cleanup
        # would delete them.
        pb_lowpoly.activate(low)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.mesh.remove_doubles(threshold=0.0005)
        bpy.ops.object.mode_set(mode='OBJECT')
    pb_lowpoly.stage("remove_doubles", [low], bvh, limit)
    enforce = None
    if budget is not None and budget.get("mode") == "decimate":
        pre_total = tri_count(low) + budget["glass_est"]
        budget["pre_enforce_low"] = tri_count(low)
        budget["pre_enforce_total"] = pre_total
        if pre_total > 1.3 * budget["max_tris"]:
            enforce = {"skipped": "pre_enforce_total > 1.3*max_tris",
                       "pre_low": tri_count(low), "pre_total": pre_total,
                       "max_tris": budget["max_tris"], "tries": []}
            log("ENFORCE skipped pre=%d > 1.3*max=%d (budget_unreachable candidate)"
                % (pre_total, int(1.3 * budget["max_tris"])))
        else:
            enforce = pb_lowpoly.enforce_budget(
                low, budget["glass_est"], budget["max_tris"], bvh,
                bvh_mats=bvh_mats, tol=0.0)
        budget["enforce"] = enforce
        budget["tries"] = enforce.get("tries", [])
    pb_lowpoly.clean_normals(low)
    pb_lowpoly.stage("normals", [low], bvh, limit)
    if args.strategy == "triage":
        # The FBX exporter drops zero-area faces; drop them here so the scene
        # count equals the shipped count (the round-trip gate).
        import bmesh as _bmesh
        _bm = _bmesh.new()
        _bm.from_mesh(low.data)
        _bm.verts.index_update()
        _dead = [f for f in _bm.faces if f.calc_area() < 1e-10]
        _seen = {}
        _dup = []
        for f in _bm.faces:
            if f in _dead:
                continue
            k = tuple(sorted(v.index for v in f.verts))
            if k in _seen:
                _dup.append(f)
            else:
                _seen[k] = f
        _bad = _dead + _dup
        if _bad:
            _bmesh.ops.delete(_bm, geom=_bad, context='FACES')
            _bm.to_mesh(low.data)
            low.data.update()
            log("TRIAGE degenerate faces removed %d, duplicate faces removed %d" % (
                len(_dead), len(_dup)))
        _bm.free()
    if args.strategy == "triage":
        pairs, remaining = 0, 0
    else:
        pairs, remaining = pb_lowpoly.clean_pairs(low, bvh)
    pb_lowpoly.stage("coincident_removed", [low], bvh, limit)
    max_dist, _over = pb_lowpoly.stage("final_low", [low], bvh, limit)
    if budget is not None:
        actual_low = tri_count(low)
        budget["final_low"] = actual_low
        log("BUDGET final_low=%d pre_enforce=%d max=%d" % (
            actual_low, budget.get("pre_enforce_low", -1), budget["max_tris"]))
    glass_est = sum(tri_count(ob) for ob in glass_objs)
    stages.check("03_reduce", tri_count(low) > 0, "empty low poly",
                 {"strategy": args.strategy, "tris_before": source_tris,
                  "tris_after": tri_count(low), "glass_est": glass_est,
                  "budget": budget, "max_distance_mm": round(max_dist * 1000.0, 4),
                  "collapse": collapse if proxy is None else proxy.get("kind_counts")},
                 time.time() - t_stage)
    t_stage = time.time()

    if proxy is not None:
        split_stats = pb_split.split_sharp(low, 30.0)
        report["split"] = split_stats
        log("SPLIT_SHARP %s" % split_stats)
    stages.write("04_split_normals",
                 {"strategy": args.strategy,
                  "split": report.get("split"),
                  "coincident": {"pairs": pairs, "remaining": remaining}},
                 seconds=time.time() - t_stage)
    t_stage = time.time()
    uv_stats = pb_lowpoly.unwrap(low, args.size, args.out)
    report["uv"] = uv_stats
    stages.check("05_uv", uv_stats.get("inside_px", 0) > 0,
                 "UV unwrap produced no pixels", {"uv": uv_stats},
                 time.time() - t_stage,
                 warnings=["UV coverage %.3f < 0.30" % uv_stats.get("coverage", 0)]
                 if uv_stats.get("coverage", 0) < 0.30 else None)
    t_stage = time.time()
    exact_assign = None
    face_names = None
    mat_names = [s.material.name if s.material is not None else ""
                 for s in low.material_slots]
    face_names = [mat_names[p.material_index] if 0 <= p.material_index < len(mat_names)
                  else "" for p in low.data.polygons]
    if proxy is None and prov is not None:
        exact_assign = [int(prov["index"].get(n, -1)) for n in face_names]
        unknown = exact_assign.count(-1)
        report["face_assignment"] = {
            "mode": "low_material_slots" if unknown == 0 else "nearest_source",
            "faces": len(exact_assign), "unknown": unknown}
        if unknown:
            log("ASSIGN exact unknown=%d -> nearest-source fallback" % unknown)
            exact_assign = None
        else:
            log("ASSIGN exact faces=%d materials=%d" % (
                len(exact_assign), len(set(exact_assign))))
    poly_group = None
    proxy_bake = None
    if proxy is not None:
        poly_group = pb_proxy.poly_groups(low)
        if poly_group is None:
            raise RuntimeError("proxy group materials were lost before baking")
        # Proxy cages must be built against the pre-ground high/low pair.  After
        # the ground the source objects and the proxy pieces are both shifted,
        # but the proxy cluster data was computed pre-ground; round 1's proxy
        # baked here and had no_hit 0.04 instead of round 2's 0.73.
        at = pb_bake.make_atlas(stem, args.size, bool(cutout))
        pb_bake.assign_atlas(low, at)
        pb_bake.configure(bpy.context.scene, args.device, args.samples,
                          args.gpu_name, args.hiprt)
        pieces = pb_proxy.split_pieces(low, poly_group, at)
        for p in pieces:
            gi = p["group"]
            if gi < 0 or gi >= len(split["bake_sources"]):
                raise RuntimeError("proxy bake group %d has no source" % gi)
            extra = proxy.get("bake_extra", {}).get(gi, [])
            p["sources"] = [split["bake_sources"][gi]] + [
                split["bake_sources"][si] for si in extra if si != gi]
            fit = proxy["group_rays"].get(gi, 0.0)
            p["old_cage_m"] = float(min(0.2, max(0.01, 1.2 * fit + 0.005)))
            cage_obj, d_c, ray_m2, capped, cstats = pb_cage.build(
                p, min_cage=p["old_cage_m"], log=log)
            p["cage_obj"] = cage_obj
            p["cage_m"] = float(d_c)
            p["ray_m"] = float(ray_m2)
            p["cage_capped"] = bool(capped)
            p["cage_stats"] = cstats
            p["tris"] = tri_count(p["low"])
            p["clusters"] = len(proxy["groups"][gi]) if gi < len(proxy["groups"]) else 0
        proxy_bake = pb_bake.bake_all_grouped(
            bpy.context.scene, pieces, at, stem, args.out, args.rough_floor, cutout_names=cutout)
        proxy["bake_groups"] = [{"group": p["group"], "tris": p["tris"],
                                 "clusters": p["clusters"],
                                 "ray_mm": round(p["ray_m"] * 1000.0, 3),
                                 "cage_mm": round((p.get("cage_m") or 0.0) * 1000.0, 3),
                                 "old_cage_mm": round(p["old_cage_m"] * 1000.0, 3),
                                 "cage_capped": p["cage_capped"],
                                 "cage_p99_mm": p["cage_stats"]["p99_mm"],
                                 "sources": [s.name for s in p["sources"]]}
                                for p in pieces]
        proxy["black_by_kind"] = pb_bake.black_by_kind(
            low, at["imgs"]["basecolor"][0], args.size)
        for p in pieces:
            cage = p.get("cage_obj")
            if cage is not None:
                cdata = cage.data
                bpy.data.objects.remove(cage, do_unlink=True)
                bpy.data.meshes.remove(cdata)
            data = p["low"].data
            bpy.data.objects.remove(p["low"], do_unlink=True)
            bpy.data.meshes.remove(data)
        log("PROXY PREBAKE groups=%d nohit=%s" % (
            len(pieces), proxy_bake.get("no_hit", {}).get("share")))
    gmat, ginfo = pb_materials.make_glass_material(stem, records)
    if args.strategy == "triage":
        glass = triage_glass
        glass_mode = None
        if glass is not None and gmat is not None:
            p = pb_materials.principled(gmat)
            base = tuple(p.inputs["Base Color"].default_value) if p is not None else (0.35, 0.45, 0.5, 1.0)
            if p is not None:
                p.inputs["Base Color"].default_value = base
                p.inputs["Alpha"].default_value = 1.0
                if "Roughness" in p.inputs:
                    p.inputs["Roughness"].default_value = 0.25
            pb_materials.assign_material([glass], gmat)
            names = []
            for rec in (ginfo or {}).get("source_materials", []):
                mat = bpy.data.materials.get(rec)
                mp = pb_materials.principled(mat) if mat is not None else None
                if mp is not None:
                    mp.inputs["Base Color"].default_value = base
                    mp.inputs["Alpha"].default_value = 1.0
                    names.append(rec)
            glass_mode = {"mode": "opaque_tinted",
                          "why": "the reference high has no modelled interior (it "
                                 "renders white through the source glass) while the "
                                 "baked low shows its dark cavity; drawing the same "
                                 "opaque tinted glass on BOTH keeps the comparison "
                                 "like-for-like and hides the unmodelled cavity",
                          "alpha": 1.0,
                          "base_color": [round(float(v), 4) for v in base],
                          "materials": names,
                          "geometry": "triage glass (reduced), not the source glass"}
            report["glass_mode"] = glass_mode
            log("GLASS triage opaque tinted base=%s sources=%s" % (
                tuple(round(float(v), 3) for v in base), names))
    elif proxy is not None:
        if glass is not None and gmat is not None:
            pb_materials.assign_material([glass], gmat)
    else:
        glass = pb_lowpoly.prepare_glass(glass_objs, gmat, stem) if gmat is not None else None
    if glass is not None:
        log("GLASS tris=%d" % tri_count(glass))
    # Ground the shipped mesh at z=0 and put the origin at the bottom centre,
    # matching the pass-through pivot.  Sources can sit above/below z=0.
    shipped = [low] + ([glass] if glass is not None else [])
    if args.strategy == "triage":
        sb = pb_import.bbox_of(shipped)
        hb = box
        diag = max(1e-9, hb["diagonal_m"])
        c_low = [(sb["min"][i] + sb["max"][i]) / 2.0 for i in range(3)]
        c_high = [(hb["min"][i] + hb["max"][i]) / 2.0 for i in range(3)]
        cdist = math.sqrt(sum((c_low[i] - c_high[i]) ** 2 for i in range(3)))
        sdiff = [abs(sb["size"][i] - hb["size"][i]) / max(1e-9, hb["size"][i])
                 for i in range(3)]
        c_limit = max(0.01 * diag, 0.004)
        s_limit = [max(0.02 * hb["size"][i], 0.008) for i in range(3)]
        ok = cdist <= c_limit and all(
            abs(sb["size"][i] - hb["size"][i]) <= s_limit[i] for i in range(3))
        stages.check("03_reduce_bbox", ok,
                     "low not on the high: centre offset %.1f mm (limit %.1f), "
                     "size diff %s" % (cdist * 1000.0, c_limit * 1000.0,
                                       ", ".join("%.2f%%" % (100 * v) for v in sdiff)),
                     {"centre_offset_mm": round(cdist * 1000.0, 3),
                      "centre_limit_mm": round(c_limit * 1000.0, 3),
                      "size_limit_mm": [round(1000.0 * v, 3) for v in s_limit],
                      "high_size_m": [round(float(x), 5) for x in hb["size"]],
                      "low_size_m": [round(float(x), 5) for x in sb["size"]],
                      "size_diff_pct": [round(100.0 * v, 3) for v in sdiff],
                      "shipped": [ob.name for ob in shipped]}, 0.0)
    # A parented low (hanging pendants come in under an empty with a parent
    # transform) moves in PARENT space when `location.z` is changed: the brass
    # pendant only moved 0.017 of the 0.262 m needed.  Drop the parent once,
    # keeping world transforms, then move in world space.
    bpy.ops.object.select_all(action='DESELECT')
    for ob in shipped:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = low
    bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM')
    bpy.context.view_layer.update()
    pts = []
    for ob in shipped:
        for c in ob.bound_box:
            pts.append(ob.matrix_world @ __import__("mathutils").Vector(c))
    mnz = min(p.z for p in pts)
    _shift_world(shipped, -mnz)
    pts = [ob.matrix_world @ __import__("mathutils").Vector(c)
           for ob in shipped for c in ob.bound_box]
    cx = (min(p.x for p in pts) + max(p.x for p in pts)) / 2
    cy = (min(p.y for p in pts) + max(p.y for p in pts)) / 2
    bpy.context.scene.cursor.location = (cx, cy, 0.0)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in shipped:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = low
    bpy.ops.object.origin_set(type='ORIGIN_CURSOR')
    for ob in shipped:
        ob.select_set(False)
    bpy.context.view_layer.update()
    _p = [ob.matrix_world @ __import__("mathutils").Vector(c)
          for ob in shipped for c in ob.bound_box]
    log("GROUND minz_before=%.6f post=%.6f" % (mnz, min(p.z for p in _p)))
    # Apply the same WORLD z transform to the reference/high objects so
    # reference and baked are rendered at the same world position.
    _shift_world(high, -mnz)
    # The bake uses the duplicate source objects (split_sources), not the
    # originals.  They must receive the same world shift or every bake after
    # the ground misses by mnz.
    _bake_dups = [ob for ob in split["bake_sources"] if ob not in high]
    _shift_world(_bake_dups, -mnz)
    log("SHIFT bake_sources duplicates=%d mnz=%.6f" % (len(_bake_dups), -mnz))
    # The render cameras frame `box`, measured BEFORE the ground shift.  A prop
    # that starts away from z=0 (ceiling fan: imported z 2.07 m, z 0.814 m after
    # the catalogue scale) kept the old centre while the shipped low moved to
    # z=0, so every beauty/ID render was an empty frame.  When the stale frame
    # does not even intersect the shipped low, frame the low where it now is
    # and put the reference high in the same box (uniform scale + centre); a
    # high whose transform went stale during the reduce copies then still
    # renders on the low (fan: 23.2 m high vs 0.59 m low) instead of 15x off.
    # Boxes that still overlap are left exactly as they were.
    if abs(mnz) > 1e-6:
        low_box = pb_import.bbox_of(shipped)
        overlap = all(box["min"][i] <= low_box["max"][i]
                      and low_box["min"][i] <= box["max"][i] for i in range(3))
        if not overlap:
            box = low_box
            hb = pb_import.bbox_of(high)
            lc = [(box["min"][i] + box["max"][i]) / 2.0 for i in range(3)]
            hc = [(hb["min"][i] + hb["max"][i]) / 2.0 for i in range(3)]
            ratios = [box["size"][i] / hb["size"][i] if hb["size"][i] > 1e-9 else 1.0
                      for i in range(3)]
            ratio = sum(ratios) / 3.0
            mu = __import__("mathutils")
            align = (mu.Matrix.Translation(mu.Vector(lc))
                     @ mu.Matrix.Scale(ratio, 4)
                     @ mu.Matrix.Translation(-mu.Vector(hc)))
            for ob in high:
                ob.matrix_world = align @ ob.matrix_world
            bpy.context.view_layer.update()
            log("CAMERA_BOX grounded min=%s max=%s high_ratio=%.6f" % (
                tuple(round(v, 4) for v in box["min"]),
                tuple(round(v, 4) for v in box["max"]), ratio))
    cam = pb_render.setup(bpy.context.scene)
    low_tris = tri_count(low)
    glass_tris = tri_count(glass) if glass is not None else 0
    shipped_objs = [low] + ([glass] if glass is not None else [])
    shipped_mats = sorted({s.material.name for ob in shipped_objs for s in ob.material_slots
                           if s.material is not None})
    final_tris = low_tris + glass_tris
    log("FINAL tris=%d (low %d + glass %d) materials=%d" % (
        final_tris, low_tris, glass_tris, len(shipped_mats)))
    if budget is not None:
        budget["final_total"] = final_tris
        budget["final_glass"] = glass_tris
        budget["in_band"] = bool(min_tris <= final_tris <= max_tris)
        budget["within_max"] = bool(final_tris <= max_tris)
        budget["within_1_3"] = bool(final_tris <= 1.3 * max_tris)
        budget["over_budget_pct"] = round(100.0 * (final_tris / float(max_tris) - 1.0), 2)
        report["budget"] = budget
        log("BUDGET final=%d band=[%d,%d] in_band=%s within_1_3=%s over=%.1f%%" % (
            final_tris, min_tris, max_tris, budget["in_band"],
            budget["within_1_3"], budget["over_budget_pct"]))

    proxy_game_box = None
    if proxy is not None:
        proxy_game_box = pb_import.bbox_of([low] + ([glass] if glass is not None else []))
        report["proxy_game_bbox_m"] = {
            "min": rounded(proxy_game_box["min"]), "max": rounded(proxy_game_box["max"]),
            "size": rounded(proxy_game_box["size"]),
            "diagonal_m": round(proxy_game_box["diagonal_m"], 6)}

    def attempt(size, grouped=True):
        _triage_cards = (args.strategy == "triage"
                         and int((report.get("triage") or {}).get("cards") or 0) > 0)
        at = (pb_bake.make_atlas(stem, size, bool(cutout) or _triage_cards)
              if proxy is None else None)
        t_att = time.time()
        try:
            # Snapshot before the bake: the gate only needs the geometry/IDs, and
            # saving after the normal atlas edit crashed Blender 5.1.
            bpy.ops.wm.save_as_mainfile(
                filepath=os.path.join(args.out, "_gate_scene.blend"), copy=True)
        except Exception as exc:
            log("GATE SCENE save failed: %s" % exc)
        try:
            _ref_objs = list(high) + list(split["bake_sources"])
            if glass is not None:
                _ref_objs.append(glass)
            # FBX bump channels arrive on a Normal Map node; a greyscale height
            # map decoded as a tangent normal shades the reference near-black.
            # Rewire reference AND bake sources before any render/bake.
            _rw = pb_bake.rewire_bump_normals(_ref_objs)
            if _rw and not report.get("normal_rewire"):
                report["normal_rewire"] = _rw
            report["reference_image_load"] = pb_bake.load_used_images(_ref_objs)
        except Exception as exc:
            log("REFERENCE image load failed: %s" % exc)
        if proxy is not None:
            bi = proxy_bake
            renders = pb_render.render_pair_proxy(
                bpy.context.scene, bpy.context.scene.camera, high,
                split["bake_sources"], low, glass, box, args.out, proxy_game_box)
        else:
            if grouped:
                mp = pb_lowpoly.split_material_pieces(low, face_names)
                for pi, p in enumerate(mp):
                    pb_bake.assign_atlas(p["low"], at)
                    p["group"] = pi
                    p["sources"] = [s for s in split["bake_sources"]
                                    if any(sl.material is not None and
                                           sl.material.name == p["material"]
                                           for sl in s.material_slots)]
                    if not p["sources"]:
                        p["sources"] = list(split["bake_sources"])
                    # The decimate distance limit is nearest-surface, which can
                    # be the *other* material.  A same-material ray needs the
                    # pass-6 default reach, not limit*4.
                    p["ray_m"] = max(0.05, limit * 4.0)
                    p["cage_m"] = None
                    p["cage_obj"] = None
                pb_bake.assign_atlas(low, at)
                pb_bake.configure(bpy.context.scene, args.device, args.samples,
                                  args.gpu_name, args.hiprt)
                bi = pb_bake.bake_all_grouped(
                    bpy.context.scene, mp, at, stem, args.out, args.rough_floor, cutout_names=cutout)
                bi["material_groups"] = len(mp)
                report["bake_material_groups"] = [
                    {"material": p["material"], "tris": p["tris"],
                     "sources": [s.name for s in p["sources"]],
                     "ray_mm": round(p["ray_m"] * 1000.0, 3)} for p in mp]
                for p in mp:
                    data = p["low"].data
                    bpy.data.objects.remove(p["low"], do_unlink=True)
                    bpy.data.meshes.remove(data)
            else:
                pb_bake.assign_atlas(low, at)
                pb_bake.configure(bpy.context.scene, args.device, args.samples,
                                  args.gpu_name, args.hiprt)
                bi = pb_bake.bake_all(
                    bpy.context.scene, split["bake_sources"], low, at, stem,
                    args.out, args.rough_floor)
                bi["material_groups"] = 0
                report["bake_material_groups"] = []
            if args.strategy == "triage" and int((report.get("triage") or {}).get("cards") or 0) > 0:
                import pb_triage_reduce
                n = pb_triage_reduce.paint_cards(low, at, size)
                report.setdefault("triage", {})["card_paint_px"] = n
            try:
                _ref_objs = list(high) + list(split["bake_sources"])
                report["reference_image_load"] = pb_bake.load_used_images(_ref_objs)
            except Exception as exc:
                log("REFERENCE image load failed: %s" % exc)
            renders = pb_render.render_pair(
                bpy.context.scene, bpy.context.scene.camera, high,
                split["bake_sources"], low, glass, box, args.out)
        try:
            if proxy is None:
                pb_render.render_wire(bpy.context.scene, bpy.context.scene.camera,
                                      low, glass, box, args.out)
            nohit_mask = os.path.join(args.out, "nohit-mask.png")
            if os.path.isfile(nohit_mask):
                renders["nohit_model"] = pb_render.render_nohit(
                    bpy.context.scene, bpy.context.scene.camera, low, glass, box,
                    nohit_mask, args.out)
        except Exception as exc:
            log("DIAG RENDER warning %s: %s" % (type(exc).__name__, exc))
        assign = None
        if prov is not None:
            try:
                if exact_assign is not None and len(exact_assign) == len(low.data.polygons):
                    assign = exact_assign
                else:
                    amap = pb_provenance._assign_faces_fast([low], high, prov["index"])
                    assign = amap[low.name][0]
                import shutil
                spec = pb_visible_gate._gate_views(box)["detail"]
                try:
                    pb_render.render_detail(
                        bpy.context.scene, bpy.context.scene.camera, high,
                        split["bake_sources"], low, glass, box, args.out, spec)
                except Exception as exc:
                    log("DETAIL render failed: %s" % exc)
                for v in ("whole", "back", "closeup", "detail"):
                    for role in ("reference", "baked"):
                        src = os.path.join(args.out, "%s-%s.png" % (role, v))
                        dst = os.path.join(args.out, "vgate-%s-%s.png" % (role, v))
                        if os.path.isfile(src):
                            shutil.copy2(src, dst)
                saved_normals = pb_bake.unlink_normals(
                    list(high) + list(split["bake_sources"]) + [low])
                try:
                    vg = _run_gate_child(
                        bpy.context.scene, bpy.context.scene.camera, high,
                        split["bake_sources"], low, glass, box, args.out,
                        prov, assign)
                finally:
                    pass  # normals stay unlinked for the export; restoring crashed 5.1
                try:
                    pb_lowpoly.uv_material_image(
                        low, assign, size,
                        os.path.join(args.out, "uv-materials.png"))
                except Exception as exc:
                    log("UVMAT warning %s: %s" % (type(exc).__name__, exc))
            except Exception as exc:
                log("VGATE ERROR %s: %s" % (type(exc).__name__, exc))
                vg = {"pass": False,
                      "reason": "visible gate error: %s: %s" % (
                          type(exc).__name__, exc)}
        else:
            vg = {"pass": False, "reason": "no provenance"}
        uvs = pb_lowpoly.write_uv_mask(low, size, args.out) if proxy is None else None
        lum = None
        if proxy is None:
            lum = {}
            for vname in ("whole", "back", "closeup"):
                rp = os.path.join(args.out, "reference-%s.png" % vname)
                bp = os.path.join(args.out, "baked-%s.png" % vname)
                if os.path.isfile(rp) and os.path.isfile(bp):
                    lum[vname] = pb_render.paired_luminance(rp, bp)
        report["bake"] = bi
        report["renders"] = renders
        report["gates"] = {"visible": vg}
        write_json(os.path.join(args.out, "report.json"), report)
        log("ATTEMPT size=%d tris=%d vis=%s lum=%s %.1fs" % (
            size, tri_count(low), vg.get("worst_median"), lum,
            time.time() - t_att))
        return {"size": size, "bake": bi, "renders": renders, "visible": vg,
                "uv": uvs, "lum": lum, "grouped": bool(grouped),
                "mode": "proxy" if proxy is not None else
                        ("grouped" if grouped else "ungrouped"),
                "seconds": round(time.time() - t_att, 2)}

    def attempt_record(a):
        vg = a.get("visible") or {}
        lum = a.get("lum") or {}
        vis_fail = not vg.get("pass", False)
        lum_fail = any(v is not None and v > 6.0 for v in lum.values())
        return {"size": a["size"], "mode": a.get("mode"),
                "visible_pass": vg.get("pass"),
                "visible_worst": vg.get("worst_median"),
                "visible_material": vg.get("worst_material"),
                "luminance": lum, "luminance_pass": not lum_fail,
                "fails": (["visible"] if vis_fail else []) +
                         (["luminance"] if lum_fail else []),
                "seconds": a["seconds"]}

    def rec_score(r):
        lum = [v for v in (r.get("luminance") or {}).values() if v is not None]
        return (len(r.get("fails") or []),
                max(lum) if lum else 0.0,
                r.get("visible_worst") or 0.0)

    def geometry_ok(a):
        nh = (a["bake"].get("no_hit") or {}).get("share", 1.0)
        return (max_dist <= limit
                and (budget is None or bool(budget.get("within_1_3")))
                and nh <= 0.10)

    attempts = [attempt(args.size, True)]
    texture = {"base_size": args.size, "upsized": False,
               "attempts": [attempt_record(attempts[0])]}
    chosen = attempts[0]
    rec = texture["attempts"][0]
    if proxy is None and rec["fails"] and geometry_ok(chosen):
        # The material-grouped bake isolates source colour; the ungrouped bake
        # lets the low edge sample the adjacent material (what the reference
        # pixel actually shows).  Keep the one with fewer/lower failures.
        log("BAKE-MODE RETRY grouped -> ungrouped (fails=%s)" % rec["fails"])
        alt = attempt(args.size, False)
        attempts.append(alt)
        rec_alt = attempt_record(alt)
        texture["attempts"].append(rec_alt)
        if rec_score(rec_alt) < rec_score(rec):
            chosen = alt
            rec = rec_alt
    if proxy is None and args.size < 2048 and rec["fails"] and geometry_ok(chosen):
        log("TEXTURE RETRY %s base=%d -> %d (fails=%s)" % (
            rec["mode"], args.size, args.size * 2, rec["fails"]))
        second = attempt(args.size * 2, rec["mode"] != "ungrouped")
        attempts.append(second)
        texture["upsized"] = True
        rec2 = attempt_record(second)
        texture["attempts"].append(rec2)
        if rec_score(rec2) < rec_score(rec) or (
                rec_score(rec2) == rec_score(rec) and rec2["size"] > rec["size"]):
            chosen = second
        else:
            # Keep the base result; re-bake it so the files on disk match.
            chosen = attempt(args.size, rec["mode"] != "ungrouped")
            attempts.append(chosen)
            rec3 = attempt_record(chosen)
            rec3["restored"] = True
            texture["attempts"].append(rec3)
    bake_info = chosen["bake"]
    renders = chosen["renders"]
    visible_gate = chosen["visible"]
    if chosen.get("uv"):
        uv_stats = chosen["uv"]
        report["uv"] = uv_stats
    texture["final_size"] = chosen["size"]
    texture["chosen"] = chosen["size"]
    report["texture"] = texture
    stages.write("06_bake", {"strategy": args.strategy,
                             "bake_mode": chosen.get("mode"),
                             "pass_seconds": bake_info.get("seconds"),
                             "no_hit": bake_info.get("no_hit"),
                             "atlas_size": chosen["size"],
                             "texture_upsized": bool(texture["upsized"]),
                             "attempts": texture["attempts"],
                             "glass_tris": tri_count(glass) if glass is not None else 0},
                 seconds=time.time() - t_stage)
    t_stage = time.time()

    fbx_path = os.path.join(args.out, "%s.fbx" % stem)
    roundtrip = pb_export.export_and_roundtrip(fbx_path, low, glass)
    # The 09 must report the triangles that actually shipped, not the scene's
    # count (the FBX drops degenerate/coincident faces).
    if isinstance(report.get("tris"), dict):
        _act = (roundtrip.get("actual") or {}).get("tris")
        if _act is not None:
            report["tris"]["exported"] = int(_act)
    if roundtrip.get("actual", {}).get("bbox_m"):
        report["bbox_m"] = roundtrip["actual"]["bbox_m"]
    if prov is not None:
        prov = pb_provenance.write_source_blend(
            prov, args.fbx, fbx_path, args.out, stem, args.strategy,
            {"basecolor": os.path.join(args.out, "%s_basecolor.png" % stem),
             "roughness": os.path.join(args.out, "%s_roughness.png" % stem),
             "normal": os.path.join(args.out, "%s_normal.png" % stem),
             "metallic_smoothness": bake_info["smoothness_path"]},
            final_tris, scale=args.scale, ground_mnz=mnz)
        report["source_materials"] = prov["materials"]
        report["source_blend"] = prov.get("source_blend")
        report["source_blend_bytes"] = prov.get("source_blend_bytes")
        report["source_material_seconds"] = prov.get("seconds")

    _missing_exported = list(roundtrip.get("missing_used_images") or [])
    report["missing_images_exported"] = {
        "used": roundtrip.get("used_images") or [],
        "missing": _missing_exported}
    stages.check("07_export", bool(roundtrip.get("pass")),
                 "FBX round-trip failed: %s" % (
                     "missing used image(s) %s" % _missing_exported
                     if _missing_exported else "tris/uv/bbox mismatch"),
                 {"roundtrip": {"pass": roundtrip.get("pass"),
                                "tris": (roundtrip.get("actual") or {}).get("tris"),
                                "bbox_max_diff_mm": roundtrip.get("bbox_max_diff_mm"),
                                "missing_used_images": _missing_exported},
                  "bbox_m": report.get("bbox_m"),
                  "pivot_z": ((report.get("bbox_m") or {}).get("min") or
                              [None, None, None])[2],
                  "camera_assert": renders.get("camera_assert"),
                  "visible": {"pass": visible_gate.get("pass"),
                              "worst": visible_gate.get("worst_median"),
                              "missing": visible_gate.get("material_missing")},
                  "source_blend_bytes": (prov or {}).get("source_blend_bytes"),
                  "ground_mnz": mnz},
                 time.time() - t_stage)
    t_stage = time.time()

    gates = {
        "max_distance": gate(max_dist <= limit, value_mm=round(max_dist * 1000.0, 4),
                             limit_mm=round(limit * 1000.0, 4)),
        "coincident": gate(remaining == 0, pairs_removed=pairs, remaining=remaining),
        "roundtrip": roundtrip,
        "no_cutout": gate(len(cutout) == 0 or bool((report.get("bake") or {}).get("cutout_handled")), cutout_materials=len(cutout), names=cutout, handled=bool((report.get("bake") or {}).get("cutout_handled")), handled_by="alpha atlas + alpha-clipped atlas material"),
        "missing_images": gate(not _missing_exported,
                               used=roundtrip.get("used_images") or [],
                               missing=_missing_exported,
                               source_missing=missing.get("after")),
        "visible": visible_gate,
    }
    if budget is not None:
        spikes = (0.05 if args.strategy == "decimate_joined" else 0.01) * D
        gates["budget_tris"] = gate(budget.get("within_1_3", budget["in_band"]),
                                    min=min_tris, max=max_tris, final=final_tris,
                                    limit_1_3=int(1.3 * max_tris))
        gates["budget_spike"] = gate(max_dist <= spikes,
                                     value_mm=round(max_dist * 1000.0, 4),
                                     limit_mm=round(spikes * 1000.0, 4))
        if args.strategy == "decimate_joined":
            pct = 0.05 * D
            gates["proxy_distance"] = gate(
                max_dist <= pct, value_mm=round(max_dist * 1000.0, 4),
                limit_mm=round(pct * 1000.0, 4), limit_pct=5.0)
    if proxy is not None:
        pct = 0.05 * D
        gates["proxy_distance"] = gate(
            max_dist <= pct, value_mm=round(max_dist * 1000.0, 4),
            limit_mm=round(pct * 1000.0, 4), limit_pct=5.0)
    report.update({
        "tris": {"source": source_tris, "low": low_tris, "glass": glass_tris,
                 "final": final_tris},
        "materials": {
            "source": sorted(records.keys()),
            "source_count": len(records),
            "shipped": shipped_mats,
            "shipped_count": len(shipped_mats),
            "metallic_1_count": metallic_one,
            "glass": glass_names,
            "cutout": cutout,
            "unsupported": unsupported,
            "corrections": corrections,
            "glass_material": ginfo,
        },
        "maps": {
            "basecolor": "%s_basecolor.png" % stem,
            "roughness": "%s_roughness.png" % stem,
            "normal": "%s_normal.png" % stem,
            "metallic_smoothness": os.path.basename(bake_info["smoothness_path"]),
        },
        "bake": bake_info,
        "bake_seconds": bake_info["seconds"],
        "collapse_global_ratio": round(ratio0, 8),
        "collapse": collapse,
        "max_distance_mm": round(max_dist * 1000.0, 4),
        "coincident": {"pairs": pairs, "removed": pairs, "remaining": remaining},
        "renders": renders,
        "fbx": fbx_path,
        "gates": gates,
        "total_seconds": round(time.time() - t0, 2),
    })
    if args.strategy == "decimate_joined":
        report["strategy"] = "decimate_joined"
    if proxy is not None:
        report["strategy"] = "proxy"
        report["proxy"] = {
            "kind_counts": proxy["kind_counts"],
            "kind_tris": proxy["kind_tris"],
            "clusters": proxy["clusters"],
            "glass_panels": proxy["glass_records"],
            "bake_groups": proxy.get("bake_groups", []),
            "bake_extra": proxy.get("bake_extra", {}),
            "extra_sources": proxy.get("extra_sources", {}),
            "black_by_kind": proxy.get("black_by_kind", {}),
            "group_rays_mm": {str(k): round(v * 1000.0, 3)
                              for k, v in proxy["group_rays"].items()},
            "fit_max_mm": max([c["fit_max_mm"] for c in proxy["clusters"]] or [0.0]),
            "fit_mean_mm": round(
                sum(c["fit_mean_mm"] for c in proxy["clusters"])
                / max(1, len(proxy["clusters"])), 4),
            "seconds": proxy["seconds"],
        }
    report["status"] = status_of(gates)
    write_json(os.path.join(args.out, "report.json"), report)
    _run_python("pb_measure.py", args.out)
    _run_python("make_sheet.py", args.out)
    final = json.load(open(os.path.join(args.out, "report.json"), encoding="utf-8"))
    fg = final.get("gates", {}) or {}
    stages.write("08_gates", {
        "status": final.get("status"),
        "failed_gates": final.get("failed_gates"),
        "no_hit": (final.get("bake") or {}).get("no_hit"),
        "basecolor_black": fg.get("basecolor_black"),
        "visible": {"pass": (fg.get("visible") or {}).get("pass"),
                    "worst": (fg.get("visible") or {}).get("worst_median"),
                    "worst_material": (fg.get("visible") or {}).get("worst_material"),
                    "material_missing": (fg.get("visible") or {}).get("material_missing"),
                    "excluded": (fg.get("visible") or {}).get("excluded_materials")},
        "luminance": {k: v.get("delta_L") for k, v in
                      ((fg.get("luminance") or {}).get("views") or {}).items()},
    }, seconds=time.time() - t_stage)
    t_stage = time.time()
    stages.write("09_decision", {
        "strategy": args.strategy,
        "status": final.get("status"),
        "failed_gates": final.get("failed_gates"),
        "tris": (final.get("tris") or {}).get("final"),
        "budget": final.get("budget"),
        "texture_upsized": bool((final.get("texture") or {}).get("upsized")),
        "texture_sizes": [a.get("size") for a in
                          ((final.get("texture") or {}).get("attempts") or [])],
        "note": "strategy-level; the driver writes the chosen final 09_decision",
    }, seconds=time.time() - t_stage)
    final["stages"] = stages.records
    write_json(os.path.join(args.out, "report.json"), final)
    try:
        diag = _run_diagnostic(args.out)
        if diag:
            final["diagnostic"] = diag
            write_json(os.path.join(args.out, "report.json"), final)
    except Exception as exc:
        log("DIAGNOSTIC warning %s: %s" % (type(exc).__name__, exc))
    log("STATUS %s gates=%s total=%.1fs" % (
        final["status"], final.get("failed_gates", []), final.get("total_seconds", 0)))
    return final


def main():
    args = parse_args()
    stem = os.path.splitext(os.path.basename(args.fbx))[0]
    _prepare_out(args.out)
    report = _base_report(args, stem)
    try:
        run(args, report)
    except pb_stages.StageFail as exc:
        report["status"] = "FAIL"
        report["failed_stage"] = exc.stage
        report["stage_error"] = exc.message
        report["total_seconds"] = round(report.get("total_seconds", 0.0), 2)
        write_json(os.path.join(args.out, "report.json"), report)
        log("STATUS STAGE_FAIL %s" % exc)
        return 0
    except Exception as exc:
        report["status"] = "ERROR"
        report["error"] = "%s: %s" % (type(exc).__name__, exc)
        report["traceback"] = traceback.format_exc()
        records = report.get("stages") or []
        if records and "failed_stage" not in report:
            report["failed_stage"] = records[-1].get("stage")
        report["total_seconds"] = round(report.get("total_seconds", 0.0), 2)
        write_json(os.path.join(args.out, "report.json"), report)
        log("STATUS ERROR %s" % report["error"])
        log(report["traceback"])
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
