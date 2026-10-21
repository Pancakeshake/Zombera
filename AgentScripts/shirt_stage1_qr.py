"""STAGE 1: remesh a dense garment into a low-poly quad garment, then unwrap it -- Quad Remesher, headless.

WHY THIS DRIVES THE ENGINE DIRECTLY. Blender's two remeshers on this machine are both modal operators,
measured rather than assumed:

    bpy.ops.qremesher.remesh()          -> RUNNING_MODAL (needs a GUI event loop)
    bpy.ops.object.quadriflow_remesh()  -> CANCELLED, in background AND in GUI mode with poll()==True

Modal operators make no progress under `--background`, and QuadriFlow cancels even with a window, so
neither can be used. But Quad Remesher's real work is done by an external executable, and the addon only
wraps it: export the selection to FBX, write `RetopoSettings.txt`, `Popen([xremesh.exe, "-s", settings])`,
then import `retopo.fbx`. That is all plain subprocess work, so it can be reproduced headlessly with no
operator and no event loop. The FBX axis flags and the settings keys below are copied from the addon
(qr_operators.export_selected_mesh_fbx / import_mesh_fbx and qr_exe.writeSettingsFile) so the engine sees
exactly what it would see from the GUI.

Quad Remesher is also the better tool for the job: it is field-aligned and it REFINES existing openings
instead of welding them shut, so the garment keeps the four boundary loops (hem, collar, two cuffs) that
an arm, a neck and a body have to pass through.

Usage:
    blender --background --factory-startup --python shirt_stage1_qr.py --
        --src <blend> --out <dir> --target 2000
        [--obj NAME] [--name Shirt_Lo] [--symmetric] [--no-uv] [--timeout 900]
"""
import argparse
import json
import math
import os
import subprocess
import sys
import time

import bmesh
import bpy
import numpy as np

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_stage1_qr")
p.add_argument("--src", required=True)
p.add_argument("--out", required=True)
p.add_argument("--target", type=int, default=2000)
p.add_argument("--obj", default=None)
p.add_argument("--name", default="Shirt_Lo")
p.add_argument("--symmetric", action="store_true")
p.add_argument("--no-uv", action="store_true", dest="no_uv")
p.add_argument("--uv-angle", type=float, default=66.0, dest="uv_angle")
p.add_argument("--uv-margin", type=float, default=0.02, dest="uv_margin")
p.add_argument("--timeout", type=float, default=900.0)
opts = p.parse_args(raw)

os.makedirs(opts.out, exist_ok=True)
report = {"src": opts.src, "target": opts.target}


def say(text):
    print(text, flush=True)


def unixify(path):
    return path.replace("\\", "/")


QR_VERSION = "1.4"
ENGINE = os.path.join(os.getenv("ALLUSERSPROFILE", r"C:\ProgramData"),
                      "Exoside/QuadRemesher/Datas_Blender/QuadRemesherEngine_%s/xremesh.exe" % QR_VERSION)
if not os.path.isfile(ENGINE):
    raise SystemExit("Quad Remesher engine not found at %s" % ENGINE)
say("S1 engine=%s" % ENGINE)

bpy.ops.wm.open_mainfile(filepath=opts.src)
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
if not meshes:
    raise SystemExit("no mesh in %s" % opts.src)
src = bpy.data.objects[opts.obj] if opts.obj else max(meshes, key=lambda o: len(o.data.polygons))
say("S1 source=%s verts=%d polys=%d" % (src.name, len(src.data.vertices), len(src.data.polygons)))


def boundary_loops(ob, tag, limit=6):
    me = ob.data
    mw = ob.matrix_world
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    adj = {}
    for e in boundary:
        for v in e.verts:
            adj.setdefault(v.index, []).append(e)
    loops, used = [], set()
    for e in boundary:
        if e.index in used:
            continue
        comp, stack = [], [e]
        used.add(e.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for v in cur.verts:
                for ne in adj.get(v.index, []):
                    if ne.index not in used:
                        used.add(ne.index)
                        stack.append(ne)
        loops.append(comp)
    loops.sort(key=len, reverse=True)
    rows = []
    say("S1 %s boundary_edges=%d boundary_loops=%d" % (tag, len(boundary), len(loops)))
    for i, comp in enumerate(loops[:limit]):
        vs = sorted({v.index for e in comp for v in e.verts})
        P = np.array([[*(mw @ bm.verts[j].co)] for j in vs], dtype=float)
        c = P.mean(axis=0)
        d = P - c
        _w, vecs = np.linalg.eigh(d.T @ d / max(1, len(P)))
        nrm = vecs[:, 0]
        rad = float(np.linalg.norm(d, axis=1).mean())
        rows.append({"edges": len(comp), "centre": [round(float(x), 4) for x in c],
                     "radius": round(rad, 4), "normal": [round(float(x), 4) for x in nrm]})
        say("S1   loop[%d] edges=%-4d centre=(%+.3f, %+.3f, %+.3f) radius=%.3f normal=(%+.3f, %+.3f, %+.3f)"
            % (i, len(comp), c[0], c[1], c[2], rad, nrm[0], nrm[1], nrm[2]))
    bm.free()
    return rows


report["before"] = boundary_loops(src, "BEFORE")

# ------------------------------------------------------- export -> engine -----
work = os.path.join(os.environ.get("TEMP", opts.out), "Exoside", "QuadRemesher", "Blender")
os.makedirs(work, exist_ok=True)
input_fbx = unixify(os.path.join(work, "inputMesh.fbx"))
retopo_fbx = unixify(os.path.join(work, "retopo.fbx"))
settings_fn = unixify(os.path.join(work, "RetopoSettings.txt"))
progress_fn = unixify(os.path.join(work, "progress.txt"))
for stale in (retopo_fbx, progress_fn):
    if os.path.isfile(stale):
        os.remove(stale)

bpy.ops.object.select_all(action="DESELECT")
src.select_set(True)
bpy.context.view_layer.objects.active = src
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
bpy.ops.object.select_all(action="DESELECT")
src.select_set(True)
bpy.context.view_layer.objects.active = src

try:
    bpy.ops.preferences.addon_enable(module="io_scene_fbx")
except Exception:  # noqa: BLE001
    pass

bpy.ops.export_scene.fbx(filepath=input_fbx, use_selection=True, bake_anim=False, global_scale=1,
                         apply_unit_scale=False, apply_scale_options="FBX_SCALE_NONE",
                         use_space_transform=False, axis_forward="-X", axis_up="Z")
say("S1 exported %s (%d bytes)" % (input_fbx, os.path.getsize(input_fbx)))

with open(settings_fn, "w", encoding="utf-8") as fh:
    fh.write("HostApp=Blender\n")
    fh.write("HostAppVer=%s\n" % bpy.app.version_string)
    fh.write('FileIn="%s"\n' % input_fbx)
    fh.write('FileOut="%s"\n' % retopo_fbx)
    fh.write('ProgressFile="%s"\n' % progress_fn)
    fh.write("TargetQuadCount=%d\n" % opts.target)
    fh.write("CurvatureAdaptivness=%s\n" % 50)
    fh.write("ExactQuadCount=%d\n" % 0)          # 0 = let the engine adapt local density
    fh.write("UseVertexColorMap=%s\n" % False)
    fh.write("UseMaterialIds=%d\n" % 0)
    fh.write("UseIndexedNormals=%d\n" % 0)
    fh.write("AutoDetectHardEdges=%d\n" % 1)
    if opts.symmetric:
        fh.write("SymAxis=X\n")
        fh.write("SymLocal=1\n")
say("S1 settings written (target=%d symmetric=%s)" % (opts.target, opts.symmetric))

t0 = time.time()
err = None
try:
    proc = subprocess.run([ENGINE, "-s", settings_fn], capture_output=True, text=True,
                          timeout=opts.timeout)
    engine_out = (proc.stdout or "") + (proc.stderr or "")
    say("S1 engine rc=%d in %.1fs" % (proc.returncode, time.time() - t0))
    for line in engine_out.strip().splitlines()[:20]:
        say("S1   engine| %s" % line)
except subprocess.TimeoutExpired:
    err = "engine timeout after %.0fs" % opts.timeout
    say("S1 ENGINE TIMEOUT")
except Exception as exc:  # noqa: BLE001
    err = "%s: %s" % (type(exc).__name__, exc)
    say("S1 ENGINE FAILED %s" % err)

if not os.path.isfile(retopo_fbx):
    raise SystemExit("S1 NO OUTPUT: %s missing. err=%s" % (retopo_fbx, err))
say("S1 retopo.fbx = %d bytes" % os.path.getsize(retopo_fbx))

# ------------------------------------------------------------ import ----------
before_names = {o.name for o in bpy.data.objects}
bpy.ops.import_scene.fbx(filepath=retopo_fbx, global_scale=1, use_manual_orientation=True,
                         axis_forward="-X", axis_up="Z")
new = [o for o in bpy.data.objects if o.name not in before_names and o.type == "MESH"]
if not new:
    raise SystemExit("S1 import produced no mesh")
ob = max(new, key=lambda o: len(o.data.polygons))
# The engine works in the input's local space, so match the source's transform.
ob.location = src.location
ob.rotation_euler = src.rotation_euler
ob.scale = src.scale
ob.name = opts.name
ob.data.name = opts.name
for extra in new:
    if extra is not ob:
        bpy.data.objects.remove(extra, do_unlink=True)
if src.name in bpy.data.objects and src is not ob:
    bpy.data.objects.remove(src, do_unlink=True)

bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

me = ob.data
quads = sum(1 for f in me.polygons if len(f.vertices) == 4)
tris = sum(1 for f in me.polygons if len(f.vertices) == 3)
say("S1 QR RESULT verts=%d faces=%d quads=%d(%.1f%%) tris=%d"
    % (len(me.vertices), len(me.polygons), quads, 100.0 * quads / max(1, len(me.polygons)), tris))
report["after"] = boundary_loops(ob, "AFTER")
report["result_verts"] = len(me.vertices)
report["result_faces"] = len(me.polygons)
report["quad_pct"] = round(100.0 * quads / max(1, len(me.polygons)), 2)
report["engine_seconds"] = round(time.time() - t0, 2)
report["materials"] = [s.material.name if s.material else None for s in ob.material_slots]

# ------------------------------------------------------------------ UV --------
uv = {}
if not opts.no_uv:
    while ob.data.uv_layers:
        ob.data.uv_layers.remove(ob.data.uv_layers[0])
    ob.data.uv_layers.new(name="UVMap")
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    uv_err = None
    t1 = time.time()
    try:
        bpy.ops.uv.smart_project(angle_limit=math.radians(opts.uv_angle),
                                 island_margin=opts.uv_margin, area_weight=0.0,
                                 correct_aspect=True, scale_to_bounds=False)
        bpy.ops.uv.average_islands_scale()
        bpy.ops.uv.pack_islands(margin=0.006)
    except Exception as exc:  # noqa: BLE001
        uv_err = "%s: %s" % (type(exc).__name__, exc)
    bpy.ops.object.mode_set(mode="OBJECT")

    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    uvl = bm.loops.layers.uv.active
    parent = list(range(len(bm.faces)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for e in bm.edges:
        lf = e.link_faces
        if len(lf) != 2:
            continue
        f0, f1 = lf
        uv0 = {l.vert.index: l[uvl].uv.copy() for l in f0.loops}
        uv1 = {l.vert.index: l[uvl].uv.copy() for l in f1.loops}
        sh = set(uv0) & set(uv1)
        if sh and all((uv0[i] - uv1[i]).length < 1e-5 for i in sh):
            ra, rb = find(f0.index), find(f1.index)
            if ra != rb:
                parent[rb] = ra
    islands = len({find(i) for i in range(len(bm.faces))})

    GRID = 512
    grid = np.zeros((GRID, GRID), dtype=np.int16)
    uv_area = 0.0
    for f in bm.faces:
        pts = np.array([[l[uvl].uv.x, l[uvl].uv.y] for l in f.loops], dtype=float)
        uv_area += 0.5 * abs(np.dot(pts[:, 0], np.roll(pts[:, 1], -1))
                             - np.dot(pts[:, 1], np.roll(pts[:, 0], -1)))
        lo = np.clip((pts.min(axis=0) * GRID).astype(int), 0, GRID - 1)
        hi = np.clip((pts.max(axis=0) * GRID).astype(int), 0, GRID - 1)
        for gy in range(lo[1], hi[1] + 1):
            for gx in range(lo[0], hi[0] + 1):
                px, py = (gx + 0.5) / GRID, (gy + 0.5) / GRID
                inside = False
                for i in range(len(pts)):
                    x0, y0 = pts[i]
                    x1, y1 = pts[(i + 1) % len(pts)]
                    if (y0 > py) != (y1 > py) and px < (x1 - x0) * (py - y0) / (y1 - y0) + x0:
                        inside = not inside
                if inside:
                    grid[gy, gx] += 1
    claimed = int((grid > 0).sum())
    over = int((grid > 1).sum())
    uvs = np.array([[l[uvl].uv.x, l[uvl].uv.y] for f in bm.faces for l in f.loops], dtype=float)
    tri_area = 0.0
    for f in bm.faces:
        vs = [v.co for v in f.verts]
        for i in range(1, len(vs) - 1):
            tri_area += (vs[i] - vs[0]).cross(vs[i + 1] - vs[0]).length / 2.0
    bm.free()
    dens = 1024.0 * math.sqrt(uv_area / tri_area) if tri_area > 0 else 0.0
    uv = {"islands": islands, "uv_area": round(float(uv_area), 5),
          "u_range": [round(float(uvs[:, 0].min()), 4), round(float(uvs[:, 0].max()), 4)],
          "v_range": [round(float(uvs[:, 1].min()), 4), round(float(uvs[:, 1].max()), 4)],
          "overlap_pct": round(100.0 * over / max(1, claimed), 3),
          "texel_density_px_per_m_at_1024": round(dens, 1),
          "surface_area_m2": round(tri_area, 4), "error": uv_err,
          "elapsed_s": round(time.time() - t1, 2)}
    say("S1 UV %.1fs islands=%d uv_area=%.4f overlap=%.2f%% texel_density=%.1f px/m @1024 err=%s"
        % (time.time() - t1, islands, uv_area, 100.0 * over / max(1, claimed), dens, uv_err))
report["uv"] = uv

out_blend = os.path.join(opts.out, "%s.blend" % opts.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
report["out"] = out_blend
with open(os.path.join(opts.out, "stage1-qr.json"), "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=2)

say("S1 SUMMARY faces=%d quads=%.1f%% loops=%s islands=%s overlap=%.2f%% -> %s"
    % (len(me.polygons), report["quad_pct"], [r["edges"] for r in report["after"]],
       uv.get("islands"), uv.get("overlap_pct", 0.0), out_blend))
print("DONE_STAGE1QR")
