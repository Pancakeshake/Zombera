"""Remesh an X-split PAIR one half at a time, join the halves, then bake once on the pair.

WHY (measured on Surgical_Gloves, 2026-10-26). Its two hand islands (388 v / 387 v) have nearest
vertices only 2.49 mm apart at centre X. Quad Remesher at 1000 with `--symmetry X` bridged them into ONE
751-vert island spanning -0.4754..0.4754 plus a 17-vert centre scrap, so the fit wore the pair on one
hand. Remeshing each half separately makes a bridge impossible whatever the gap.

OPT-IN: the other four gloves already come back one island per hand, so splitting them would change
their retopo for no defect. The rule lives on the registry row (`remesh_split="x"`); this script REFUSES
a source that is not exactly two mirror islands split by centre X and never falls back to the fused
remesh. The output keeps the contract: one blend, `<Item>` (joined remesh) + `<Item>_source` (authored
mesh the bake samples), same names, one UV layer after the bake.

  python AgentScripts\\remesh_pair_halves.py --input <clean.blend> --object NAME --output <out.blend> ^
      --quads 1000 --blender <blender.exe> --remesh <quad_remesh_gui_cli.py> --temp <work\\NAME_halves>
"""
import argparse
import os
import subprocess
import sys
import time

try:                                    # inside Blender; the host driver never imports it
    import bpy
    import bmesh
except ImportError:                     # plain host python: driver mode
    bpy = bmesh = None

CROSS_FRACTION_MAX = 0.02               # an island may reach at most 2% of the pair width past centre
SIDE_MIN_FRACTION = 0.10                # its centroid must be at least 10% out, or the split is a guess

def log(message):
    print("[pair] %s" % message, flush=True)

def split_decision(island_count, side_signs, centre_cross_fraction, centroid_fractions):
    """The rule as data: two islands, one each side of centre X, neither straddling it -> "x"; else None.

    Pure so `selfcheck.py` can pin it without Blender: two islands -> split, one island -> no split.
    """
    if island_count != 2 or sorted(side_signs) != [-1, 1]:
        return None
    if centre_cross_fraction > CROSS_FRACTION_MAX or min(centroid_fractions) < SIDE_MIN_FRACTION:
        return None
    return "x"

def parse():
    # Blender-side invocations put the script's flags after `--`; the host driver is plain python.
    argv = (sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []) if bpy else sys.argv[1:]
    parser = argparse.ArgumentParser(prog="remesh_pair_halves")
    parser.add_argument("--phase", default="", help="split|join; empty runs the host driver")
    parser.add_argument("--input", required=True)
    parser.add_argument("--object", required=True)
    parser.add_argument("--quads", type=int, default=1000)
    for name in ("output", "halves", "temp", "blender", "remesh"):
        parser.add_argument("--" + name, default="")
    return parser.parse_args(argv)

def face_islands(bm):
    """Connected face groups (one garment island each)."""
    seen, groups = set(), []
    for face in bm.faces:
        if face.index in seen: continue
        stack, group = [face], []
        seen.add(face.index)
        while stack:
            cur = stack.pop()
            group.append(cur.index)
            for other in (o for e in cur.edges for o in e.link_faces):
                if other.index not in seen:
                    seen.add(other.index); stack.append(other)
        groups.append(group)
    return groups

def classify(obj):
    """centre_x, width, {face_index: side} and facts for a two-island pair."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table(); bm.verts.ensure_lookup_table()
    mw = obj.matrix_world
    xs = [(mw @ v.co).x for v in bm.verts]
    centre_x, width = (min(xs) + max(xs)) * 0.5, max(xs) - min(xs)
    groups = face_islands(bm)
    side_of, signs, cross, fractions = {}, [], 0.0, []
    for group in groups:
        verts = {v.index for index in group for v in bm.faces[index].verts}
        cx = sum((mw @ bm.verts[i].co).x for i in verts) / len(verts)
        side = 1 if cx > centre_x else -1
        signs.append(side)
        fractions.append(abs(cx - centre_x) / max(width * 0.5, 1e-9))
        past = [abs((mw @ bm.verts[i].co).x - centre_x)
                for i in verts if (mw @ bm.verts[i].co).x * side < 0]   # reach onto the other side
        cross = max(cross, (max(past) / width) if past else 0.0)
        for index in group:
            side_of[index] = side
    faces = len(bm.faces)
    bm.free()
    return dict(islands=len(groups), verts=len(obj.data.vertices), faces=faces, centre_x=centre_x,
                width=width, signs=signs, cross=cross, centroid_fractions=fractions, side_of=side_of)

def do_split(opts):
    """Write one blend per half, each holding only that half under its own name."""
    bpy.ops.wm.open_mainfile(filepath=opts.input)
    obj = bpy.data.objects.get(opts.object)
    if obj is None or obj.type != "MESH":
        raise SystemExit("no mesh %r in %s" % (opts.object, opts.input))
    facts = classify(obj)
    decision = split_decision(facts["islands"], facts["signs"], facts["cross"],
                              facts["centroid_fractions"])
    log("SPLIT|%s|islands=%d|verts=%d|faces=%d|centre_x=%.6f|width=%.4f|centroid_frac=%s|"
        "cross_frac=%.5f|decision=%s"
        % (opts.object, facts["islands"], facts["verts"], facts["faces"], facts["centre_x"],
           facts["width"], ",".join("%.3f" % f for f in facts["centroid_fractions"]),
           facts["cross"], decision or "refused"))
    if decision is None:
        raise SystemExit("PAIR_SPLIT refused: %r is not exactly two mirror islands split by centre X "
                         "(islands=%d signs=%s cross=%.5f)" % (opts.object, facts["islands"],
                                                               facts["signs"], facts["cross"]))
    os.makedirs(opts.temp, exist_ok=True)
    for tag, side in (("L", -1), ("R", 1)):
        bpy.ops.wm.open_mainfile(filepath=opts.input)
        obj = bpy.data.objects.get(opts.object)
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        bm.faces.ensure_lookup_table()
        facts = classify(obj)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if facts["side_of"].get(f.index) != side],
                         context="FACES")
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context="VERTS")
        bm.to_mesh(obj.data)
        bm.free()
        obj.name = obj.data.name = "%s_%s" % (opts.object, tag)
        for other in list(bpy.data.objects):
            if other is not obj:
                bpy.data.objects.remove(other, do_unlink=True)
        path = os.path.join(opts.temp, "%s_%s.blend" % (opts.object, tag))
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=path)
        log("SPLIT|half=%s|path=%s|verts=%d|faces=%d"
            % (tag, path, len(obj.data.vertices), len(obj.data.polygons)))
    log("SPLIT|DONE phase=done ok=True")

def do_join(opts):
    """Join the two remeshed halves, append the authored source back, save the padded-source contract."""
    halves = [p for p in opts.halves.split(",") if p]
    if len(halves) != 2:
        raise SystemExit("--halves needs two blends, got %r" % opts.halves)
    left_name, right_name = "%s_L" % opts.object, "%s_R" % opts.object
    bpy.ops.wm.open_mainfile(filepath=halves[0])
    target = bpy.data.objects.get(left_name)
    if target is None:
        raise SystemExit("no %r in %s" % (left_name, halves[0]))
    for other in list(bpy.data.objects):
        if other is not target:
            bpy.data.objects.remove(other, do_unlink=True)
    bpy.ops.wm.append(filepath=halves[1], directory=halves[1] + "/Object/", filename=right_name)
    right = bpy.data.objects.get(right_name)
    if right is None:
        raise SystemExit("append brought no %r from %s" % (right_name, halves[1]))
    for obj in bpy.data.objects:
        obj.select_set(False)
    target.select_set(True)
    right.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.join()
    target.name = target.data.name = opts.object
    before = set(bpy.data.objects)
    bpy.ops.wm.append(filepath=opts.input, directory=opts.input + "/Object/", filename=opts.object)
    added = [obj for obj in bpy.data.objects if obj not in before and obj.type == "MESH"]
    if not added:
        raise SystemExit("append brought no authored source %r from %s" % (opts.object, opts.input))
    source = added[0]
    source.name = source.data.name = "%s_source" % opts.object
    for other in list(bpy.data.objects):
        if other not in (target, source):
            bpy.data.objects.remove(other, do_unlink=True)
    source.hide_render = True
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("JOIN|%s|verts=%d|faces=%d|source=%s|out=%s"
        % (opts.object, len(target.data.vertices), len(target.data.polygons), source.name, opts.output))
    log("JOIN|DONE phase=done ok=True")

def run(cmd, log_path):
    with open(log_path, "wb") as handle:
        proc = subprocess.run(cmd, stdout=handle, stderr=subprocess.STDOUT)
    with open(log_path, "r", encoding="utf-8", errors="replace") as handle:
        return proc.returncode, handle.read()

def echo(text, prefixes):
    for line in text.splitlines():
        if line.startswith(prefixes):
            print(line, flush=True)

def drive(opts):
    """Split -> one GUI remesh per half (sequentially) -> join."""
    if not (opts.blender and opts.remesh):
        raise SystemExit("driver needs --blender and --remesh")
    temp = opts.temp or (os.path.splitext(opts.output)[0] + "_halves")
    os.makedirs(temp, exist_ok=True)
    started = time.time()
    base = [opts.blender, "--background", "--factory-startup", "--python", __file__, "--"]
    common = ["--input", opts.input, "--object", opts.object]
    code, text = run(base + ["--phase", "split"] + common + ["--temp", temp],
                     os.path.join(temp, "split.log"))
    echo(text, "[pair]")
    if "SPLIT|DONE" not in text:
        raise SystemExit(text.strip().splitlines()[-1] if text.strip() else "split wrote no log")
    half_quads = max(2, int(round(opts.quads / 2.0)))
    remeshed = []
    for tag in ("L", "R"):
        half = os.path.join(temp, "%s_%s.blend" % (opts.object, tag))
        out = os.path.join(temp, "%s_%s_%d.blend" % (opts.object, tag, half_quads))
        remeshed.append(out)
        log("REMESH|half=%s|quads=%d|input=%s" % (tag, half_quads, half))
        if not os.path.exists(half):
            raise SystemExit("split wrote no %s" % half)
        code, text = run([opts.blender, "--factory-startup", "--python", opts.remesh, "--",
                          "--input", half, "--object", "%s_%s" % (opts.object, tag),
                          "--output", out, "--quads", str(half_quads), "--exact", "--symmetry", "none",
                          "--keep-source", "--timeout", "900"], os.path.join(temp, "remesh-%s.log" % tag))
        echo(text, ("[qr-cli] DONE", "[qr-cli] imported"))
        if not os.path.exists(out):
            raise SystemExit("half %s remeshed to no output; see %s/remesh-%s.log" % (tag, temp, tag))
        print("[pair] DONE phase=done ok=True elapsed=%.1fs (half %s)" % (time.time() - started, tag),
              flush=True)
    code, text = run(base + ["--phase", "join"] + common + ["--output", opts.output, "--halves",
                                                            ",".join(remeshed)],
                     os.path.join(temp, "join.log"))
    echo(text, "[pair]")
    if not os.path.exists(opts.output):
        raise SystemExit("join wrote no %s; see %s/join.log" % (opts.output, temp))
    log("DONE phase=done ok=True elapsed=%.1fs quads=%d halves=%d"
        % (time.time() - started, opts.quads, half_quads))
    log("PAIR_SPLIT|%s|quads=%d|half_quads=%d|out=%s" % (opts.object, opts.quads, half_quads, opts.output))

def main():
    opts = parse()
    if bpy is None:
        drive(opts)
        return 0
    if opts.phase == "split":
        do_split(opts)
    elif opts.phase == "join":
        do_join(opts)
    else:
        raise SystemExit("run the driver, or pass --phase split|join")
    return 0
if __name__ == "__main__":
    sys.exit(main())
