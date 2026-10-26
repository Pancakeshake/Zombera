"""Keep a garment's real openings open, and fill only the import rips, before it is remeshed.

WHY THIS EXISTS, AND WHAT CHANGED. The police shirt arrived from an FBX import with **209 open boundary
edges**: a ripped or patchwork mesh with no continuous hem for the hem solve to find, holes that bake to dark
smudges, and faces where the surface is not. So this step used to close EVERY boundary loop with
`bmesh.ops.holes_fill(sides=0)`, on the written assumption that the loops "are 3-24 edges so none is a garment
opening". Measured on the 2026-10-25 six sources that assumption is false: each is one clean island whose hem,
collar/cuffs (or waist/legs) are modelled openings. The old fill turned them into continuous surfaces -
Long_shirt 76 -> 0 boundary edges, Singlet 135 -> 0, Gym 91 -> 0, Button_Up capped=1, Denim capped=6,
Leather capped=2 - and the later `cut` could only re-open the few it recognised.

So the loops are MEASURED first (`scripts/blender/garment_openings.py`), and only loops that module calls
`rip` are filled. Every other loop - a hem, collar, neck, cuff, armhole, waist, leg, or an `other` rim such as
a pocket/flap - is kept open. When nothing is a rip the mesh is not touched at all (`decision=skip`), and the
clean blend is still written because `run_clothes_source_remesh.ps1` reads it as the remesh input.

`--mode rips` (the default) is that measured rule. `--mode all` is the OLD fill-every-hole code path, kept for
a ripped import whose build-218 output must be reproduced; it still measures and logs the loops, with
`decision=all`. A registry `True` resolves to `rips`.

THE BAKE SOURCE IS STILL NOT TOUCHED. This writes a SEPARATE `<name>_clean.blend`; the bake keeps reading the
original extraction, because the bake transfers colour through the source's own UVs.

    blender -b <source.blend> --python AgentScripts/clean_source_mesh.py -- \
        --object Police_Shirt --output <clean.blend> [--weld 0.0002] [--openings shirt] [--mode rips|all]

Reports `SOURCE_OPENINGS|...` (the measured loops and the decision) before the unchanged `CLEAN|...` lines,
including the boundary-edge count before and after, so "closed" is a measurement rather than a hope.
"""
import os
import sys
from collections import Counter

import bmesh
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "")
OUT = opt("--output", "")
WELD = float(opt("--weld", "0.0002"))
BLEND = opt("--blend", "")
KIND = opt("--openings", "none")
MODE = opt("--mode", "rips")

if not NAME or not OUT:
    raise SystemExit("--object and --output are required")
if MODE not in ("all", "rips"):
    raise SystemExit("--mode %r must be 'all' or 'rips'" % MODE)

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
                                "scripts", "blender"))
import garment_openings  # noqa: E402

# THE EXTRACTED SOURCE HAS TO BE OPENED HERE. This is launched with `--factory-startup` (an empty scene), so
# without this the lookup fails with `object 'X' is not a mesh in ` - an empty file path, which is exactly what
# the chain reported on its first cleaned run. Opening by argument also keeps the script usable on its own.
if BLEND:
    bpy.ops.wm.open_mainfile(filepath=BLEND)

ob = bpy.data.objects.get(NAME)
if ob is None or ob.type != "MESH":
    raise SystemExit("object %r is not a mesh in %s" % (NAME, BLEND or bpy.data.filepath))


def boundary_edges(mesh):
    use = Counter()
    for face in mesh.polygons:
        vs = list(face.vertices)
        for i in range(len(vs)):
            a, b = vs[i], vs[(i + 1) % len(vs)]
            use[(min(a, b), max(a, b))] += 1
    return sum(1 for n in use.values() if n == 1), sum(1 for n in use.values() if n > 2)


def classified(bm):
    """[(vertex_loop, measures, label)] for every boundary loop of `bm`."""
    rows = garment_openings.measures_from_bmesh(bm)
    labels = garment_openings.classify([measure for _loop, measure in rows], KIND)
    return [(loop, measure, label) for (loop, measure), label in zip(rows, labels)]


def rip_edges(bm, rows):
    """The BMEdges belonging to loops classified `rip`."""
    wanted = set()
    for loop, _measure, label in rows:
        if label != "rip":
            continue
        for i, vert in enumerate(loop):
            nxt = loop[(i + 1) % len(loop)]
            wanted.add((min(vert.index, nxt.index), max(vert.index, nxt.index)))
    return [edge for edge in bm.edges if len(edge.link_faces) == 1
            and (min(edge.verts[0].index, edge.verts[1].index),
                 max(edge.verts[0].index, edge.verts[1].index)) in wanted]


def boundary_loops(bm):
    """Walk the open edges into ordered vertex loops - the `all` mode's cap pass, unchanged from git HEAD."""
    adj = {}
    for e in bm.edges:
        if len(e.link_faces) == 1:
            for v in e.verts:
                adj.setdefault(v, set()).add(e)
    seen, loops = set(), []
    for start in list(adj):
        if start in seen:
            continue
        loop, current, previous = [], start, None
        while current is not None and current not in seen:
            seen.add(current)
            loop.append(current)
            nxt = None
            for e in adj.get(current, ()):
                other = e.other_vert(current)
                if other is not previous and other not in seen:
                    nxt = other
                    break
            previous, current = current, nxt
        if len(loop) >= 3:
            loops.append(loop)
    return loops


before_edges, before_nonmanifold = boundary_edges(ob.data)
before_verts, before_faces = len(ob.data.vertices), len(ob.data.polygons)
bm = bmesh.new()
bm.from_mesh(ob.data)
bm.verts.index_update()
rows = classified(bm)
rips = [row for row in rows if row[2] == "rip"]
keep = garment_openings.keep_list([row[2] for row in rows])
loop_count = len(rows)

welded, capped = len(bm.verts), 0
if MODE == "all":
    # THE OLD CODE PATH, UNCHANGED from git HEAD: weld, fill EVERY open loop (`sides=0`), then cap whatever
    # `holes_fill` leaves with one n-gon per walked loop. This is what a ripped import needs to reproduce its
    # build-218 clean; the measured `rips` rule below would keep its hem, cuffs and panel slits open.
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=WELD)
    welded = len(bm.verts)
    open_edges = [e for e in bm.edges if len(e.link_faces) == 1]
    if open_edges:
        bmesh.ops.holes_fill(bm, edges=open_edges, sides=0)
    for loop in boundary_loops(bm):
        try:
            bm.faces.new(loop)
            capped += 1
        except ValueError:
            pass
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
elif rips:
    # A WELD ONLY RUNS WHEN THERE IS SOMETHING TO FILL. `decision=skip` promises the mesh is untouched, and a
    # 0.2 mm remove_doubles is still a mesh change.
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=WELD)
    welded = len(bm.verts)
    bm.verts.index_update()
    edges = rip_edges(bm, classified(bm))
    if edges:
        bmesh.ops.holes_fill(bm, edges=edges, sides=0)
    # `holes_fill` DOES NOT CLOSE THEM ALL (measured: 209 -> 136 before the original cap pass). Any rip loop
    # still open is capped with one n-gon; a loop that a face already spans raises ValueError and is skipped.
    for loop, _measure, label in classified(bm):
        if label != "rip":
            continue
        try:
            bm.faces.new(loop)
            capped += 1
        except ValueError:
            pass
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)

# Measured before the bmesh is freed: in `all` mode every loop was a target, so what is left is what it missed.
remaining = len(boundary_loops(bm)) if MODE == "all" else 0

bm.to_mesh(ob.data)
bm.free()
ob.data.update()

# `.bgl`-free recount on the WRITTEN mesh, so `filled` is a measurement rather than the number of attempts.
if MODE == "rips" and rips:
    check = bmesh.new()
    check.from_mesh(ob.data)
    check.verts.index_update()
    remaining = len([row for row in classified(check) if row[2] == "rip"])
    check.free()
if MODE == "all":
    kept, measured, filled, decision = "-", loop_count, loop_count - remaining, "all"
else:
    kept, measured = (",".join(keep) or "-"), len(rips)
    filled, decision = len(rips) - remaining, ("clean" if rips else "skip")
after_edges, after_nonmanifold = boundary_edges(ob.data)

# THE OPENINGS LINE COMES FIRST, before the unchanged CLEAN lines, and once only. `filled` is known here
# because the fill above has already run; the CLEAN lines are buffered rather than printed early so the
# decision line can lead them without moving the work.
print("SOURCE_OPENINGS|%s|kind=%s|loops=%d|keep=%s|rips=%d|filled=%d|decision=%s"
      % (NAME, KIND, loop_count, kept, measured, filled, decision))
print("CLEAN|%s|before|verts=%d|faces=%d|boundary_edges=%d|nonmanifold_edges=%d"
      % (NAME, before_verts, before_faces, before_edges, before_nonmanifold))
print("CLEAN|%s|after|verts=%d|faces=%d|boundary_edges=%d|nonmanifold_edges=%d|welded_to=%d|capped=%d"
      % (NAME, len(ob.data.vertices), len(ob.data.polygons), after_edges, after_nonmanifold, welded, capped))

for other in list(bpy.data.objects):
    if other is not ob:
        bpy.data.objects.remove(other, do_unlink=True)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("CLEAN|saved=%s" % OUT)
print("CLEAN_END")
