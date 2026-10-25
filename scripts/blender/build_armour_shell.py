"""Rebuild the Swat Armour shell from the body, as clean quad-grid islands with a sane UV layout.

WHY A REBUILD RATHER THAN MORE FITTING. The old asset is island 0 = 981 verts carrying torso AND both sleeves
as one continuous shell with no armhole. Within 0.30 m of the shoulder joint it has 110-118 vertices UNDER the
arm and 0-5 over it, so the deltoid has no cloth. No displacement of that shell can put cloth where there is
none: sculpting can only drag the under-arm vertices up over the arm, which stretches them into a membrane.
Measured after every fit technique this project has - sleeve map, shoulder pads, arc/bias sweeps, hand field -
upper arm bare never went below 15.6%, and the best arm-coverage figure (10.1% whole arm bare) still had a slit
down the back of each arm that survived a 10-degree arc change, a 25-degree bias change and a missed-ray fill.

THE SHAPE:
  * torso  - one lofted tube from the hem to a RING AROUND THE NECK. The top edge converging to the neck is the
             whole point: an earlier version let the top edge dip to the armpits at the sides, and that produced
             MASSIVE HOLES OVER BOTH SHOULDERS. The reason is topological, not a radius problem. With a top edge
             that dips at the sides, the front and back panels meet only through the side of the torso, so over
             each shoulder there is an open slit running inboard to the neck - the surface simply ends. Five
             attempts to drape something over it from outside all failed (armhole cut at three sizes, a per-side
             ribbon, an annular yoke at three radii) because there was nothing to cover. Converging to a neck
             ring makes the shoulder one continuous piece of surface, and no armhole cut is needed at all: the
             gap the arm passes through is between the torso and the arm, and the sleeve covers it.
  * sleeve - a tube swept along the real bone path (shoulder -> elbow -> wrist), radius from ray casts onto
             the body at every angle, so it has cloth ALL the way round including over the deltoid, which is
             the thing the old shell could not do. Closed with a dome over the shoulder.
  * collar - a short standing tube round the neck, centred on the Neck BONE, not the torso's centre line (the
             neck sits 0.048 m forward of it, and a collar on the torso axis put its front inside the jaw).
             Its bottom row matches the torso's top ring radius, so the two overlap instead of leaving a gap.
  * props  - the original's 13 detail islands, carried across and re-seated onto the new shell.

UVs are a rectangle per island by construction: u runs around the ring, v runs along it. Nothing is projected,
nothing overlaps, and each island is packed into its own slot so it can be painted externally.

This is a BUILD, not a fit: every vertex is placed by a formula from body measurements, so the same numbers
regenerate it for the other race without re-deriving anything.

    blender -b <body.blend> --python build_armour_shell.py -- --out <blend> --report <txt>
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

TAU = math.pi * 2.0


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--body", default="UMA_Human_Male")
    p.add_argument("--rig", default="Hips")
    p.add_argument("--out", required=True)
    p.add_argument("--report", default=None)
    p.add_argument("--name", default="Swat Armour_Rebuild")
    p.add_argument("--details-from", default="Swat Armour_M",
                   help="object in this blend whose detail islands (pouches, radio, straps) are carried across; "
                        "pass an empty string to build the shell alone")
    p.add_argument("--details-skip", default="0,1,2,4",
                   help="island indices to skip: 0 is the old shell (rebuilt), 1 and 2 are the old shoulder pads "
                        "(the new sleeves cover the shoulder), 4 is the old collar (rebuilt)")
    p.add_argument("--fill-props", type=int, default=1,
                   help="close each carried prop's open back with a cap face, so the pouches are not hollow. The "
                        "shirt's own openings (hem, neck rim, cuffs) are never filled - the body exits through them")
    # torso
    p.add_argument("--torso-cols", type=int, default=28)
    p.add_argument("--torso-rows", type=int, default=18)
    p.add_argument("--z-hem", type=float, default=1.045)
    p.add_argument("--z-front", type=float, default=1.650)
    p.add_argument("--z-back", type=float, default=1.700)
    p.add_argument("--shoulder-z", type=float, default=1.560)
    p.add_argument("--neck-z", type=float, default=1.660,
                   help="height of the top ring. The top edge converges to a ring round the NECK here; making "
                        "it dip to the armpits instead cuts an open slit over each shoulder - a hole in the "
                        "surface that no outer cover-up can fill, which is what the shoulder gap actually was")
    p.add_argument("--neck-r", type=float, default=0.070,
                   help="radius the top ring converges to")
    p.add_argument("--neck-blend", type=float, default=0.70,
                   help="fraction of the loft taken by the hem-to-shoulder run; the rest converges to the neck")
    p.add_argument("--collar-merge", type=int, default=1,
                   help="build the collar as the top of the torso loft. DEFAULT ON: a separate collar left two "
                        "coincident closed rings at the neck, which reads as loose duplicate loops in the viewport")
    p.add_argument("--collar-top", type=float, default=1.745,
                   help="rim height of the merged collar")
    p.add_argument("--torso-standoff", type=float, default=0.011)
    # sleeve
    p.add_argument("--sleeve-cols", type=int, default=16)
    p.add_argument("--sleeve-rings", type=int, default=22)
    p.add_argument("--sleeve-standoff", type=float, default=0.016)
    p.add_argument("--sleeve-min-r", type=float, default=0.050)
    p.add_argument("--sleeve-max-r", type=float, default=0.092,
                   help="ceiling on the shoulder ring, where every ray measures the torso, not the arm")
    p.add_argument("--sleeve-dome", type=int, default=1,
                   help="raise a dome over the sleeve's shoulder end. DEFAULT ON, because the sleeve's top ring "
                        "is wider than the torso reaches over the deltoid, so without it the body shows through "
                        "along the shoulder. Turning it off entirely measured worse; the fault was that its "
                        "apex stood 0.030 m proud and poked through the cloth as a thin fin, so the lift is now "
                        "0.15 of the inboard step instead of 0.42")
    p.add_argument("--sleeve-dome-lift", type=float, default=0.15,
                   help="how much of the inboard step the dome also rises, 0 = flat, 0.42 was the original")
    p.add_argument("--cuff-drop", type=float, default=0.0)
    # collar
    p.add_argument("--collar-rows", type=int, default=3)
    p.add_argument("--collar-cols", type=int, default=24)
    p.add_argument("--collar-z0", type=float, default=1.672)
    p.add_argument("--collar-z1", type=float, default=1.735,
                   help="top of the band; 1.752 is chin height and puts the front of the collar inside the jaw")
    p.add_argument("--collar-standoff", type=float, default=0.010)
    p.add_argument("--collar-max-r", type=float, default=0.070)
    p.add_argument("--standoff", type=float, default=0.012,
                   help="metres of clearance the penetration pass guarantees")
    # yoke
    p.add_argument("--yoke", type=int, default=0,
                   help="an annular cap round the neck, meant to fill the gap between the collar and the torso's "
                        "top edge. DEFAULT OFF because it does not help: it renders its own bare diagonal bands "
                        "wherever it is used, at r1 0.135, 0.150 and 0.235 alike, because a constant-z ring "
                        "cannot follow a gap that runs diagonally in z. The real fix was reducing --armpit-dip")
    p.add_argument("--yoke-cols", type=int, default=32, help="angles around the neck")
    p.add_argument("--yoke-rows", type=int, default=4, help="radial steps from collar out to torso edge")
    p.add_argument("--yoke-r0", type=float, default=0.085,
                   help="inner radius; just outside the collar so the collar hides its edge")
    p.add_argument("--yoke-r1", type=float, default=0.150,
                   help="outer radius; past the torso's top edge and under the sleeve cap")
    p.add_argument("--yoke-lift", type=float, default=0.015,
                   help="how far above the collar's bottom ring the nominal annulus sits")
    p.add_argument("--yoke-reach", type=float, default=0.130)
    p.add_argument("--yoke-standoff", type=float, default=0.008,
                   help="less than the torso's 0.011, so where they overlap the torso hides the yoke")
    # skinning
    p.add_argument("--weights-from", default="Swat Armour_M",
                   help="object whose AUTHORED weights are copied onto the rebuild. It must be a garment on the "
                        "SAME rig: measured, Swat Armour_M is 1784 verts / 30 groups / exactly 4 influences per "
                        "vertex, which is what Unity's FourBones skinning wants. Empty string = leave unweighted")
    p.add_argument("--weights-body", default="UMA_Human_Male",
                   help="fallback source for any vertex further than --weights-max-dist from --weights-from; "
                        "the body is 3328 verts / 102 groups, so it covers fingers and joints the garment "
                        "source may not reach")
    p.add_argument("--weights-k", type=int, default=4,
                   help="nearest source vertices averaged per destination vertex. 1 is nearest-neighbour, which "
                        "puts a torso vertex beside the armpit on the ARM's weights; averaging softens the seam")
    p.add_argument("--weights-max-dist", type=float, default=0.08,
                   help="metres beyond which --weights-from is considered not to cover the vertex and "
                        "--weights-body answers instead")
    p.add_argument("--weights-influences", type=int, default=4,
                   help="cap after averaging. Unity's default skinning is FourBones; more than 4 is dropped by "
                        "the importer silently, which un-normalises the ones that survive")
    return p.parse_args(argv)


class Report:
    def __init__(self):
        self.lines = []

    def say(self, msg):
        print(msg)
        self.lines.append(msg)

    def write(self, path):
        if not path:
            return
        p = os.path.abspath(path)
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, "w", encoding="utf-8") as fh:
            fh.write("\n".join(self.lines) + "\n")


# --------------------------------------------------------------------------------------- measurement

def make_bvh(obj):
    me = obj.data
    M = obj.matrix_world
    verts = [M @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    return BVHTree.FromPolygons(verts, polys, all_triangles=False)


def cast(bvh, origin, direction, maxd, fallback):
    hit = bvh.ray_cast(origin, direction, maxd)
    if hit[0] is None:
        return None, fallback
    return hit[0], (hit[0] - origin).length


def smooth_ring(values, passes=2):
    """Circular moving average. Ray-per-angle sampling of a body is lumpy - bones, ribs, the seam between
    torso and arm - and a tube built straight from those distances shows every lump as a ripple."""
    out = list(values)
    n = len(out)
    for _ in range(passes):
        src = list(out)
        out = [(src[(i - 1) % n] + 2.0 * src[i] + src[(i + 1) % n]) * 0.25 for i in range(n)]
    return out


def clamp_limb_ring(radii, factor=2.2, pct=0.40, hard=None):
    """Keep a limb tube round without letting it wrap across the body.

    A ray cast from a limb's axis hits the limb on the outboard side but travels ACROSS THE TORSO on the inboard
    side, so raw distances are correct on one side and wildly long on the other. Three attempts were needed:
      1. no clamp - ballooned the shoulder ring to a mean 0.144 m;
      2. a percentile cap at 0.30/1.18, then 0.20/1.60 - clipped real bulges BELOW the arm's radius, so the arm
         poked through in patches (measured: 133 sleeve vertices inside the body);
      3. min(radii) * 2.0 - worse, because a single grazing ray sets the minimum and caps the whole ring under
         the limb. One outlier could collapse a forearm ring to 40 mm.
    A percentile is immune to a few bad rays. 0.40 is robust, 2.2x is generous enough that a genuine limb hit
    is never clipped (a cross-section is nowhere near 2.2x out of round), and `hard` bounds the balloon at the
    shoulder, where every ray measures the torso rather than the arm because the axis there is inside the chest.
    """
    s = sorted(radii)
    q = s[min(len(s) - 1, int(pct * len(s)))]
    cap = q * factor
    if hard is not None:
        cap = min(cap, hard)
    return [min(x, cap) for x in radii]


def fill_open_boundaries(isl, rep, label=None):
    """Close every open boundary loop with a single face, making the island watertight.

    Applied to the carried PROPS only. Each pouch came from the original as an open box - its back faces the
    body - so it renders hollow, and those openings are the "holes" left in the model that are not part of the
    garment's function. The shirt's own openings (hem, neck rim, cuffs) are deliberately NOT filled: the body
    exits through those, and capping them would wall the body in.

    The cap is oriented opposite the island's mean face normal. A prop's visible faces point away from the body,
    so its missing back must point back toward it; getting this from the volume sign instead is unreliable on a
    part that is open until the cap is added.
    """
    edge_count = {}
    for f in isl.faces:
        n = len(f)
        for i in range(n):
            ek = tuple(sorted((f[i], f[(i + 1) % n])))
            edge_count[ek] = edge_count.get(ek, 0) + 1
    boundary = [ek for ek, c in edge_count.items() if c == 1]
    if not boundary:
        return 0
    adj = {}
    for a0, b0 in boundary:
        adj.setdefault(a0, []).append(b0)
        adj.setdefault(b0, []).append(a0)
    mean = Vector((0.0, 0.0, 0.0))
    for f in isl.faces:
        p = [isl.verts[k] for k in f]
        for k in range(1, len(p) - 1):
            mean += (p[k] - p[0]).cross(p[k + 1] - p[0])
    if mean.length > 1e-12:
        mean.normalize()
    seen = set()
    filled = 0
    for start in adj:
        if start in seen:
            continue
        loop = [start]
        seen.add(start)
        cur, prev = start, None
        while True:
            nxt = [x for x in adj.get(cur, ()) if x != prev and x not in seen]
            if not nxt:
                break
            prev, cur = cur, nxt[0]
            loop.append(cur)
            seen.add(cur)
        if len(loop) < 3:
            continue
        p = [isl.verts[k] for k in loop]
        nrm = Vector((0.0, 0.0, 0.0))
        for i in range(len(p)):
            a0, b0 = p[i], p[(i + 1) % len(p)]
            nrm += Vector(((a0.y - b0.y) * (a0.z + b0.z),
                           (a0.z - b0.z) * (a0.x + b0.x),
                           (a0.x - b0.x) * (a0.y + b0.y)))
        if nrm.dot(mean) > 0.0:
            loop = list(reversed(loop))
        # A small but NON-DEGENERATE uv patch. Giving every corner the same uv would be zero area, which some
        # importers and lightmappers reject; the cap is hidden either way, so it gets a 2% square in the middle.
        ext = [max(v[i] for v in p) - min(v[i] for v in p) for i in range(3)]
        order = sorted(range(3), key=lambda i: -ext[i])
        u_ax, v_ax = order[0], order[1]
        umin, vmin = min(v[u_ax] for v in p), min(v[v_ax] for v in p)
        uspan, vspan = max(1e-6, ext[u_ax]), max(1e-6, ext[v_ax])
        uvs = [(0.49 + 0.02 * (isl.verts[k][u_ax] - umin) / uspan,
                0.49 + 0.02 * (isl.verts[k][v_ax] - vmin) / vspan) for k in loop]
        isl.poly(loop, uvs)
        filled += 1
    if label:
        rep.say("fill   : %-9s %d open loop(s) closed with a cap face" % (label, filled))
    return filled


def split_islands(obj):
    """[(vertex_indices, polygon_indices)] for each connected island, largest first."""
    parent = list(range(len(obj.data.vertices)))

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    for e in obj.data.edges:
        ra, rb = find(e.vertices[0]), find(e.vertices[1])
        if ra != rb:
            parent[ra] = rb
    groups = {}
    for i in range(len(obj.data.vertices)):
        groups.setdefault(find(i), []).append(i)
    order = sorted(groups.values(), key=len, reverse=True)
    which = {}
    for k, g in enumerate(order):
        for vi in g:
            which[vi] = k
    faces = [[] for _ in order]
    for fi, p in enumerate(obj.data.polygons):
        faces[which[p.vertices[0]]].append(fi)
    return list(zip(order, faces))


def planar_uvs(verts, faces, pad=0.01):
    """Project an island onto its own flattest plane and normalise into 0..1.

    Props are authored geometry with their own UVs on an atlas that is being abandoned (measured 4.31x
    oversubscribed, islands overlapping), so reusing those UVs would overlap in the new layout. A prop is
    thin along one axis, so that axis is the projection direction and the other two become u and v.
    """
    ext = [max(v[i] for v in verts) - min(v[i] for v in verts) for i in range(3)]
    flat = min(range(3), key=lambda i: ext[i])
    u_ax, v_ax = [i for i in range(3) if i != flat]
    umin, vmin = min(v[u_ax] for v in verts), min(v[v_ax] for v in verts)
    uspan = max(1e-6, ext[u_ax])
    vspan = max(1e-6, ext[v_ax])
    out = []
    for f in faces:
        out.append([(pad + (1.0 - 2 * pad) * (verts[k][u_ax] - umin) / uspan,
                     pad + (1.0 - 2 * pad) * (verts[k][v_ax] - vmin) / vspan) for k in f])
    return out, uspan / vspan


def carry_details(src, skip, body_bvh, old_shell_bvh, new_shell_bvh, a, rep):
    """Move the original's detail islands onto the rebuilt shell, keeping their shape and their stand-off.

    Both shells hug the same body, so the body is the shared reference: project a prop vertex's footprint on
    the OLD shell back to the body, cast out along the body normal to find where the NEW shell is along that
    same normal, and translate the vertex by the difference. That preserves each prop's authored depth above
    the cloth (a radio 4 cm proud stays 4 cm proud) while re-seating it on a surface that is shaped
    differently - which matters most at the shoulder, where the old shell was worst.
    """
    M = src.matrix_world
    W = [M @ v.co for v in src.data.vertices]
    out = []
    for k, (vs, fs) in enumerate(split_islands(src)):
        if k in skip:
            continue
        isl = Island("detail_%02d" % k)
        remap = {}
        for vi in vs:
            remap[vi] = isl.add_vert(W[vi])
        local_faces = []
        for fi in fs:
            poly = src.data.polygons[fi]
            local_faces.append(tuple(remap[v] for v in poly.vertices))
        # re-seat
        moved, missed = 0, 0
        for j in range(len(isl.verts)):
            p = isl.verts[j]
            near = old_shell_bvh.find_nearest(p, 0.30)
            if near[0] is None:
                missed += 1
                continue
            q_old = near[0]
            bn = body_bvh.find_nearest(q_old, 0.30)
            if bn[0] is None:
                missed += 1
                continue
            b_loc, b_nor = bn[0], bn[1]
            h_new = new_shell_bvh.ray_cast(b_loc + b_nor * 1e-4, b_nor, 0.35)
            h_old = old_shell_bvh.ray_cast(b_loc + b_nor * 1e-4, b_nor, 0.35)
            if h_new[0] is None or h_old[0] is None:
                missed += 1  # the new shell does not cover this spot; leave the prop where it was
                continue
            isl.verts[j] = p + (h_new[0] - h_old[0])
            moved += 1
        fuvs, aspect = planar_uvs(isl.verts, local_faces)
        for f, uv in zip(local_faces, fuvs):
            isl.faces.append(f)
            isl.face_uvs.append(uv)
        isl.aspect = aspect
        if a.fill_props:
            fill_open_boundaries(isl, rep, isl.name)
        out.append(isl)
        P = isl.verts
        rep.say("detail %2d: %3d verts %3d faces, re-seated %d, left in place %d, "
                "centre (%.3f %.3f %.3f)"
                % (k, len(P), len(isl.faces), moved, missed,
                   sum(p.x for p in P) / len(P), sum(p.y for p in P) / len(P), sum(p.z for p in P) / len(P)))
    return out


def build_yoke(bvh, a, neck_xy, rep):
    """An annular cap round the neck: the ragLAN yoke that closes the bare band at the top of the shoulders.

    WHY IT IS A RING. The gap is not a strip along one axis, it is a horizontal ANNULUS at z~1.65: the torso's
    top edge is a closed loop at radius ~0.13 around the neck, the collar is a ring at radius ~0.08, and the
    top of the shoulders between them has no surface over it. A rectangular patch per side (the first working
    version) covered part of the annulus and left the front and back arcs bare. Parameterising by angle around
    the neck covers it all the way round by construction.

    Placed by nearest-surface projection from a nominal ring sitting just above the shoulder line. Two earlier
    versions used downward RAY casts and both failed - one landed on the head and produced slabs past the skull,
    the other rejected 82 of 96 corners so no quads could form - because a ray can MISS and acceptance then
    scatters across the saddle of a shoulder. `find_nearest` always answers, so the ring is continuous.
    """
    n_th, n_r = a.yoke_cols, a.yoke_rows
    z_nom = a.collar_z0 + a.yoke_lift
    isl = Island("yoke")
    rings = []
    far = 0
    dists = []
    for j in range(n_r):
        r = a.yoke_r0 + (a.yoke_r1 - a.yoke_r0) * (j / float(n_r - 1))
        ring = []
        for i in range(n_th):
            th = TAU * i / n_th
            nominal = Vector((neck_xy[0] + math.cos(th) * r,
                              neck_xy[1] + math.sin(th) * r, z_nom))
            hit = bvh.find_nearest(nominal, a.yoke_reach)
            if hit[0] is None:
                ring.append(isl.add_vert(nominal))
                far += 1
                continue
            loc, nor = Vector(hit[0]), Vector(hit[1])
            d = (nominal - loc).length
            dists.append(d)
            if d > a.yoke_reach * 0.75:
                far += 1
            ring.append(isl.add_vert(loc + nor * a.yoke_standoff))
        rings.append(ring)
    for j in range(n_r - 1):
        for i in range(n_th):
            i2 = (i + 1) % n_th
            a0, b0 = rings[j][i], rings[j][i2]
            a1, b1 = rings[j + 1][i], rings[j + 1][i2]
            u0, u1 = i / float(n_th), (i + 1) / float(n_th)
            v0, v1 = j / float(n_r - 1), (j + 1) / float(n_r - 1)
            isl.quad(a0, b0, b1, a1, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)])
    # horizontal patch: it must simply face UP, so one global flip replaces the tube-based test
    nz = 0.0
    for f in isl.faces:
        p = [isl.verts[k] for k in f]
        for k in range(1, len(p) - 1):
            nz += (p[k] - p[0]).cross(p[k + 1] - p[0]).z
    if nz < 0.0:
        isl.faces = [tuple(reversed(f)) for f in isl.faces]
        isl.face_uvs = [list(reversed(u)) for u in isl.face_uvs]
    isl.aspect = (TAU * 0.5 * (a.yoke_r0 + a.yoke_r1)) / max(1e-6, a.yoke_r1 - a.yoke_r0)
    if dists:
        dists.sort()
        rep.say("yoke   : %d angles x %d radii = %d verts, %d quads, r %.3f..%.3f at z %.3f, "
                "projection distance mean %.4f max %.4f, %d corners past 75%% of reach"
                % (n_th, n_r, len(isl.verts), len(isl.faces), a.yoke_r0, a.yoke_r1, z_nom,
                   sum(dists) / len(dists), dists[-1], far))
    return isl


def clear_penetration(verts, bvh, standoff, iterations=3):
    """Push any vertex that ended up inside the body back out to the surface, along the nearest normal.

    Ray-cast radii are only as good as the ray. Near the clavicle the torso's centre-line point is right on, or
    just outside, the body surface, so a horizontal ray from it measures a wall it is not inside and returns a
    radius far too small - measured 21 torso vertices inside the body, which renders as a band of bare skin
    across the upper chest. Measuring distance cannot fix that; a signed containment test can. This is the same
    pass the fitting pipeline applies for the same reason.
    """
    moved = 0
    for _ in range(iterations):
        n_moved = 0
        for i, p in enumerate(verts):
            hit = bvh.find_nearest(p, 0.60)
            if hit[0] is None:
                continue
            loc, nor = hit[0], hit[1]
            if (p - loc).dot(nor) < 0.0:
                verts[i] = loc + nor * standoff
                n_moved += 1
        moved += n_moved
        if n_moved == 0:
            break
    return moved


def perpendicular_frame(tangent, ref=Vector((0.0, 0.0, 1.0))):
    t = tangent.normalized()
    if abs(t.dot(ref)) > 0.97:
        ref = Vector((0.0, 1.0, 0.0))
    u = (ref - t * ref.dot(t)).normalized()
    v = t.cross(u).normalized()
    return u, v


# --------------------------------------------------------------------------------------- islands

class Island:
    def __init__(self, name):
        self.name = name
        self.verts = []
        self.faces = []
        self.face_uvs = []
        self.aspect = 1.0

    def add_vert(self, p):
        self.verts.append(Vector(p))
        return len(self.verts) - 1

    def quad(self, a, b, c, d, uvs):
        self.faces.append((a, b, c, d))
        self.face_uvs.append(uvs)

    def poly(self, idx, uvs):
        self.faces.append(tuple(idx))
        self.face_uvs.append(uvs)

    def tri(self, a, b, c, uvs):
        self.faces.append((a, b, c))
        self.face_uvs.append(uvs)


def build_torso(bvh, axis_xy, neck_xy, a, rep):
    """The body of the shirt: a loft from the hem to a ring around the NECK.

    The top edge converges to the neck rather than dipping at the sides, and that distinction is the difference
    between a shirt and two panels. With a top edge that dips to the armpits, the front and back panels are
    joined only through the side of the torso, so over each shoulder there is an open SLIT running inboard to
    the neck - a real hole in the surface. That is what showed as "massive holes near the shoulders", and it is
    why every attempt to drape something over it from outside failed: there was nothing to cover, the surface
    simply ended. Converging to a neck ring makes the shoulder whole.

    The neck is also NOT on the torso's centre line (measured 0.048 m forward of it), so the ring centre migrates
    toward the neck axis as it rises. Radius follows the ray cast on the way up and is then blended toward the
    neck radius, so the top row lands exactly on the collar's bottom ring and the two meet flush.
    """
    isl = Island("torso")
    cols, rows = a.torso_cols, a.torso_rows
    b = max(0.05, min(0.98, a.neck_blend))
    specs = []          # (cx, cy, z, blend_w, is_collar)
    for r in range(rows + 1):
        f = r / float(rows)
        if f <= b:
            u = f / b
            z_row = a.z_hem + (a.shoulder_z - a.z_hem) * u
            cx, cy = axis_xy
            w = 0.0
        else:
            u = (f - b) / (1.0 - b)
            s = u * u * (3.0 - 2.0 * u)           # smoothstep: no crease where the two sections meet
            z_row = a.shoulder_z + (a.neck_z - a.shoulder_z) * s
            cx = axis_xy[0] + (neck_xy[0] - axis_xy[0]) * s
            cy = axis_xy[1] + (neck_xy[1] - axis_xy[1]) * s
            w = s
        specs.append((cx, cy, z_row, w, False))
    # The collar is part of THIS loft, not a separate island. Building it separately left two coincident closed
    # rings at the neck - measured: the torso's converged ring at z 1.664-1.718 r 0.101 and the collar's bottom
    # ring at z 1.674-1.724 r 0.100 - which reads in the viewport as loose duplicate loops at the top. Continuing
    # the same ring upward leaves exactly one opening up there: the collar's rim.
    if a.collar_merge:
        k_rows = max(1, a.collar_rows)
        for k in range(1, k_rows + 1):
            t = k / float(k_rows)
            specs.append((neck_xy[0], neck_xy[1],
                          a.neck_z + (a.collar_top - a.neck_z) * t, 1.0, True))

    ring_idx = []
    tops = []
    radii_all = []
    for (cx, cy, z_row, w, is_collar) in specs:
        if is_collar:
            r_const = a.neck_r + a.collar_standoff
            ring_idx.append([isl.add_vert((cx + math.cos(TAU * c / cols) * r_const,
                                           cy + math.sin(TAU * c / cols) * r_const, z_row))
                             for c in range(cols)])
            tops.append([r_const] * cols)
            radii_all.append((r_const, r_const, r_const))
            continue
        radii = []
        for c in range(cols):
            theta = TAU * c / cols
            d = Vector((math.cos(theta), math.sin(theta), 0.0))
            _p, dist = cast(bvh, Vector((cx, cy, z_row)), d, 0.60, None)
            radii.append(dist)
        known = [x for x in radii if x]
        fill = sum(known) / len(known) if known else 0.15
        radii = [x if x else fill for x in radii]
        radii = smooth_ring(radii, passes=2)
        radii = [x + a.torso_standoff for x in radii]
        if w > 0.0:
            target = a.neck_r + a.torso_standoff
            k = w ** 1.2
            radii = [x + (target - x) * k for x in radii]
        ring = []
        for c in range(cols):
            theta = TAU * c / cols
            ring.append(isl.add_vert((cx + math.cos(theta) * radii[c],
                                      cy + math.sin(theta) * radii[c], z_row)))
        ring_idx.append(ring)
        tops.append(radii)
        radii_all.append((sum(radii) / len(radii), max(radii), min(radii)))
    n_rows = len(specs)
    for r in range(n_rows - 1):
        for c in range(cols):
            c2 = (c + 1) % cols
            a0, b0 = ring_idx[r][c], ring_idx[r][c2]
            a1, b1 = ring_idx[r + 1][c], ring_idx[r + 1][c2]
            u0, u1 = c / float(cols), (c + 1) / float(cols)
            v0, v1 = r / float(n_rows - 1), (r + 1) / float(n_rows - 1)
            isl.quad(a0, b0, b1, a1, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)])
    circ = sum(r[0] for r in radii_all) / len(radii_all)
    isl.aspect = (TAU * circ) / max(1e-6, (specs[-1][2] - a.z_hem))
    rep.say("torso  : %d rings x %d cols = %d verts, %d quads, mean circumference %.3f m,"
            " hem z %.3f -> neck z %.3f%s"
            % (n_rows, cols, len(isl.verts), len(isl.faces), TAU * circ, a.z_hem, a.neck_z,
               (", collar built in to z %.3f" % a.collar_top) if a.collar_merge else ""))
    rep.say("         neck ring r %.4f..%.4f - the only loop up there when the collar is merged in"
            % (radii_all[-1][2], radii_all[-1][1]))
    return isl


def arm_path(a, side):
    """Shoulder -> elbow -> wrist, from the real bones. Interpolated by arc length so t=0.5 is the elbow."""
    first, second = ("LeftArm", "LeftForeArm") if side == "L" else ("RightArm", "RightForeArm")
    third = "LeftHand" if side == "L" else "RightHand"
    pts = []
    for nm in (first, second, third):
        b = a.rig.data.bones.get(nm)
        if b is None:
            raise SystemExit("bone %s missing from rig %s" % (nm, a.rig.name))
        pts.append(a.rig.matrix_world @ b.head_local)
    return pts


def path_point(pts, t):
    """Point at normalised arc length t along a 2-segment path, plus its tangent."""
    segs = []
    total = 0.0
    for i in range(len(pts) - 1):
        L = (pts[i + 1] - pts[i]).length
        segs.append(L)
        total += L
    want = max(0.0, min(1.0, t)) * total
    acc = 0.0
    for i, L in enumerate(segs):
        if want <= acc + L or i == len(segs) - 1:
            f = (want - acc) / max(1e-9, L)
            p = pts[i].lerp(pts[i + 1], f)
            return p, (pts[i + 1] - pts[i]).normalized()
        acc += L
    return pts[-1], (pts[-1] - pts[-2]).normalized()


def build_sleeve(bvh, a, side, rep):
    isl = Island("sleeve_" + side)
    pts = arm_path(a, side)
    cols, rings = a.sleeve_cols, a.sleeve_rings
    ring_idx = []
    stats = []
    for r in range(rings):
        t = r / float(rings - 1)
        centre, tangent = path_point(pts, t)
        u_ax, v_ax = perpendicular_frame(tangent)
        radii = []
        for c in range(cols):
            ang = TAU * c / cols
            d = (u_ax * math.cos(ang) + v_ax * math.sin(ang)).normalized()
            _p, dist = cast(bvh, centre + d * 0.005, d, 0.40, None)
            radii.append(dist + 0.005 if dist else None)
        known = [x for x in radii if x]
        fill = sum(known) / len(known) if known else 0.06
        radii = [x if x else fill for x in radii]
        radii = smooth_ring(radii, passes=2)
        radii = clamp_limb_ring(radii, factor=2.2, pct=0.40, hard=a.sleeve_max_r)
        radii = [max(a.sleeve_min_r, x + a.sleeve_standoff) for x in radii]
        if r == rings - 1:
            t_end = 1.0 + a.cuff_drop
            centre, tangent = path_point(pts, t_end)
            u_ax, v_ax = perpendicular_frame(tangent)
        ring = []
        for c in range(cols):
            ang = TAU * c / cols
            d = u_ax * math.cos(ang) + v_ax * math.sin(ang)
            ring.append(isl.add_vert(centre + d * radii[c]))
        ring_idx.append(ring)
        stats.append((sum(radii) / len(radii), max(radii), min(radii)))
    for r in range(rings - 1):
        for c in range(cols):
            c2 = (c + 1) % cols
            a0, b0 = ring_idx[r][c], ring_idx[r][c2]
            a1, b1 = ring_idx[r + 1][c], ring_idx[r + 1][c2]
            u0, u1 = c / float(cols), (c + 1) / float(cols)
            v0, v1 = r / float(rings - 1), (r + 1) / float(rings - 1)
            isl.quad(a0, b0, b1, a1, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)])

    # Cap the shoulder with a FLAT fan sitting on the shoulder joint, not a raised dome.
    #
    # The dome was there because an earlier torso had a dipped top edge that left the shoulder bare, so the
    # sleeve had to reach up and cover it. That raised apex poked THROUGH the torso's shoulder surface and
    # showed as a thin fin with a dark triangle beneath it - the gap between the fin and the cloth. Now that the
    # torso converges to the neck and covers the shoulder itself, the sleeve only has to close its own end, and
    # a flat cap does that without standing proud of anything.
    centre0, tangent0 = path_point(pts, 0.0)
    u_ax, v_ax = perpendicular_frame(tangent0)
    r0 = sum(stats[0]) / len(stats[0])
    up = Vector((0.0, 0.0, 1.0))
    up = (up - tangent0 * up.dot(tangent0)).normalized()
    prev = ring_idx[0]
    if a.sleeve_dome:
        for k, (back, scale) in enumerate(((0.045, 0.86), (0.085, 0.58)), start=1):
            c_en = centre0 - tangent0 * back + up * (back * a.sleeve_dome_lift)
            ring = []
            for c in range(cols):
                ang = TAU * c / cols
                d = u_ax * math.cos(ang) + v_ax * math.sin(ang)
                ring.append(isl.add_vert(c_en + d * (r0 * scale)))
            for c in range(cols):
                c2 = (c + 1) % cols
                a0, b0 = prev[c], prev[c2]
                a1, b1 = ring[c], ring[c2]
                v0, v1 = 1.0 + (k - 1) * 0.06, 1.0 + k * 0.06
                u0, u1 = c / float(cols), (c + 1) / float(cols)
                isl.quad(a0, b0, b1, a1, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)])
            prev = ring
        apex = isl.add_vert(centre0 - tangent0 * 0.085 + up * (0.030 * a.sleeve_dome_lift / 0.42))
    else:
        # half a centimetre INSIDE the tube, so the cap faces outward and cannot cross the torso surface
        apex = isl.add_vert(centre0 + tangent0 * 0.005)
    for c in range(cols):
        c2 = (c + 1) % cols
        u0, u1 = c / float(cols), (c + 1) / float(cols)
        isl.tri(prev[c], prev[c2], apex, [(u0, 1.12), (u1, 1.12), ((u0 + u1) * 0.5, 1.20)])

    circ = stats[0][0] * TAU
    length = (pts[2] - pts[0]).length
    isl.aspect = circ / max(1e-6, length * 1.25)
    rep.say("sleeve %s: %d rings x %d cols + dome = %d verts, %d faces, shoulder r %.4f .. cuff r %.4f, "
            "length %.3f m" % (side, rings, cols, len(isl.verts), len(isl.faces),
                               stats[0][0], stats[-1][0], length))
    return isl


def build_collar(bvh, neck_xy, a, rep):
    """A standing collar round the neck.

    Centred on the NECK bone, not on the torso axis. The torso's centre line is 0.054 m behind the body's front
    and the neck is not on it: a collar centred on the torso axis put its front ring at y=-0.134, which is
    inside the jaw, and measured 40 of 96 collar vertices inside the body.
    """
    isl = Island("collar")
    cols, rows = a.collar_cols, a.collar_rows
    ring_idx = []
    radii_seen = []
    for r in range(rows + 1):
        f = r / float(rows)
        z = a.collar_z0 + (a.collar_z1 - a.collar_z0) * f
        origin = Vector((neck_xy[0], neck_xy[1], z))
        radii = []
        for c in range(cols):
            theta = TAU * c / cols
            d = Vector((math.cos(theta), math.sin(theta), 0.0))
            _p, dist = cast(bvh, origin, d, 0.30, None)
            radii.append(dist)
        known = [x for x in radii if x]
        fill = sum(known) / len(known) if known else 0.06
        radii = [x if x else fill for x in radii]
        radii = smooth_ring(radii, passes=2)
        radii = clamp_limb_ring(radii, factor=1.10, pct=0.40, hard=a.collar_max_r)
        radii = [x + a.collar_standoff for x in radii]
        radii_seen.append(sum(radii) / len(radii))
        ring_idx.append([isl.add_vert((neck_xy[0] + math.cos(TAU * c / cols) * radii[c],
                                       neck_xy[1] + math.sin(TAU * c / cols) * radii[c], z))
                         for c in range(cols)])
    for r in range(rows):
        for c in range(cols):
            c2 = (c + 1) % cols
            a0, b0 = ring_idx[r][c], ring_idx[r][c2]
            a1, b1 = ring_idx[r + 1][c], ring_idx[r + 1][c2]
            u0, u1 = c / float(cols), (c + 1) / float(cols)
            v0, v1 = r / float(rows), (r + 1) / float(rows)
            isl.quad(a0, b0, b1, a1, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)])
    isl.aspect = (TAU * radii_seen[0]) / max(1e-6, a.collar_z1 - a.collar_z0)
    rep.say("collar : %d rings x %d cols = %d verts, %d quads, plan r %.4f .. %.4f, height %.3f m"
            % (rows + 1, cols, len(isl.verts), len(isl.faces), radii_seen[0], radii_seen[-1],
               a.collar_z1 - a.collar_z0))
    return isl


# --------------------------------------------------------------------------------------- uv pack

def pack_islands(islands, pad=0.01):
    """Area-weighted shelf pack into 0..1.

    Rectangles are sized from each island's REAL world surface area and its aspect, so texel density comes out
    even instead of a long sleeve being squeezed into the same slot as a compact collar. The first version
    clamped the aspect and so handed every island a 1x1 slot stacked up to v=4.0 - a layout that is not merely
    untidy, it is outside the atlas, and the failure is invisible in a viewport render.
    """
    areas = {}
    for isl in islands:
        A = 0.0
        for f in isl.faces:
            p = [isl.verts[k] for k in f]
            for k in range(1, len(p) - 1):
                A += ((p[k] - p[0]).cross(p[k + 1] - p[0])).length * 0.5
        areas[isl.name] = max(1e-6, A)
    total = sum(areas.values())
    nat = {}
    for isl in islands:
        frac = areas[isl.name] / total
        r = max(0.12, min(10.0, isl.aspect))
        nat[isl.name] = (math.sqrt(frac * r), math.sqrt(frac / r))
    order = sorted(islands, key=lambda i: -nat[i.name][1])
    x = y = shelf = 0.0
    slots = {}
    for isl in order:
        w, h = nat[isl.name]
        if x + w > 1.0 and x > 0.0:
            x = 0.0
            y += shelf
            shelf = 0.0
        slots[isl.name] = [x, y, w, h]
        x += w
        shelf = max(shelf, h)
    extent = max(max(s[0] + s[2] for s in slots.values()), y + shelf)
    k = (1.0 - 2.0 * pad) / extent if extent > 0 else 1.0
    out = {}
    for nm, (sx, sy, sw, sh) in slots.items():
        out[nm] = (pad + sx * k, pad + sy * k, sw * k, sh * k)
    return out


# --------------------------------------------------------------------------------------- assemble

def orient_outward(isl, ref_of):
    """Force quads to wind outward, measured against the surface's own centre line.

    Not against the island centroid: a socket-like tube that folds back on itself has a centroid outside its
    own interior, and a forearm tube's centroid sits under the arm, which flagged 56 of 272 sleeve faces as
    inward. The reference has to be the line the surface wraps around - the vertical torso axis, or the arm
    bone path - because that is what 'outward' means here.
    """
    flipped = 0
    for i, f in enumerate(isl.faces):
        p = [isl.verts[k] for k in f]
        n = Vector((0.0, 0.0, 0.0))
        for k in range(len(p)):
            a0, b0 = p[k], p[(k + 1) % len(p)]
            n += Vector(((a0.y - b0.y) * (a0.z + b0.z),
                         (a0.z - b0.z) * (a0.x + b0.x),
                         (a0.x - b0.x) * (a0.y + b0.y)))
        c = sum(p, Vector((0.0, 0.0, 0.0))) / len(p)
        if n.dot(c - ref_of(c)) < 0.0:
            isl.faces[i] = tuple(reversed(f))
            isl.face_uvs[i] = list(reversed(isl.face_uvs[i]))
            flipped += 1
    return flipped


def transfer_weights(dst, sources, k=4, max_dist=0.08, max_influences=4, rep=None, label=""):
    """Copy authored skin weights from one or more rigged objects onto `dst`, by nearest-vertex distance.

    WHY DISTANCE AND NOT BONE HEAT. `docs/zombie-retopo-pipeline.md` finding 4: Blender's automatic
    weighting fails one-sided on this rig - bone heat gave left-mass 901.1 against right-mass 25.8 - and
    copying the AUTHORED weights across instead measured a ratio of 0.94. The authored weights already
    encode which bone each part of the garment belongs to, including the parts that are not near the
    surface they hang from (a pouch on the chest is `Spine1Adjust`, not `LowerBackAdjust`).

    WHY k > 1. Nearest-neighbour alone puts a torso vertex beside the armpit on the ARM's weights, which
    shears the shoulder when the arm lifts. Averaging the k nearest source vertices with an inverse-square
    weight softens that boundary the same way the authored falloff does.

    WHY A SECOND SOURCE. The garment source covers what the old garment covered. Anything the rebuild adds
    beyond it - a longer sleeve, a wider hem - falls back to the body, which is dense and continuous.
    """
    from mathutils.kdtree import KDTree

    trees = []
    for src in sources:
        if src is None:
            continue
        mw = src.matrix_world
        tree = KDTree(len(src.data.vertices))
        for i, v in enumerate(src.data.vertices):
            tree.insert(mw @ v.co, i)
        tree.balance()
        trees.append((src, mw, tree))

    if not trees:
        if rep:
            rep.say("weights: NO SOURCE FOUND - the mesh is left unweighted")
        return {"weighted": 0, "unweighted": len(dst.data.vertices), "groups": 0}

    # every group name any source uses, created once, in a stable order
    names = []
    for src, _mw, _tree in trees:
        for g in src.vertex_groups:
            if g.name not in names:
                names.append(g.name)
    for name in names:
        if dst.vertex_groups.get(name) is None:
            dst.vertex_groups.new(name=name)

    dst_mw = dst.matrix_world
    tally = {}
    unweighted = 0
    for v in dst.data.vertices:
        p = dst_mw @ v.co
        weights = {}
        used = None
        for src, src_mw, tree in trees:
            for co, idx, dist in tree.find_n(p, k):
                if dist > max_dist:
                    continue
                w = 1.0 / (dist * dist + 1e-8)
                for g in src.data.vertices[idx].groups:
                    if g.weight <= 0.0:
                        continue
                    name = src.vertex_groups[g.group].name
                    weights[name] = weights.get(name, 0.0) + w * g.weight
                used = used or src.name
            if weights:
                break
        if not weights:
            unweighted += 1
            continue
        top = sorted(weights.items(), key=lambda kv: -kv[1])[:max_influences]
        total = sum(w for _n, w in top)
        for name, w in top:
            dst.vertex_groups[name].add([v.index], w / total, "REPLACE")
        tally[used] = tally.get(used, 0) + 1

    if rep:
        rep.say("weights: %d of %d verts bound from %s, %d unweighted, %d groups, <=%d influences%s"
                % (len(dst.data.vertices) - unweighted, len(dst.data.vertices),
                   ", ".join("%s:%d" % kv for kv in tally.items()) or "nothing",
                   unweighted, len(names), max_influences,
                   "" if not label else " (%s)" % label))
    return {"weighted": len(dst.data.vertices) - unweighted, "unweighted": unweighted,
            "groups": len(names), "by_source": tally}


def bind_to_rig(obj, rig, rep=None):
    """Parent to the armature and add the modifier, so the mesh DEFORMS rather than merely owning weights.

    Weights with no armature modifier are the exact failure this project has already recorded: the object
    claims 100% weighted vertices, raises no error anywhere, and does not move when the rig poses. Parenting
    as well as the modifier because that is how `UMA_Human_Male` and `Swat Armour_M` are both set up in this
    file, and the exporter reads the modifier's target to find the armature when `--armature` is not given.
    """
    obj.parent = rig
    modifier = next((m for m in obj.modifiers if m.type == "ARMATURE"), None)
    if modifier is None:
        modifier = obj.modifiers.new("Armature", "ARMATURE")
    modifier.object = rig
    modifier.use_vertex_groups = True
    if rep:
        rep.say("bind   : parented to %s, ARMATURE modifier -> %s" % (rig.name, rig.name))
    return modifier


def main():
    a = parse_args()
    rep = Report()
    body = bpy.data.objects.get(a.body)
    rig = bpy.data.objects.get(a.rig)
    if body is None or rig is None:
        raise SystemExit("body %r or rig %r missing" % (a.body, a.rig))
    a.rig = rig
    rep.say("body   : %s, %d verts" % (body.name, len(body.data.vertices)))
    rep.say("rig    : %s, %d bones, world scale %.4f"
            % (rig.name, len(rig.data.bones), rig.matrix_world.to_scale().x))

    axis_xy = (body.matrix_world.translation.x, body.matrix_world.translation.y)
    rep.say("axis   : x %.4f y %.4f (body object origin; the body is not centred on 0)" % axis_xy)

    bvh = make_bvh(body)
    rep.say("bvh    : %d world-space polygons" % len(body.data.polygons))

    # The neck has to be known BEFORE the torso is lofted: the torso's top ring converges onto it, and the neck
    # is 0.048 m forward of the torso's centre line.
    neck_bone = rig.data.bones.get("Neck")
    if neck_bone is None:
        raise SystemExit("rig %s has no Neck bone; the torso cannot converge to it" % rig.name)
    neck_w = rig.matrix_world @ neck_bone.head_local
    rep.say("neck   : bone head at x %.4f y %.4f z %.4f (torso axis is x %.4f y %.4f)"
            % (neck_w.x, neck_w.y, neck_w.z, axis_xy[0], axis_xy[1]))
    neck_xy = (neck_w.x, neck_w.y)

    islands = [build_torso(bvh, axis_xy, neck_xy, a, rep)]
    for side in ("L", "R"):
        islands.append(build_sleeve(bvh, a, side, rep))
    if not a.collar_merge:
        islands.append(build_collar(bvh, neck_xy, a, rep))
    if a.yoke:
        islands.append(build_yoke(bvh, a, neck_xy, rep))

    if a.details_from:
        src = bpy.data.objects.get(a.details_from)
        if src is None:
            raise SystemExit("details source object %r not found" % a.details_from)
        skip = {int(x) for x in a.details_skip.split(",") if x.strip()}
        shell_vs, shell_fs = split_islands(src)[0]
        remap = {vi: i for i, vi in enumerate(shell_vs)}
        shell_verts = [src.matrix_world @ src.data.vertices[vi].co for vi in shell_vs]
        shell_polys = [tuple(remap[v] for v in src.data.polygons[fi].vertices) for fi in shell_fs]
        old_shell_bvh = BVHTree.FromPolygons([tuple(p) for p in shell_verts], shell_polys,
                                            all_triangles=False)
        new_shell_bvh = BVHTree.FromPolygons([tuple(v) for v in islands[0].verts], islands[0].faces,
                                             all_triangles=False)
        rep.say("details: from %s, skipping island(s) %s (shell and anything the rebuild replaces)"
                % (src.name, sorted(skip)))
        details = carry_details(src, skip, bvh, old_shell_bvh, new_shell_bvh, a, rep)
        islands.extend(details)
        rep.say("details: %d islands carried, %d verts, %d faces"
                % (len(details), sum(len(d.verts) for d in details), sum(len(d.faces) for d in details)))

    # Signed clearance before anything else is measured: a radius that came back too small is only detectable
    # by asking "is this point inside?", and every downstream step (orientation, UV, the report) should see the
    # final shape rather than a shape that is partly inside the body.
    for isl in islands:
        n_moved = clear_penetration(isl.verts, bvh, a.standoff)
        rep.say("clear  : %-9s %d vertex moves out of the body" % (isl.name, n_moved))

    # outward orientation, measured against each island's own centre line
    def nearest_on_path(pts, p):
        best = None
        for i in range(len(pts) - 1):
            a0, b0 = pts[i], pts[i + 1]
            ab = b0 - a0
            t = max(0.0, min(1.0, (p - a0).dot(ab) / max(1e-9, ab.length_squared)))
            q = a0 + ab * t
            d = (q - p).length
            if best is None or d < best[0]:
                best = (d, q)
        return best[1]

    for isl in islands:
        if isl.name.startswith("sleeve"):
            pts_arm = arm_path(a, isl.name[-1])
            ref_of = (lambda pts: (lambda c: nearest_on_path(pts, c)))(pts_arm)
        elif isl.name.startswith("detail") or isl.name.startswith("yoke"):
            # Props keep the winding they were authored with. An axis-based outward test is only meaningful for
            # a surface that wraps a centre line; a pouch is a closed box, so its inner faces legitimately point
            # back toward the torso and flipping them would turn the box inside out. A yoke is horizontal, so it
            # orients itself by facing up.

            continue
        else:
            ref_of = (lambda ax: (lambda c: Vector((ax[0], ax[1], c.z))))(axis_xy)
        n = orient_outward(isl, ref_of)
        rep.say("orient : %-9s %d of %d faces reversed to face out" % (isl.name, n, len(isl.faces)))

    placed = pack_islands(islands)
    rep.say("uv     : island slots (x, y, w, h) in 0..1")
    for isl in islands:
        x, y, w, h = placed[isl.name]
        rep.say("         %-9s %.3f %.3f  %.3f x %.3f" % (isl.name, x, y, w, h))

    verts = []
    faces = []
    loop_uvs = []
    for isl in islands:
        off = len(verts)
        verts.extend(isl.verts)
        px, py, pw, ph = placed[isl.name]
        for f, fuv in zip(isl.faces, isl.face_uvs):
            faces.append(tuple(k + off for k in f))
            for (u, v) in fuv:
                loop_uvs.append((px + u * pw, py + v * ph))

    me = bpy.data.meshes.new(a.name)
    # EVERY vertex above is in world metres, because that is the only frame the body's measurements are in.
    # The object's matrix is the body's, and that matrix carries a 0.01 SCALE (the UMA armature's), so storing
    # world coords straight into the mesh data puts the garment at 1/100 size - a 1.5 cm shell inside the
    # pelvis, which renders as "the garment is missing" rather than as anything obviously wrong. The pipeline
    # stores `body_matrix^-1 @ placed` for the same reason; do the inverse here, once, at the end.
    minv = body.matrix_world.inverted()
    me.from_pydata([tuple(minv @ v) for v in verts], [], faces)
    me.update()
    if len(me.loops) == len(loop_uvs):
        uvl = me.uv_layers.new(name="UVMap")
        for i, uv in enumerate(loop_uvs):
            uvl.data[i].uv = uv
        if loop_uvs:
            us = [d.uv[0] for d in uvl.data]
            vs = [d.uv[1] for d in uvl.data]
            inside = sum(1 for u, v in zip(us, vs) if -0.001 <= u <= 1.001 and -0.001 <= v <= 1.001)
            rep.say("uv     : %d loop uvs assigned, u %.3f..%.3f v %.3f..%.3f, %.1f%% inside [0,1]"
                    % (len(us), min(us), max(us), min(vs), max(vs), 100.0 * inside / len(us)))
        else:
            rep.say("uv     : 0 loop uvs assigned")
    else:
        # NO layer is written on this branch. A UV layer whose every loop sits at (0, 0) is not a UV map - it
        # samples one texel of whatever map it is given - and every UV gate in this family only tests
        # len(mesh.uv_layers) > 0, so a placeholder layer would pass those gates while carrying no unwrap at all.
        # The mesh SHOULD carry one "UVMap" layer holding the 0..1 island slots pack_islands() produced; a
        # loop/uv count mismatch means there is no such map to write, and the report says so plainly.
        rep.say("uv     : MISMATCH loops %d vs uvs %d - NO uv layer written (mesh should carry a UVMap "
                "with the 0..1 island slots)" % (len(me.loops), len(loop_uvs)))
    for p in me.polygons:
        p.use_smooth = True

    # a material has to exist or the object renders untextured white and reads as a bug, not as a blank canvas
    mat = bpy.data.materials.new(a.name + "_Placeholder")
    mat.use_nodes = True
    me.materials.append(mat)

    obj = bpy.data.objects.new(a.name, me)
    bpy.context.scene.collection.objects.link(obj)
    obj.matrix_world = body.matrix_world.copy()
    bpy.context.view_layer.update()

    # SKINNING. The geometry is final, so bind it now rather than leaving it for "the pipeline": an item with
    # no groups imports as a rigid prop and cannot be worn, and the old build proved that an empty group per
    # bone looks done in the outliner while binding nothing.
    if a.weights_from:
        sources = [bpy.data.objects.get(n) for n in (a.weights_from, a.weights_body) if n]
        sources = [s for s in sources if s is not None and len(s.vertex_groups) > 0]
        missing = [n for n in (a.weights_from, a.weights_body) if n and bpy.data.objects.get(n) is None]
        if missing:
            rep.say("weights: WARNING source object(s) not in this file: %s" % missing)
        transfer_weights(obj, sources, k=a.weights_k, max_dist=a.weights_max_dist,
                         max_influences=a.weights_influences, rep=rep)
        bind_to_rig(obj, rig, rep)
        influences = {}
        for v in obj.data.vertices:
            n_inf = sum(1 for g in v.groups if g.weight > 0.0)
            influences[n_inf] = influences.get(n_inf, 0) + 1
        rep.say("weights: influences/vertex %s"
                % {str(kk): influences[kk] for kk in sorted(influences)})

    rep.say("mesh   : %d verts, %d faces, %d islands" % (len(verts), len(faces), len(islands)))
    q = sum(1 for f in faces if len(f) == 4)
    rep.say("topology: %d quads, %d tris (%d%% quads)" % (q, len(faces) - q, int(100.0 * q / len(faces))))

    out = os.path.abspath(a.out)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    rep.say("saved  : %s (%d bytes)" % (out, os.path.getsize(out)))
    rep.write(a.report)


main()
