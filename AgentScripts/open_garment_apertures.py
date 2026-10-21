"""Cut a garment's apertures open, so an arm, a neck and a body can pass THROUGH it.

THE PROBLEM THIS SOLVES. A Meshy-AI garment scans as a WATERTIGHT BLOB: its neck and sleeve openings are
tunnels through a closed surface, not open boundaries. Measured on Shirt_Retopo, `boundary_edges=0` - the
mesh has no openings, so there is nothing for an arm to pass through. The reference garment has the four a
shirt must have:

    Shirt_Fix  loop 1  83 edges  z 1.006  0.429 x 0.373   <- hem, the body passes through
    Shirt_Fix  loop 2  36 edges  z 1.700  0.209 x 0.199   <- neck
    Shirt_Fix  loop 3  28 edges  x +0.254                <- arm hole
    Shirt_Fix  loop 4  25 edges  x -0.206                <- arm hole

No amount of scaling, fitting or draping can produce those, because the EDGES do not exist. They have to be
cut, and that is a topology operation, not a transform.

HOW. Each aperture is cut as a plane: every face whose centre lies beyond the plane is deleted, which
leaves a clean boundary loop at the cut. The planes come from the BODY's anatomy - the neck bone and the
arm bones give the neck and shoulder positions - rather than from guessed offsets, so the loops land where
the limbs actually are.

Usage:
    blender --background --factory-startup --python open_garment_apertures.py -- <file.blend>
        --body UMA_Human_Male --rig Hips --garment Shirt_Retopo
        [--neck-margin 0.02] [--hem-margin 0.02] [--sleeve-margin 0.02]
        [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="open_garment_apertures")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--rig", default=None)
p.add_argument("--garment", required=True)
p.add_argument("--neck-margin", type=float, default=0.06)
p.add_argument("--hem-margin", type=float, default=0.02)
p.add_argument("--sleeve-margin", type=float, default=0.02)
p.add_argument("--neck-radius", type=float, default=0.13,
               help="how far from the neck axis a face can be and still be a collar cap rather than a "
                    "shoulder top; a shoulder is horizontal too, so the radius is what separates them")
p.add_argument("--keep-loop", type=int, default=16,
               help="boundary loops smaller than this are treated as cut damage and filled back in")
p.add_argument("--keep-double-wall", action="store_true",
               help="keep both walls of the solid instead of collapsing to a single-sided shell")
p.add_argument("--pair-radius", type=float, default=0.06,
               help="loops whose centres are within this distance are concentric; the smaller is the inner wall")
p.add_argument("--hem-truncate", action="store_true",
               help="open the hem by deleting everything below the hem plane, rather than only the "
                    "downward-facing faces")
p.add_argument("--arm-bone", default="ArmAdjust")
p.add_argument("--neck-bone", default="NeckAdjust")
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


bpy.ops.wm.open_mainfile(filepath=opts.file)
obj = bpy.data.objects.get(opts.garment)
rig = bpy.data.objects.get(opts.rig) if opts.rig else None
if obj is None:
    raise SystemExit("need garment %r" % opts.garment)

M = obj.matrix_world
world = [M @ v.co for v in obj.data.vertices]
xs = [q.x for q in world]
zs = [q.z for q in world]
x_lo, x_hi = min(xs), max(xs)
z_lo, z_hi = min(zs), max(zs)
log("APERTURE garment=%r verts=%d faces=%d  x %.4f..%.4f  z %.4f..%.4f"
    % (obj.name, len(world), len(obj.data.polygons), x_lo, x_hi, z_lo, z_hi))


def bone_world(name):
    # No rig at all means this is a bare source mesh being prepared for a remesh, where the apertures
    # have to be cut BEFORE Quad Remesher runs - it reproduces the source's topology, so an opening that
    # does not exist in the source cannot appear in the retopo.
    if rig is None:
        return None
    b = rig.data.bones.get(name)
    return None if b is None else rig.matrix_world @ b.head_local


neck = bone_world(opts.neck_bone) or bone_world("NeckAdjust")
arms = {s: bone_world("%s%s" % (s, opts.arm_bone)) for s in ("Left", "Right")}
log("APERTURE neck bone %s = %s" % (opts.neck_bone, "none" if neck is None else
                                    "(%.3f, %.3f, %.3f)" % (neck.x, neck.y, neck.z)))
for s, v in arms.items():
    log("APERTURE %s %s = %s" % (s, opts.arm_bone, "none" if v is None else
                                 "(%.3f, %.3f, %.3f)" % (v.x, v.y, v.z)))

# Each aperture is bounded by a plane; the normal test below decides which faces inside that bound are the
# cap rather than the surrounding fabric.
hem_z = z_lo + opts.hem_margin
neck_z = z_hi - opts.neck_margin
sleeve_x = x_hi - opts.sleeve_margin

# --- cut selection by SURFACE NORMAL, not by plane alone.
#
# A plane through an aperture slices whatever it meets, which on a closed scan is the WALLS of a tunnel -
# measured, that turned each sleeve into TWO concentric loops instead of one opening. What has to go is the
# CAP: the patch that closes the hole, whose normal points along the opening's axis. Fabric hangs
# perpendicular to that axis, so the normal separates them cleanly.
#
# The neck also needs a radial bound, because a shoulder top is horizontal too - without it the cut takes
# the shoulders off with the collar.
NORMAL_COS = 0.45          # ~63 degrees from the opening axis
if neck is None:
        # No skeleton: take the neck axis from the garment`s own top band, which on a T-posed shirt is
        # the collar. Logged so the substitution is visible rather than silent.
        top = [q for q in world if q.z >= z_hi - 0.12 * (z_hi - z_lo)]
        if top:
            neck = Vector((sum(q.x for q in top) / len(top), sum(q.y for q in top) / len(top), z_hi))
            log("APERTURE no rig: neck axis taken from the garment top band = (%.3f, %.3f)" % (neck.x, neck.y))
neck_axis = Vector((neck.x, neck.y)) if neck else None
neck_radius = opts.neck_radius
log("APERTURE planes: hem z<%.4f   neck z>%.4f (within %.3f of the neck axis)   sleeves |x|>%.4f"
    % (hem_z, neck_z, neck_radius, sleeve_x))

bm = bmesh.new()
bm.from_mesh(obj.data)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
bm.normal_update()
Mw = M

# --- Collapse the double wall FIRST, while the shape is still closed.
#
# A Meshy garment is a SOLID, not a sheet: it has an outer surface and an inner one, which is why every
# aperture came out as a PAIR of concentric loops (measured: hem 34 + 28 edges at the same height). A game
# shirt is a single-sided shell, and the inner wall would also be visible through every opening.
#
# The two walls are told apart by ray casting along the face normal: an OUTER face looks into open space
# and hits nothing, an INNER face looks across the cavity and hits the far wall. That is a property of the
# surface itself, so it needs no thresholds. It has to run before the apertures are cut - once a hole
# exists, an inner face near it can see straight out and would be misread as outer.
bvh = BVHTree.FromBMesh(bm, epsilon=0.0)
inner = []
for f in bm.faces:
    if f.normal.length < 1e-9:
        continue
    origin = f.calc_center_median() + f.normal * 1e-4
    hit = bvh.ray_cast(origin, f.normal, 1e6)
    if hit[0] is not None:
        inner.append(f)
log("APERTURE double-wall: %d of %d faces face into the cavity (inner wall)" % (len(inner), len(bm.faces)))
if inner and not opts.keep_double_wall:
    bmesh.ops.delete(bm, geom=inner, context="FACES")
    bm.normal_update()
    log("APERTURE removed the inner wall; %d faces remain (single-sided shell)" % len(bm.faces))
elif inner:
    log("APERTURE keeping both walls (--keep-double-wall)")

# Re-derive the boxes from what actually survived, so the cut planes are not computed against removed
# geometry.
surv_world = [Mw @ v.co for v in bm.verts]
zs = [q.z for q in surv_world]
xs = [q.x for q in surv_world]
z_lo, z_hi = min(zs), max(zs)
x_hi = max(xs)
hem_z = z_lo + opts.hem_margin
neck_z = z_hi - opts.neck_margin
sleeve_x = x_hi - opts.sleeve_margin
log("APERTURE after wall removal: x %.4f..%.4f  z %.4f..%.4f" % (min(xs), x_hi, z_lo, z_hi))

before_faces = len(bm.faces)
doomed = []
reason = {}
for f in bm.faces:
    c = Mw @ f.calc_center_median()
    n = (Mw.to_3x3() @ f.normal)
    if n.length < 1e-9:
        continue
    n.normalize()
    tag = None
    if c.z < hem_z and (opts.hem_truncate or abs(n.z) > NORMAL_COS):
        # A scan shirt's bottom curves under instead of ending in a flat cap, so a normal test finds
        # almost nothing there (measured: 6-12 faces). Truncating on the plane alone is what actually
        # opens it, at the cost of shortening the garment to the cut height.
        tag = "hem" if opts.hem_truncate else "hem-cap"
    elif c.z > neck_z and abs(n.z) > NORMAL_COS and neck_axis is not None \
            and (Vector((c.x, c.y)) - neck_axis).length < neck_radius:
        tag = "neck-cap"
    elif abs(c.x) > sleeve_x and abs(n.x) > NORMAL_COS:
        tag = "sleeve-cap"
    if tag:
        doomed.append(f)
        reason[tag] = reason.get(tag, 0) + 1

log("APERTURE faces to delete: %d / %d  %s" % (len(doomed), before_faces, reason))

if opts.dry_run:
    bm.free()
    log("APERTURE dry-run: nothing changed")
    print("DONE_APERTURE")
    raise SystemExit(0)

bmesh.ops.delete(bm, geom=doomed, context="FACES")

# A cut plane grazing the fabric leaves degenerate SLIVERS - the collar came out with a 6-edge loop
# measuring 0.106 x 0.005 x 0.008 m, and holes_fill reported filling it on four consecutive passes while
# it survived every one, because an n-gon cannot be built across a slit that thin. Welding first collapses
# those near-coincident vertices, after which the loop is gone rather than refilled. 2 mm is well below
# any real garment spacing on a 1 m mesh.
try:
    res = bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=0.002)
    log("APERTURE welded %d near-coincident vertex/vertices to remove slivers" % len(res.get("targetmap", {})))
except Exception as exc:  # noqa: BLE001
    log("APERTURE weld skipped: %s" % exc)
bm.normal_update()

# --- Clean up: a plane cut through a scanned blob also nicks the surrounding fabric, leaving small stray
# holes that are NOT apertures. They are filled back in, and only loops at or above --keep-loop are left
# open - so "how many openings does this shirt have" becomes a number that can be asserted rather than
# eyeballed. A shirt needs exactly 4.
def boundary_loops(bmesh_obj):
    bmesh_obj.edges.ensure_lookup_table()
    open_edges = [e for e in bmesh_obj.edges if len(e.link_faces) == 1]
    seen = set()
    out = []
    for e in open_edges:
        if e.index in seen:
            continue
        stack, comp = [e], []
        seen.add(e.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for v in cur.verts:
                for nb in v.link_edges:
                    if nb.index not in seen and len(nb.link_faces) == 1:
                        seen.add(nb.index)
                        stack.append(nb)
        out.append(comp)
    return out


loops = boundary_loops(bm)


def loop_centre(comp):
    pts = [Mw @ v.co for e in comp for v in e.verts]
    return sum(pts, Vector((0, 0, 0))) / len(pts)


# Two kinds of loop are damage rather than apertures, and both get filled:
#   * anything below --keep-loop (a nick where a cut plane grazed the fabric)
#   * the INNER of a concentric pair, which is the double wall showing through an opening. Measured, the
#     hem came out as 34 and 28 edges at the same height; keeping the larger keeps the outer wall.
# Iterated, because filling one hole can expose or reshape another, and a single pass left a 6-edge
# sliver behind on the collar.
for pass_no in range(4):
    loops = boundary_loops(bm)
    if not loops:
        break
    infos = [(lp, loop_centre(lp), len(lp)) for lp in loops]
    todo = [lp for lp, c, n in infos if n < opts.keep_loop]

    used = set()
    for i, (lpi, ci, ni) in enumerate(infos):
        if i in used or ni < opts.keep_loop:
            continue
        group = [i]
        for j, (lpj, cj, nj) in enumerate(infos):
            if j <= i or j in used or nj < opts.keep_loop:
                continue
            if (ci - cj).length < opts.pair_radius:
                group.append(j)
        if len(group) > 1:
            for k in group:
                used.add(k)
            group.sort(key=lambda k: -infos[k][2])
            for k in group[1:]:
                todo.append(infos[k][0])

    if not todo:
        log("APERTURE cleanup pass %d: nothing to fill; %d loop(s) remain open" % (pass_no + 1, len(loops)))
        break
    for lp in todo:
        try:
            bmesh.ops.holes_fill(bm, edges=lp, sides=0)
        except Exception as exc:  # noqa: BLE001
            log("APERTURE   could not fill a %d-edge loop: %s" % (len(lp), exc))
    bm.normal_update()
    log("APERTURE cleanup pass %d: filled %d loop(s)" % (pass_no + 1, len(todo)))

bm.normal_update()
bm.to_mesh(obj.data)
obj.data.update()
bm.free()
log("APERTURE deleted %d faces; mesh now %d faces" % (len(doomed), len(obj.data.polygons)))

# --- report the loops that resulted, in the same terms the reference was measured in.
bm = bmesh.new()
bm.from_mesh(obj.data)
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
seen = set()
loops = []
for e in boundary:
    if e.index in seen:
        continue
    stack, comp = [e], []
    seen.add(e.index)
    while stack:
        cur = stack.pop()
        comp.append(cur)
        for v in cur.verts:
            for nb in v.link_edges:
                if nb.index not in seen and len(nb.link_faces) == 1:
                    seen.add(nb.index)
                    stack.append(nb)
    pts = [Mw @ v.co for ed in comp for v in ed.verts]
    lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
    hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
    loops.append((len(comp), (lo + hi) / 2, hi - lo))
loops.sort(key=lambda t: -t[0])
log("APERTURE --- resulting boundary loops ---")
for n, centre, size in loops:
    log("APERTURE   edges=%-4d centre=(%+.3f, %+.3f, %+.3f)  size=(%.3f, %.3f, %.3f)"
        % (n, centre.x, centre.y, centre.z, size.x, size.y, size.z))
log("APERTURE total loops=%d  (a shirt needs 4: hem, neck, and one per arm)" % len(loops))
bm.free()

bpy.ops.wm.save_mainfile()
log("APERTURE SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_APERTURE")
