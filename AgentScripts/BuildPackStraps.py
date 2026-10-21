"""Cut a rucksack's authored straps off and build real shoulder straps that go over the shoulders.

Why a script and not a parameter: the authored straps are geometry, not a transform. Measured on this pack
they are three islands (141 + 141 + 111 vertices) - two padded strap runs joined by a yoke - lying flat
AGAINST THE PACK'S BACK PANEL and pointing up, so nothing in the whole 2,524-vertex pack crosses the body's
back plane at all (0 vertices in front of it). No amount of moving the pack puts them over a shoulder.

What it does:
  1. deletes the named strap islands, keeping every other island (pockets, MOLLE, buckles);
  2. builds one padded ribbon per side, swept along a path that starts on the pack's back panel, rises over
     the trapezius, comes down the front of the chest and returns under the arm to the pack's lower side;
  3. weights the BAG rigidly to one spine bone and the straps by transfer from the body underneath them, so
     a strap follows the shoulder rather than the pack.

The input file is never modified.

  blender --background <file.blend> --python AgentScripts/BuildPackStraps.py -- \
      --body UMA_Human_Male --object Backpack_M --cut 1,2,3 --out <new.blend> --report <txt>
"""

import argparse
import json
import math
import sys

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq                     # noqa: E402 - path first

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--object", default="Backpack_M")
p.add_argument("--cut", default="1,2,3", help="island indices to delete (sorted by vertex count, largest first)")
p.add_argument("--out", required=True)
p.add_argument("--report", required=True)
p.add_argument("--spine-bone", default="Spine1")
p.add_argument("--width", type=float, default=0.052, help="strap width on the shoulder, metres")
p.add_argument("--width-end", type=float, default=0.040, help="strap width at its ends, metres")
p.add_argument("--thick", type=float, default=0.014, help="strap thickness, metres")
p.add_argument("--standoff", type=float, default=0.010, help="metres the strap stands off the body")
p.add_argument("--samples", type=int, default=46)
p.add_argument("--shift", default="0,0,0",
               help="world metres to move the whole pack by before anything else. A pack that floats a hand's "
                    "width off the back forces every strap to bridge that gap; the male's was moved 26.5 cm "
                    "forward onto the back by hand, and this is how the other body gets the same relationship")
p.add_argument("--back-overlap", type=float, default=0.0,
               help="metres the bag's front face should sit IN FRONT OF the body's back plane, i.e. how far it "
                    "presses into the back. Overrides --shift when non-zero. Measured on the male after his move: "
                    "0.0455 m")
p.add_argument("--json", default=None)
opts = p.parse_args(args)

eq.REPORT = opts.report
eq.log("=" * 92)
eq.log("BUILD PACK STRAPS   object=%s body=%s" % (opts.object, opts.body))
eq.log("file: %s" % bpy.data.filepath)
eq.log("=" * 92)

body = bpy.data.objects[opts.body]
obj = bpy.data.objects[opts.object]
if body is None or obj is None:
    raise SystemExit("missing body or object")
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None


def bone_head(name):
    b = rig.data.bones.get(name) if rig is not None else None
    return rig.matrix_world @ b.head_local if b else None


mw = body.matrix_world
body_pts = [mw @ v.co for v in body.data.vertices]
body_polys = [tuple(ply.vertices) for ply in body.data.polygons]
body_bvh = BVHTree.FromPolygons(body_pts, body_polys, all_triangles=False)
back_y = max(q.y for q in body_pts)
eq.log("body back plane y = %.4f, %d verts" % (back_y, len(body_pts)))

ow = obj.matrix_world
ocomps = eq.islands(obj.data)
ow_pts = [ow @ v.co for v in obj.data.vertices]
cut = {int(v) for v in opts.cut.split(",") if v.strip()}
eq.log("pack: %d islands, %d verts; cutting %s" % (len(ocomps), len(ow_pts), sorted(cut)))

# Seat the pack on the back, if asked, BEFORE anything is measured: the anchors, the strap ends and the
# bridging distance are all read off the bag's own bounds.
shift = Vector([float(v) for v in opts.shift.split(",")])
if opts.back_overlap:
    _body_island = max((comp for gi, comp in enumerate(ocomps) if gi not in cut), key=len)
    _front = min(ow_pts[i].y for i in _body_island)
    shift = Vector((0.0, (back_y - opts.back_overlap) - _front, 0.0))
    eq.log("bag front y %.4f, body back plane %.4f -> shifting %+.4f m in Y for a %.4f m overlap"
           % (_front, back_y, shift.y, opts.back_overlap))
if shift.length > 1e-9:
    ow_pts = [q + shift for q in ow_pts]
    eq.log("pack shifted by (%+.4f, %+.4f, %+.4f) m" % (shift.x, shift.y, shift.z))
for gi in sorted(cut):
    if gi < len(ocomps):
        cp = [ow_pts[i] for i in ocomps[gi]]
        eq.log("   island %d: %d verts, z %.3f..%.3f, y %.3f..%.3f"
               % (gi, len(ocomps[gi]), min(q.z for q in cp), max(q.z for q in cp),
                  min(q.y for q in cp), max(q.y for q in cp)))

# ------------------------------------------------------------------ where the straps have to go
# The two ends are DERIVED from the bag's own measured bounds, not hard-coded. They were hard-coded once,
# the pack was then moved 26.5 cm forward onto the back, and the straps would have started in mid air
# behind it. Everything between the ends is body-relative, because the shoulder and the chest did not move.
bag_pts = [ow_pts[i] for gi, comp in enumerate(ocomps) if gi not in cut for i in comp]
# The MAIN BAG island, not every kept vertex. The pack carries small pads and tabs on its back panel, and
# after the pack was moved forward 26.5 cm those sat 18 cm inside the torso - so a bbox over all kept
# geometry put both strap anchors in the middle of the chest and the whole strap then simply snapped flat
# onto the body.
_body_island = max((comp for gi, comp in enumerate(ocomps) if gi not in cut), key=len)
bag_pts = [ow_pts[i] for i in _body_island]
bag_lo = Vector((min(q.x for q in bag_pts), min(q.y for q in bag_pts), min(q.z for q in bag_pts)))
bag_hi = Vector((max(q.x for q in bag_pts), max(q.y for q in bag_pts), max(q.z for q in bag_pts)))
bag_cx = 0.5 * (bag_lo.x + bag_hi.x)
bag_half_w = 0.5 * (bag_hi.x - bag_lo.x)
eq.log("main bag island: %d verts, bounds x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
       % (len(_body_island), bag_lo.x, bag_hi.x, bag_lo.y, bag_hi.y, bag_lo.z, bag_hi.z))

# C over the trapezius, D the front of the shoulder, E the upper chest, F the mid chest, G below the chest,
# H the side of the ribcage, J the back of the ribs under the arm - as OFFSETS FROM THE SHOULDER JOINT,
# so the same builder routes a strap on a body it has never seen. The numbers are the male's own solution
# minus his `LeftArm` head (0.1907, 0.0070, 1.5869); they are body-relative because the body's size and
# where it stands are not.
BODY_OFFSETS = [
    Vector((-0.1007, 0.0130, 0.1131)),   # C over the trapezius
    Vector((-0.0907, -0.0970, 0.0531)),  # D the front of the shoulder
    Vector((-0.0987, -0.1870, -0.0669)),  # E the upper chest
    Vector((-0.1087, -0.1870, -0.2169)),  # F the mid chest
    Vector((-0.0787, -0.1570, -0.3319)),  # G below the chest
    Vector((-0.0207, -0.0870, -0.3719)),  # H the side of the ribcage
    Vector((-0.0107, 0.0530, -0.3869)),   # J the back of the ribs, under the arm
]
body_cx = 0.5 * (min(q.x for q in body_pts) + max(q.x for q in body_pts))


def body_path(sign):
    """The strap's mid-section on either side: the +X solve, mirrored about THIS body's own centre."""
    arm = bone_head("LeftArm")
    if arm is None:
        raise SystemExit("no LeftArm bone on the rig - the strap path cannot be placed")
    left = [arm + off for off in BODY_OFFSETS]
    if sign > 0:
        return left
    return [Vector((2.0 * body_cx - p.x, p.y, p.z)) for p in left]


def anchors_for(sign):
    """The two strap ends: the bag's own top-front edge and its lower side."""
    top = Vector((bag_cx + sign * 0.45 * bag_half_w, bag_lo.y + 0.020, bag_hi.z - 0.065))
    low = Vector((bag_cx + sign * 0.88 * bag_half_w, bag_lo.y + 0.055, bag_lo.z + 0.060))
    return top, low


def catmull(points, samples):
    """Catmull-Rom through every control point, `samples` points out."""
    pts = [points[0]] + list(points) + [points[-1]]
    out = []
    segs = len(pts) - 3
    for s in range(samples):
        u = s / (samples - 1.0) * segs
        i = min(int(u), segs - 1)
        t = u - i
        p0, p1, p2, p3 = pts[i], pts[i + 1], pts[i + 2], pts[i + 3]
        t2, t3 = t * t, t * t * t
        out.append(0.5 * ((2 * p1) + (-p0 + p2) * t
                          + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2
                          + (-p0 + 3 * p1 - 3 * p2 + p3) * t3))
    return out


def mirror(v):
    return Vector((-v.x, v.y, v.z))


def snap_to_body(raw, bvh, standoff, anchor=7):
    """Pull the path onto the body's surface, except at its two ends which stay on the pack.

    `clear_penetration` alone only ever pushes a point OUT, so a spline that bulges away from the chest
    stays bulged - measured, the first version of these straps floated 2-3 cm off the sternum and made a
    loop at the hip. Every sample is projected onto the nearest body surface and lifted `standoff` along the
    normal, then blended back to the raw point over `anchor` samples at each end so the strap can leave the
    body for the pack.
    """
    n = len(raw)
    surf = []
    norms = []
    for p in raw:
        loc, nor, _i, dist = bvh.find_nearest(p, 0.45)
        if loc is None or nor is None or dist > 0.40:
            surf.append(None)
            norms.append(None)
        else:
            surf.append(Vector(loc) + Vector(nor) * standoff)
            norms.append(Vector(nor))
    # samples with no usable projection inherit the nearest valid normal, so the frame never jumps
    last = None
    for i in range(n):
        if norms[i] is None and last is not None:
            norms[i] = last[1]
            surf[i] = raw[i] if surf[i] is None else surf[i]
        elif norms[i] is not None:
            last = (i, norms[i])
    out = []
    for i, p in enumerate(raw):
        w = 1.0
        if i < anchor:
            w = i / float(anchor)
        elif i >= n - anchor:
            w = (n - 1 - i) / float(anchor)
        if surf[i] is None:
            out.append(p)
        else:
            out.append(p * (1.0 - w) + surf[i] * w)
    # smooth, endpoints pinned: a projected path follows the body's own facets and would read as kinks
    for _ in range(4):
        nxt = list(out)
        for i in range(2, n - 2):
            nxt[i] = out[i] * 0.4 + (out[i - 1] + out[i + 1]) * 0.3
        out = nxt
    return out, [q for q in norms if q is not None]


straps = {}
for side, sign in (("L", +1.0), ("R", -1.0)):
    top, low = anchors_for(sign)
    ctrl = [top] + body_path(sign) + [low]
    eq.log("strap %s anchors: bag top (%+.3f, %+.3f, %+.3f), bag low (%+.3f, %+.3f, %+.3f)"
           % (side, top.x, top.y, top.z, low.x, low.y, low.z))
    raw = catmull(ctrl, opts.samples)
    path, valid_norms = snap_to_body(raw, body_bvh, opts.standoff)
    gaps = []
    for p in path:
        loc, nor, _i, dist = body_bvh.find_nearest(p, 0.60)
        gaps.append(dist if loc is not None else 9.9)
    gaps.sort()
    # the ribbon's frame comes from the body's normal, SMOOTHED along the path: the raw per-sample nearest
    # normal follows the body's own facets and the ribbon would twist with them
    normals = []
    for p in path:
        loc, nor, _i, _d = body_bvh.find_nearest(p, 0.60)
        normals.append(Vector(nor) if nor is not None else Vector((0.0, -1.0, 0.0)))
    for _ in range(3):
        nxt = list(normals)
        for i in range(1, len(normals) - 1):
            nxt[i] = (normals[i] * 0.5 + (normals[i - 1] + normals[i + 1]) * 0.25)
        normals = [v.normalized() if v.length > 1e-9 else v for v in nxt]
    straps[side] = (path, normals)
    eq.log("strap %s: %d samples over %.3f m of control points; gap to the body median %.4f, p95 %.4f m"
           % (side, len(path),
              sum((ctrl[i + 1] - ctrl[i]).length for i in range(len(ctrl) - 1)),
              gaps[len(gaps) // 2], gaps[int(len(gaps) * 0.95)]))
    eq.log("   from (%+.3f, %+.3f, %+.3f) to (%+.3f, %+.3f, %+.3f)"
           % (path[0].x, path[0].y, path[0].z, path[-1].x, path[-1].y, path[-1].z))

# ------------------------------------------------------------------ new mesh: pack minus the straps, plus ribbons
me = obj.data
del_verts = set()
for gi in cut:
    if gi < len(ocomps):
        del_verts |= set(ocomps[gi])
keep_verts = [i for i in range(len(me.vertices)) if i not in del_verts]
remap = {old: new for new, old in enumerate(keep_verts)}
new_co = [(ow.inverted() @ ow_pts[i]) for i in keep_verts]
new_faces = []
new_uvs = []
uv_layer = me.uv_layers.active
for ply in me.polygons:
    loop = list(ply.vertices)
    if any(v in del_verts for v in loop):
        continue
    new_faces.append(tuple(remap[v] for v in loop))
    if uv_layer is not None:
        for li in range(ply.loop_start, ply.loop_start + ply.loop_total):
            uv = uv_layer.data[li].uv
            new_uvs.append((uv.x, uv.y))
    else:
        new_uvs.extend([(0.0, 0.0)] * len(loop))
pack_verts = len(new_co)
eq.log("pack kept: %d verts, %d faces" % (len(new_co), len(new_faces)))

strap_verts = []
strap_faces = []
strap_v_uv = []
for side, (path, path_normals) in straps.items():
    base = len(new_co) + len(strap_verts)
    rings = []
    n = len(path)
    # PARALLEL TRANSPORT the ribbon's frame along the path instead of taking a fresh body normal at every
    # sample. A fresh normal is right on the chest and catastrophic at the turn under the arm, where the
    # tangent swings through 90 degrees while the normal does not: consecutive quads then rotate against
    # each other and the ribbon fanned out into a paddle.
    tangents = []
    for i in range(n):
        if i == 0:
            t = path[1] - path[0]
        elif i == n - 1:
            t = path[-1] - path[-2]
        else:
            t = path[i + 1] - path[i - 1]
        tangents.append(t.normalized())
    nrm = Vector(path_normals[0])
    nrm = (nrm - tangents[0] * nrm.dot(tangents[0]))
    if nrm.length < 1e-6:
        nrm = Vector((0.0, 0.0, 1.0)) if abs(tangents[0].z) < 0.9 else Vector((0.0, -1.0, 0.0))
    nrm.normalize()
    frames = [nrm]
    for i in range(1, n):
        prev_t, cur_t = tangents[i - 1], tangents[i]
        axis = prev_t.cross(cur_t)
        if axis.length > 1e-8:
            angle = math.atan2(axis.length, prev_t.dot(cur_t))
            nrm = nrm.copy()
            nrm.rotate(Matrix.Rotation(angle, 3, axis.normalized()))
        nrm = (nrm - cur_t * nrm.dot(cur_t))
        if nrm.length < 1e-6:
            nrm = Vector((0.0, 0.0, 1.0)) if abs(cur_t.z) < 0.9 else Vector((0.0, -1.0, 0.0))
        nrm.normalize()
        frames.append(nrm.copy())
    for i, p in enumerate(path):
        t = tangents[i]
        nrm = frames[i]
        across = t.cross(nrm).normalized()
        # a webbing strap is one width along its whole length; only the last few centimetres neck down
        f = i / (n - 1.0)
        ease = min(1.0, min(f, 1.0 - f) / 0.10)
        w = opts.width_end + (opts.width - opts.width_end) * (ease * ease * (3.0 - 2.0 * ease))
        half_w, half_t = 0.5 * w, 0.5 * opts.thick
        rings.append([p + across * half_w + nrm * half_t,
                      p + across * half_w - nrm * half_t,
                      p - across * half_w - nrm * half_t,
                      p - across * half_w + nrm * half_t])
    for i, ring in enumerate(rings):
        for j, q in enumerate(ring):
            strap_verts.append(ow.inverted() @ q)
            strap_v_uv.append((j / 3.0, i / float(max(1, n - 1))))
    for i in range(len(rings) - 1):
        a = base + i * 4
        b = base + (i + 1) * 4
        for k in range(4):
            k2 = (k + 1) % 4
            strap_faces.append((a + k, a + k2, b + k2, b + k))
    a = base + (len(rings) - 1) * 4
    strap_faces.append((a + 3, a + 2, a + 1, a + 0))
    strap_faces.append((base + 0, base + 1, base + 2, base + 3))
    eq.log("strap %s: %d rings -> %d verts, %d faces"
           % (side, len(rings), len(rings) * 4, (len(rings) - 1) * 4 + 2))

all_co = new_co + strap_verts
all_faces = new_faces + strap_faces

mesh = bpy.data.meshes.new(me.name + "_strapped")
mesh.from_pydata([tuple(c) for c in all_co], [], [tuple(f) for f in all_faces])
for m in me.materials:
    mesh.materials.append(m)
mesh.update()
if uv_layer is not None:
    layer = mesh.uv_layers.new(name=uv_layer.name)
    li = 0
    for f in range(len(all_faces)):
        for k in range(len(all_faces[f])):
            v = all_faces[f][k]
            if li < len(new_uvs):
                layer.data[li].uv = new_uvs[li]          # the pack's own UVs, face for face
            else:
                layer.data[li].uv = strap_v_uv[v - pack_verts]
            li += 1
old = obj.data
obj.data = mesh
if old.users == 0:
    bpy.data.meshes.remove(old)
obj.data.update()
eq.log("new mesh: %d verts, %d faces (%d pack + %d strap)"
       % (len(mesh.vertices), len(mesh.polygons), pack_verts, len(strap_verts)))

# ------------------------------------------------------------------ weights
if opts.spine_bone not in {b.name for b in rig.data.bones}:
    raise SystemExit("bone %r missing on %r" % (opts.spine_bone, rig.name))
for vg in list(obj.vertex_groups):
    obj.vertex_groups.remove(vg)
spine = obj.vertex_groups.new(name=opts.spine_bone)
spine.add(list(range(pack_verts)), 1.0, "REPLACE")
eq.log("bag: %d vertices bound rigidly to %s" % (pack_verts, opts.spine_bone))

bvh_data = eq.body_bvh(body)
strap_world = [ow @ mesh.vertices[i].co for i in range(pack_verts, len(mesh.vertices))]
blends, unmatched = eq.transfer_weights(strap_world, bvh_data, 4)
name_by_index = {vg.index: vg.name for vg in body.vertex_groups}
created = {}
for k, blend in enumerate(blends):
    vi = pack_verts + k
    for gi, w in blend.items():
        gname = name_by_index.get(gi)
        if gname is None:
            continue
        vg = created.get(gname)
        if vg is None:
            vg = obj.vertex_groups.new(name=gname)
            created[gname] = vg
        vg.add([vi], w, "REPLACE")
eq.log("straps: %d vertices weighted from %d body groups (%d unmatched)"
       % (len(strap_world) - unmatched, len(created), unmatched))

bpy.ops.wm.save_as_mainfile(filepath=opts.out, compress=True)
eq.log("SAVED %s" % opts.out)
summary = {"pack_verts": pack_verts, "strap_verts": len(strap_verts),
           "strap_faces": len(strap_faces), "spine_bone": opts.spine_bone,
           "cut_islands": sorted(cut)}
eq.log("SUMMARY " + json.dumps(summary))
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(summary, fh, indent=1)

