"""Author a NEW SWAT boot mesh around the measured foot, carrying the ORIGINAL boot's UV layout.

WHY NOT KEEP RESHAPING THE SOURCE. The source boot's sole is 0.953 x 0.303 m (aspect 3.14) against a
0.319 x 0.150 m foot (aspect 2.13), and it has a deep crease behind the heel whose wall passes behind
the body's heel. Both are properties of that mesh: scaling it uniformly leaves a 0.53 m sole, squeezing
it to the foot shears the toe box, and closing the crease needs a 26 mm push. A mesh authored around
THIS foot needs no fitting pass at all.

UVs ARE COPIED BY REGION, NOT BY NEAREST SURFACE. Nearest-surface projection put the original's shaft
chevron on the instep, because a shorter boot's instep is closest to the original's shaft base. Instead
both meshes are projected into the FOOT's own frame (along, across, z) and matched there, so toe maps to
toe, instep to instep, sole to sole and shaft to shaft whatever the proportions are. Every loop of the
new mesh therefore lands in the same texture region as the detail it represents, which is what a
retexture needs.

WEIGHTS ARE THE BODY'S OWN: each new vertex takes the inverse-distance blend of the body weights under
it, so the boot rides the same bones as the leg it wraps.

  blender --background clothes-fit/build68.blend --python AgentScripts/build_boot_from_original.py -- \
      --out clothes-fit/boot-mesh [--tag M] [--clear 0.008] [--sole 0.026]

Writes <out>/boot-v1-<tag>.blend and prints the enclosure, UV and weight checks it measured.
"""

import argparse
import math
import os
import sys
import time

import bmesh
import bpy
from mathutils import Vector
from mathutils import kdtree
from mathutils.bvhtree import BVHTree
from mathutils.geometry import barycentric_transform

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--out", required=True)
p.add_argument("--tag", default="M", choices=["M", "F"])
p.add_argument("--clear", type=float, default=0.008, help="upper stands this far outside the foot")
p.add_argument("--toe-clear", type=float, default=0.010, help="extra height above the toes")
p.add_argument("--sole", type=float, default=0.026, help="sole thickness under the upper")
p.add_argument("--welt", type=float, default=0.004, help="sole stands this far proud of the upper")
p.add_argument("--sole-sink", type=float, default=0.006, help="sole underside sits this far below the foot")
p.add_argument("--sole-round", type=float, default=0.18, help="sole rim bevel as a fraction of its thickness")
p.add_argument("--upper-tuck", type=float, default=0.010, help="upper's rim sits this far inside the sole")
p.add_argument("--lip", type=float, default=0.0015, help="sole stands this far proud of the upper's wall")
p.add_argument("--heel-back", type=float, default=0.024, help="sole behind the foot's heel")
p.add_argument("--toe-front", type=float, default=0.034, help="sole past the toes")
p.add_argument("--shaft-top", type=float, default=0.300, help="world z of the boot's collar")
p.add_argument("--shaft-clear", type=float, default=0.012)
p.add_argument("--stations", type=int, default=44)
p.add_argument("--ring", type=int, default=28)
p.add_argument("--shaft-rings", type=int, default=9)
opts = p.parse_args(args)

BODY_OF = {"M": "UMA_Human_Male", "F": "UMA_Human_Female"}
BOOT_OF = {"M": "Swat Boots_M", "F": "Swat Boots_F"}
SUFFIX = {"M": "_M", "F": "_F"}
body = bpy.data.objects[BODY_OF[opts.tag]]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
orig_boot = bpy.data.objects[BOOT_OF[opts.tag]]
L = eq.measure_body(body, rig)
body_pts = eq.evaluated_world_points(body)


# ------------------------------------------------------------------ geometry primitives
def section(w, z_bot, z_top, m, n=2.4, flat=0.45, taper=0.16, floor=0.10, taper_from=0.045):
    """One boot cross-section: rounded and flat-bottomed, its lowest point EXACTLY at z_bot.

    The bottom is squashed by `flat` so a boot does not read as a pipe, and that is exactly why the
    section has to be renormalised: leaving the squashed minimum above z_bot floated the whole upper
    10.5 mm above the sole, and the render showed the sole as a detached plank with the foot visible
    between them. `floor` keeps a little width at the top so the section is a rounded box, not a lens.

    The wall taper starts ABOVE the foot's widest zone (`taper_from`), not at the sole: tapering from
    the bottom pulled the wall inside the foot's widest point by 6.3 mm, which is a foot vertex outside
    the boot right at the metatarsals.
    """
    h = max(z_top - z_bot, 0.006)
    raw = []
    for k in range(m):
        th = 2.0 * math.pi * k / m
        c, s = math.cos(th), math.sin(th)
        x = w * math.copysign(abs(c) ** (2.0 / n), c)
        y = 0.5 * h * math.copysign(abs(s) ** (2.0 / n), s)
        if y < 0.0:
            y *= flat
        raw.append((x, y))
    y_lo = min(y for _x, y in raw)
    y_hi = max(y for _x, y in raw)
    span = max(y_hi - y_lo, 1e-6)
    out = []
    for x, y in raw:
        z = z_bot + (y - y_lo) * h / span
        x *= max(floor, 1.0 - taper * max(0.0, z - z_bot - taper_from) / max(h, 1e-6))
        out.append((x, z))
    return out


def slab_section(w, z_bot, z_top, m, round_frac=0.18):
    """A SOLE cross-section: flat bottom, flat top, vertical walls, rounded only at the two rims.

    The upper's superellipse is the wrong shape for a sole, because it is a LENS - zero width at z_top
    as well as at z_bot. At z_top the foot is still the widest thing there, so the foot showed through
    the narrowing sole as a pink strip along the sole/upper junction (visible in the worn render, and
    the 80 ray-parity "outside" points at z ~ 0.000 were the same defect at the underside). This is the
    Minkowski sum of a rectangle and a disc, so the wall is vertical for the whole face and only the
    rims are beveled.
    """
    hh = 0.5 * max(z_top - z_bot, 0.002)
    cz = z_bot + hh
    r = max(0.0006, min(w, hh) * round_frac)
    aw, ah = max(w - r, 1e-4), max(hh - r, 1e-4)
    out = []
    for k in range(m):
        th = 2.0 * math.pi * k / m
        dx, dy = math.cos(th), math.sin(th)
        lo, hi = 0.0, math.hypot(aw, ah) + r
        for _ in range(40):  # bisect along the ray onto the Minkowski boundary
            mid = 0.5 * (lo + hi)
            px, py = abs(mid * dx) - aw, abs(mid * dy) - ah
            if math.hypot(max(px, 0.0), max(py, 0.0)) < r:
                lo = mid
            else:
                hi = mid
        t = 0.5 * (lo + hi)
        out.append((t * dx, cz + t * dy))
    return out


def loft(rings, cap_start=True, cap_end=True):
    """Quads between consecutive rings, optional fans on the two ends. Rings are equal length."""
    verts, faces = [], []
    m = len(rings[0])
    for ring in rings:
        verts.extend(ring)
    for i in range(len(rings) - 1):
        a, b = i * m, (i + 1) * m
        for k in range(m):
            kn = (k + 1) % m
            faces.append((a + k, a + kn, b + kn, b + k))
    if cap_start:
        c = len(verts)
        verts.append(tuple(sum(v[j] for v in rings[0]) / float(m) for j in range(3)))
        for k in range(m):
            faces.append((c, (k + 1) % m, k))
    if cap_end:
        base = (len(rings) - 1) * m
        c = len(verts)
        verts.append(tuple(sum(v[j] for v in rings[-1]) / float(m) for j in range(3)))
        for k in range(m):
            faces.append((c, base + k, base + (k + 1) % m))
    return verts, faces


def smooth(values, passes=3):
    out = list(values)
    for _ in range(passes):
        nxt = list(out)
        for i in range(1, len(out) - 1):
            nxt[i] = 0.25 * out[i - 1] + 0.5 * out[i] + 0.25 * out[i + 1]
        out = nxt
    return out


def build_side(tag):
    foot = L["foot"][tag]
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    fwd, acr = foot["forward"], foot["across"]
    rel = [(q - ankle) for q in foot["points"]]
    along = [r.dot(fwd) for r in rel]
    wide = [r.dot(acr) for r in rel]
    hi = [q.z for q in foot["points"]]
    a0, a1 = foot["along"]
    s0, s1 = a0 - opts.heel_back, a1 + opts.toe_front
    n = max(opts.stations, 8)
    ss = [s0 + (s1 - s0) * i / (n - 1) for i in range(n)]

    half, top = [0.0] * n, [0.0] * n
    for i, s in enumerate(ss):
        for a, w, z in zip(along, wide, hi):
            # A WIDER BAND THAN THE STATION SPACING. At 26 mm the metatarsals fell between stations,
            # so the widest part of the foot was under-measured and 56 foot vertices sat 6.3 mm outside
            # the boot - the fit floor has to be the foot's true outline, not the sampled one.
            if abs(a - s) <= 0.036:
                half[i] = max(half[i], abs(w))
                top[i] = max(top[i], z)
    inside = [i for i in range(n) if half[i] > 0.0]
    if not inside:
        raise SystemExit("no foot samples near the boot stations")
    for i in range(n):
        nearest = min(inside, key=lambda k: abs(ss[k] - ss[i]))
        if i not in inside:
            half[i], top[i] = half[nearest], top[nearest]
    # SMOOTHING MUST NOT EAT THE CLEARANCE: the smoothed curve is the SHAPE, the measured value is the
    # FIT floor. Pure smoothing left 257 foot vertices outside the boot (worst 60.5 mm).
    half = [max(a, b) for a, b in zip(smooth(half), half)]
    top = [max(a, b) for a, b in zip(smooth(top), top)]

    # The plan rounds off over the heel/toe overhang with a quarter ellipse, applied to the WIDTH and to
    # the height above the sole together, so the upper and the sole end at the same place. Tapering them
    # separately made the sole a plank sticking out past a pinched upper.
    def end_factor(s):
        if s < a0:
            t = min(1.0, (a0 - s) / max(opts.heel_back, 1e-6))
        elif s > a1:
            t = min(1.0, (s - a1) / max(opts.toe_front, 1e-6))
        else:
            return 1.0
        return max(0.12, math.sqrt(max(0.0, 1.0 - t * t)))

    # THE SOLE IS MEASURED FROM THE FOOT'S OWN LOWEST POINT, not from world z=0. The female sits 5.8 mm
    # lower than the male, and a sole pinned to z=0 left her 2 foot vertices 0.3 mm through its
    # underside - a pink fleck at the arch, and a thickness that differed by 5.8 mm between the races.
    fz = min(q.z for q in foot["points"])
    z_sole = fz + opts.sole
    z_bot = fz - opts.sole_sink
    abase = Vector((ankle.x, ankle.y, 0.0))
    up_rings, sole_rings = [], []
    for i, s in enumerate(ss):
        f = end_factor(s)
        # TOE BOX HEIGHT: the body's own toe is only 25-30 mm tall, so following it gives a slipper.
        # A boot's toe box is ~55 mm at the ball and still ~35 mm at the tip, which is also where the
        # lace pattern needs room to sit. The HEIGHT closes over the last 14 mm only - scaling it by the
        # width's end rounding collapsed a 55 mm toe box to 6.6 mm and left the sole's top face showing
        # as a shelf in front of the upper.
        tip = min(1.0, max(0.0, (s - (s1 - 0.014)) / 0.014))
        h_f = max(0.18, math.sqrt(max(0.0, 1.0 - tip * tip)))
        min_h = 0.055 - 0.020 * min(1.0, max(0.0, (s - (a1 - 0.055)) / 0.055))
        # THE SOLE THINS OVER THE OVERHANG, and `f` is 1.0 everywhere under the foot, so this never
        # takes thickness away where the fit needs it. A slab held at full thickness to its last
        # station can only end in a 32 mm blade, and its flat top face is then exposed as a shelf in
        # front of the toe - which is exactly the platform look the first slab render had. Thinning it
        # lets the sole end in a nose instead.
        h_sole = max(0.010, (z_sole - z_bot) * max(0.22, f))
        z_top = z_bot + h_sole
        tuck = min(opts.upper_tuck, 0.55 * h_sole)
        # the welt closes 8 mm BEFORE the upper's toe cap, or its plan runs past the cap and
        # shows as a thin shelf of sole in front of the boot.
        t_toe = min(1.0, max(0.0, (s - (s1 - 0.008)) / 0.008))
        t_heel = min(1.0, max(0.0, ((s0 + 0.008) - s) / 0.008))
        close = max(0.30, math.sqrt(max(0.0, 1.0 - t_toe * t_toe)),
                    math.sqrt(max(0.0, 1.0 - t_heel * t_heel)))
        w_so = (half[i] + opts.clear + opts.welt) * f * close
        # THE UPPER'S WALL MEETS THE SOLE'S EDGE. Standing the upper 4 mm inside the sole's plan left a
        # flat welt annulus all the way round - the sole's top face held up to the light - and because
        # the upper's section narrows as it rises, that annulus was widest exactly where the boot is
        # seen most, so the sole read as a skirt under a pinched boot. `lip` is the only welt left.
        w_up = max(0.002, w_so - opts.lip)
        # ANKLE WAIST: above the instep a boot narrows towards the collar. Without it the upper is as
        # wide at mid-height as at the sole, which is what made the first pass read as a rubber boot.
        # n=6.0 makes the walls hold their width down to the sole instead of pinching in: with the
        # 2.4 superellipse the section was only 56% of its half-width at z=0.030, which is exactly
        # where the foot is widest, so 56 foot vertices sat 7 mm outside the boot.
        # THE UPPER'S RIM SITS INSIDE THE SOLE, not on top of it. Its cross-section is a lens at its own
        # bottom too, so meeting the sole exactly at its top left a V-groove whose inner wall was the
        # foot - the pink strip. `tuck` below the sole's top puts that V inside the slab, and the upper
        # is at ~full width again by the time it emerges.
        h_up = max(top[i] + opts.toe_clear - (z_top - tuck), min_h + tuck) * h_f
        up_rings.append([abase + fwd * s + acr * x + Vector((0.0, 0.0, z))
                         for x, z in section(w_up, z_top - tuck, z_top - tuck + h_up, opts.ring,
                                             n=6.0, taper=0.55, taper_from=0.055, floor=0.55)])
        sole_rings.append([abase + fwd * s + acr * x + Vector((0.0, 0.0, z))
                           for x, z in slab_section(w_so, z_bot, z_top, opts.ring,
                                                    opts.sole_round)])
    return fwd, acr, ankle, ss, up_rings, sole_rings


def shaft_rings(ankle):
    """A tube around the shin: measured centre and radius per height band, so it follows the lean."""
    nb = max(opts.shaft_rings, 3)
    z0 = opts.sole + 0.030
    rings = []
    for i in range(nb):
        z = z0 + (opts.shaft_top - z0) * i / (nb - 1)
        band = [q for q in body_pts if abs(q.z - z) < 0.020 and (q - ankle).length < 0.17]
        if len(band) < 8:
            band = [q for q in body_pts if abs(q.z - z) < 0.035 and (q - ankle).length < 0.20]
        if not band:
            continue
        c = Vector((sum(q.x for q in band) / len(band), sum(q.y for q in band) / len(band), z))
        # SHAFT RADIUS HUGS THE CALF AND TAPERS TOWARDS THE COLLAR. Measured + 12 mm all the way up
        # ballooned the calf band into a bucket; the collar should be a touch narrower than the widest
        # part of the calf, which is also what stops the trouser hem sitting on a shelf.
        taper = 1.0 - 0.10 * min(1.0, max(0.0, (z - 0.165) / max(opts.shaft_top - 0.165, 1e-6)))
        rad = max(max(math.hypot(q.x - c.x, q.y - c.y) for q in band) + opts.shaft_clear, 0.035) * taper
        rings.append([(c.x + rad * math.cos(2.0 * math.pi * k / opts.ring),
                       c.y + rad * math.sin(2.0 * math.pi * k / opts.ring), z)
                      for k in range(opts.ring)])
    if rings:
        top = rings[-1]
        c = Vector((sum(v[0] for v in top) / len(top), sum(v[1] for v in top) / len(top), top[0][2]))
        inner = []
        for v in top:
            q = Vector(v)
            inner.append(tuple(c + (q - c) * 0.80 - Vector((0.0, 0.0, 0.014))))
        rings.append(inner)
    return rings


# ------------------------------------------------------------------ UVs copied by REGION
def boot_param(q, foot, ankle):
    """Where a point sits on the boot, in the foot's own frame and normalised."""
    rel = q - ankle
    along = rel.dot(foot["forward"]) / max(foot["sole_along"], 1e-6)
    across = rel.dot(foot["across"]) / max(foot["sole_across"], 1e-6)
    height = q.z / 0.30
    return (along, across, height)


def uv_source(foot, ankle):
    """KD-tree of the original boot's vertices in FOOT-frame parameter space, with their loop UVs."""
    me = orig_boot.data
    uv = me.uv_layers.active
    if uv is None:
        raise SystemExit("the original boot has no UV layer to copy")
    mw = orig_boot.matrix_world
    world = [mw @ v.co for v in me.vertices]
    params = [boot_param(q, foot, ankle) for q in world]
    tree = kdtree.KDTree(len(world))
    for i, prm in enumerate(params):
        tree.insert(prm, i)
    tree.balance()
    loops_of = [[] for _ in world]
    for poly in me.polygons:
        n = poly.normal
        for li in poly.loop_indices:
            vi = me.loops[li].vertex_index
            loops_of[vi].append((Vector((n.x, n.y, n.z)), uv.data[li].uv.copy()))
    return tree, loops_of


def nearest_param_uv(tree, loops_of, prm, normal):
    _co, index, _dist = tree.find(prm)
    options = loops_of[index] if index is not None else []
    if not options:
        return (0.0, 0.0), 9.9
    best = max(options, key=lambda o: o[0].dot(normal))
    return (best[1].x, best[1].y), 0.0


# ------------------------------------------------------------------ build
print("BUILD boot from original: body %s, original %s, tag %s"
      % (body.name, orig_boot.name, opts.tag))
mw = orig_boot.matrix_world.copy()
mw_inv = mw.inverted()

all_verts, all_faces, vert_side = [], [], []
islands = []
for tag in ("L", "R"):
    if tag not in L.get("foot", {}):
        continue
    fwd, acr, ankle, ss, up_rings, sole_rings = build_side(tag)
    srings = shaft_rings(ankle)
    for rings, name in ((up_rings, "upper"), (sole_rings, "sole"), (srings, "shaft")):
        if not rings:
            continue
        v, f = loft(rings)
        base, fbase = len(all_verts), len(all_faces)
        all_verts.extend(v)
        vert_side.extend([tag] * len(v))
        all_faces.extend([tuple(i + base for i in face) for face in f])
        islands.append((tag, name, base, base + len(v), fbase, len(all_faces)))
    print("  %s: upper %d x %d, sole %d, shaft %d | sole span %.4f m, boot height %.3f m"
          % (tag, len(up_rings), opts.ring, len(sole_rings), len(srings), ss[-1] - ss[0],
             max(pt[2] for ring in up_rings for pt in ring)))

me = bpy.data.meshes.new("Boot New%s" % SUFFIX[opts.tag])
me.from_pydata([tuple(mw_inv @ Vector(v)) for v in all_verts], [], all_faces)
me.validate(verbose=False)
bm = bmesh.new()
bm.from_mesh(me)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
bm.to_mesh(me)
bm.free()

obj = bpy.data.objects.new("Boot New%s" % SUFFIX[opts.tag], me)
for coll in body.users_collection:
    coll.objects.link(obj)
obj.matrix_world = mw.copy()
obj.parent = orig_boot.parent
obj.parent_type = "OBJECT"
obj.matrix_parent_inverse = orig_boot.matrix_parent_inverse.copy()
if orig_boot.parent is not None and orig_boot.parent.type == "ARMATURE":
    mod = obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = orig_boot.parent
    mod.use_vertex_groups = True

if orig_boot.data.materials:
    me.materials.append(orig_boot.data.materials[0])
for poly in me.polygons:
    poly.use_smooth = True
    poly.material_index = 0

# ---- UVs: region match in the foot frame, per side
uvl = me.uv_layers.new(name="UVMap")
sources = {}
for tag in ("L", "R"):
    foot = L["foot"].get(tag)
    if foot is None:
        continue
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    sources[tag] = uv_source(foot, ankle)
for poly in me.polygons:
    n = poly.normal
    for li in poly.loop_indices:
        vi = me.loops[li].vertex_index
        tag = vert_side[vi]
        foot = L["foot"][tag]
        ankle = L["left_foot"] if tag == "L" else L["right_foot"]
        prm = boot_param(mw @ me.vertices[vi].co, foot, ankle)
        uvxy, _ = nearest_param_uv(*sources[tag], prm, n)
        uvl.data[li].uv = uvxy

# ---- weights from the body surface
bvh_data = eq.body_bvh(body)
per_vertex, unmatched = eq.transfer_weights(all_verts, bvh_data, 4)
name_by_index = {vg.index: vg.name for vg in body.vertex_groups}
created, unweighted = {}, 0
for i, blend in enumerate(per_vertex):
    if not blend:
        unweighted += 1
        continue
    for gi, w in blend.items():
        gname = name_by_index.get(gi)
        if gname is None:
            continue
        vg = created.get(gname) or obj.vertex_groups.new(name=gname)
        created[gname] = vg
        vg.add([i], w, "REPLACE")
bones = {b.name for b in rig.data.bones} if rig else set()
print("  weights: %d/%d vertices, %d groups, %d unresolved, %d unmatched"
      % (len(me.vertices) - unweighted, len(me.vertices), len(created),
         len([n for n in created if n not in bones]), unmatched))

# ---- enclosure, by ray parity (a signed-distance test lies near the sole/upper overlap)
new_bvh = BVHTree.FromPolygons(all_verts, all_faces, all_triangles=False)
outside, worst, bad = 0, 0.0, []
up = Vector((0.0, 0.0, 1.0))
for tag in ("L", "R"):
    foot = L["foot"].get(tag)
    if foot is None:
        continue
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    for q in foot["points"]:
        origin = q + up * 0.0005
        hits, cur = 0, origin
        for _ in range(16):
            loc, nor, idx, dist = new_bvh.ray_cast(cur, up, 2.0)
            if loc is None:
                break
            hits += 1
            cur = loc + up * 1e-4
        if hits % 2 == 0:
            outside += 1
            loc, nor, idx, dist = new_bvh.find_nearest(q, 0.4)
            d = (q - loc).dot(nor) if loc is not None else 0.0
            worst = max(worst, d)
            r = q - ankle
            bad.append((d, tag, r.dot(foot["forward"]), r.dot(foot["across"]), q.z))
print("  enclosure (ray parity): %d foot vertices outside, worst signed %+.4f m" % (outside, worst))
for d, tag, a, w, z in sorted(bad, key=lambda r: -r[0])[:6]:
    print("      out %+.4f  %s along %+.3f across %+.3f z %+.3f" % (d, tag, a, w, z))

# ---- THE PINK TEST, on the SOLE SHELL ALONE. The defect the worn render showed was the foot visible
# through the sole/upper junction, so the question is "is every foot vertex under the sole's top plane
# inside the SOLE", not inside the boot: the upper is tucked 10 mm into the slab, so nearest-surface
# against the whole boot answers a different question and reports false hits from the upper's inner wall.
sole_bvh = {}
for tag, name, _bv, _ev, bf, ef in islands:
    if name == "sole":
        sole_bvh[tag] = BVHTree.FromPolygons(all_verts, all_faces[bf:ef], all_triangles=False)
band_out, band_worst, band_all = 0, 0.0, 0
band_msg, band_bad = [], []
for tag in ("L", "R"):
    foot, bvh_tag = L["foot"].get(tag), sole_bvh.get(tag)
    if foot is None or bvh_tag is None:
        continue
    ankle = L["left_foot"] if tag == "L" else L["right_foot"]
    fz = min(q.z for q in foot["points"])
    for q in foot["points"]:
        if q.z > fz + opts.sole + 0.0005:
            continue
        band_all += 1
        loc, nor, _idx, _dist = bvh_tag.find_nearest(q, 0.4)
        d = (q - loc).dot(nor) if loc is not None else 0.0
        if d > 0.0:
            band_out += 1
            band_worst = max(band_worst, d)
            r = q - ankle
            band_bad.append((d, tag, r.dot(foot["forward"]), r.dot(foot["across"]), q.z - fz))
    band_msg.append("%s %+.4f..%+.4f" % (tag, fz - opts.sole_sink, fz + opts.sole))
print("  sole band: %d of %d foot vertices outside the SOLE, worst %+.4f m (sole %s)"
      % (band_out, band_all, band_worst, ", ".join(band_msg)))
for d, tag, a, w, z in sorted(band_bad, key=lambda r: -r[0])[:6]:
    print("      band out %+.4f  %s along %+.3f across %+.3f z %+.3f" % (d, tag, a, w, z))

# ---- texel density spread on faces big enough for the ratio to mean anything
ratios = []
for poly in me.polygons:
    co = [me.vertices[me.loops[li].vertex_index].co for li in poly.loop_indices]
    uv = [uvl.data[li].uv for li in poly.loop_indices]
    a3 = a2 = 0.0
    for k in range(1, len(co) - 1):
        a3 += (co[k] - co[0]).cross(co[k + 1] - co[0]).length * 0.5
        a2 += abs((uv[k] - uv[0]).x * (uv[k + 1] - uv[0]).y
                  - (uv[k + 1] - uv[0]).x * (uv[k] - uv[0]).y) * 0.5
    if a3 > 1e-4 and a2 > 1e-10:
        ratios.append(math.sqrt(a3) / math.sqrt(a2))
if ratios:
    ratios.sort()
    print("  UV density on %d faces >1 cm2: p05 %.2f  p50 %.2f  p95 %.2f  (p95/p05 %.1fx)"
          % (len(ratios), ratios[int(0.05 * len(ratios))], ratios[len(ratios) // 2],
             ratios[int(0.95 * len(ratios))],
             ratios[int(0.95 * len(ratios))] / max(ratios[int(0.05 * len(ratios))], 1e-9)))

os.makedirs(opts.out, exist_ok=True)
path = os.path.join(opts.out, "boot-v1-%s.blend" % opts.tag)
# A blend written by the previous run stays mapped for a moment after Blender exits, and both the unlink
# and the save then fail with WinError 5. Retry rather than rename, so the deliverable path is stable.
bpy.context.preferences.filepaths.save_version = 0
for attempt in range(8):
    try:
        if os.path.exists(path):
            os.remove(path)
        bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(path), copy=True)
        break
    except Exception as exc:  # noqa: BLE001 - the only failure here is a transient file lock
        print("  save attempt %d failed (%s), retrying" % (attempt + 1, exc))
        time.sleep(2.0)
else:
    raise SystemExit("could not write %s" % path)
print("SAVED %s  (%d verts, %d faces)" % (path, len(me.vertices), len(me.polygons)))
print("DONE_BOOTMESH")
