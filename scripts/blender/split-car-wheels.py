"""Split a car into its body and four wheels, by classifying its connected components.

WHY THIS IS PART-BASED RATHER THAN A GEOMETRIC CUT. Two ways to find wheels in a car mesh:

    cut a cylinder around each axle line    works on a fused shell, but it cuts whatever else is inside
                                            that cylinder - suspension, arch liner, brake lines, and on a
                                            fused mesh it slices a clean circle out of the fender.
    classify connected components           exact: a part either is a wheel or is not, and the cut never
                                            crosses a face. Only works when the wheels are separate shells.

Meshy and most AI-generated cars build parts as separate overlapping closed volumes, which is the
part-based case - measured on the Sedan, 53 components with the four tyres, four hubs and two axle
assemblies each cleanly separate. So parts are the primary route, and the geometric fallback is NOT
implemented here; a mesh that fails part-based detection says so instead of guessing.

THE AXLE TRAP, which is what a naive proximity test gets wrong. The Sedan's two axle assemblies have their
XZ centre 7 mm from a tyre's XZ centre - closer than some genuine wheel parts - because they run across the
car. A test on distance-in-the-wheel-plane alone therefore swallows both axles into the wheels, and the car
falls apart the moment a wheel rotates. The gate that excludes them is the part's extent ALONG THE AXLE
AXIS: a wheel is thin along its axle, an axle assembly spans the vehicle.

Orientation is derived, not assumed. Up is Z (Blender is always Z-up). Forward is whichever horizontal
axis is longer; the axle axis is the other one. That holds for a car modelled nose-along-X (the Sedan) and
for the usual nose-along-Y convention without a flag.

Usage:
    blender -b --factory-startup --python split-car-wheels.py -- ^
        --blend <in.blend> --object Sedan --out <out.blend> ^
        [--dry-run] [--radius-factor 1.10] [--body-name Sedan_Body] [--wheel-prefix Sedan_Wheel] ^
        [--weld 0.0] [--report <path.txt>]
"""
import argparse
import json
import os
import sys

import bmesh
import bpy
from mathutils import Vector

STATE = {"report": {}}


def log(m):
    print("[split] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="split-car-wheels")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--dry-run", dest="dry_run", action="store_true")
    p.add_argument("--radius-factor", dest="radius_factor", type=float, default=1.10,
                   help="wheel capture radius as a multiple of the tyre radius")
    p.add_argument("--axle-gate", dest="axle_gate", type=float, default=0.25,
                   help="a part wider than this fraction of the vehicle's width is treated as spanning")
    p.add_argument("--axle-cut", dest="axle_cut", type=float, default=1.35,
                   help="half-width of the cut window along the axle, as a multiple of the tyre's own "
                        "half-width; only applies to spanning parts")
    p.add_argument("--cut-radius", dest="cut_radius", type=float, default=1.10,
                   help="radius of the geometric cut as a multiple of the TYRE radius. Deliberately "
                        "separate from --radius-factor: see the note on the cut test")
    p.add_argument("--min-fragment-faces", dest="min_fragment_faces", type=int, default=6,
                   help="drop disconnected slivers smaller than this from a wheel (0 = keep everything)")
    p.add_argument("--body-name", dest="body_name", default=None)
    p.add_argument("--wheel-prefix", dest="wheel_prefix", default=None)
    p.add_argument("--front-sign", dest="front_sign", default="auto",
                   help="auto (default, overhang heuristic), + or - along the forward axis")
    p.add_argument("--layout", default="auto",
                   help="auto (try 4-wheel, then 2-wheel), car, or bike")
    p.add_argument("--weld", type=float, default=0.0, help="merge-by-distance first (0 = off)")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def connected_parts(bm, mw):
    """Union-find over vertices -> list of face groups with shape stats."""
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

    groups = {}
    for f in bm.faces:
        groups.setdefault(find(f.verts[0].index), []).append(f)

    parts = []
    for faces in groups.values():
        pts = [mw @ v.co for f in faces for v in f.verts]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        parts.append({"faces": faces, "lo": lo, "hi": hi, "size": hi - lo, "centre": (lo + hi) * 0.5,
                      "tris": sum(len(f.verts) - 2 for f in faces)})
    parts.sort(key=lambda p: p["tris"], reverse=True)
    return parts


def disc_score(size, axle, up):
    """How much this part looks like a wheel: round in the two non-axle axes, thin along the axle."""
    spans = sorted((size[i] for i in range(3) if i != axle), reverse=True)
    roundness = spans[1] / spans[0] if spans[0] > 1e-9 else 0.0
    thinness = 1.0 - (size[axle] / spans[0] if spans[0] > 1e-9 else 1.0)
    return max(roundness, 0.0) * max(thinness, 0.0)


# A part must score at least this to be considered wheel-shaped at all.
DISC_FLOOR = 0.5


def pick_tyre(group):
    """The wheel in a group: disc-like AND large. NEITHER TEST ALONE IS ENOUGH, and both were tried.

        most triangles only   measured on the Harley, this picked a 538-triangle BLOB with a Y extent of
                              0.18 over the real 518-triangle wheel beside it, whose Y extent is 0.057.
                              The blob is not a wheel - it is a fork/pannier mass - and the radii came out
                              0.178 against 0.095, which is what exposed it.
        disc score only       measured on the Black_Jeep, the top-scoring part in two of the four quadrants
                              was an 8-TRIANGLE scrap, because a tiny triangle is trivially round and thin.
                              That put two wheel centres at |y| = 0.42 instead of 0.73.

    Requiring both - disc-like, then the largest of those - satisfies every case measured so far: the
    Sedan's tyre (0.66) over its hub (0.86, higher score but far fewer triangles), the Jeep's tyre (0.66)
    over its 8-triangle scrap, and the Harley's true wheels (0.746 and above) over the blobs (0.391).
    """
    discy = [c for c in group if c["score"] >= DISC_FLOOR]
    return max(discy or group, key=lambda c: c["part"]["tris"])


def set_origin(obj, world_point):
    """Move an object's origin to a world-space point WITHOUT moving its geometry.

    WHY THE WHEELS NEED THIS AND WHY IT IS NOT COSMETIC. `build()` gives every part the source object's
    matrix so the pieces stay where they were, which leaves all five origins stacked at the car's origin.
    Measured on the Sedan: each wheel's bounding-box centre sits 1.37-1.50 m from its own origin. A wheel
    whose origin is at the car's centre does not rotate about its axle - it orbits the car - so the asset
    looks correct in every still frame and is unusable the moment a wheel turns.

    Done by shifting the vertices by the negated delta and then moving the origin onto the target, which
    leaves world positions untouched: the shift cancels the translation exactly, for any object matrix.
    """
    m = obj.matrix_world.copy()
    delta = world_point - m.translation
    local_shift = m.to_3x3().inverted() @ (-delta)
    for v in obj.data.vertices:
        v.co += local_shift
    m.translation = world_point
    obj.matrix_world = m
    obj.data.update()


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)
    obj = bpy.data.objects.get(opts.object)
    if obj is None or obj.type != "MESH":
        raise SystemExit("mesh object %r not found in %s" % (opts.object, opts.blend))

    mw = obj.matrix_world.copy()
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    before_faces = len(bm.faces)

    if opts.weld > 0:
        bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=opts.weld)
        log("welded: faces %d -> %d" % (before_faces, len(bm.faces)))

    parts = connected_parts(bm, mw)
    lo = Vector((min(p["lo"][i] for p in parts) for i in range(3)))
    hi = Vector((max(p["hi"][i] for p in parts) for i in range(3)))
    span = hi - lo
    centre = (lo + hi) * 0.5

    # Orientation: up is Z; forward is the longer horizontal axis; the axle is the other horizontal one.
    up = 2
    horiz = [0, 1]
    forward = horiz[0] if span[horiz[0]] >= span[horiz[1]] else horiz[1]
    axle = horiz[1] if forward == horiz[0] else horiz[0]

    log("object %r verts=%d faces=%d parts=%d" % (obj.name, len(bm.verts), len(bm.faces), len(parts)))
    log("bounds size=(%.4f, %.4f, %.4f)  up=%s  forward=%s  axle=%s"
        % (span.x, span.y, span.z, "XYZ"[up], "XYZ"[forward], "XYZ"[axle]))
    rep.update({"parts": len(parts), "span": [round(v, 4) for v in span],
                "up": "XYZ"[up], "forward": "XYZ"[forward], "axle": "XYZ"[axle]})

    low_cut = lo[up] + span[up] * 0.45
    out_cut = span[axle] * 0.15
    wide_cut = span[axle] * opts.axle_gate

    # --- candidates: low, and either outboard (car) or not (bike), not spanning the axle.
    # The largest part is excluded up front: it is the body by definition, and on a mesh where the body
    # happens to be low (a flat floor pan) it would otherwise win a quadrant.
    #
    # THE OUTBOARD GATE IS WHAT SEPARATES A CAR FROM A MOTORCYCLE, and it is not a tuning value. A car's
    # wheels are the only low geometry far from the centreline; a bike's are ON the centreline, so the same
    # test that finds one actively excludes the other. Measured on the Harley: its two wheels are 0.25 m
    # discs at |y| = 0.002 and 0.052, both inside the outboard threshold, so the car layout reports zero
    # candidates on a mesh whose wheels are perfectly clean and separate.
    body_part = parts[0]
    layout = (opts.layout or "auto").lower()

    def build_candidates(require_outboard):
        out = []
        for i, p in enumerate(parts):
            if p is body_part:
                continue
            if p["centre"][up] >= low_cut:
                continue
            if require_outboard and abs(p["centre"][axle] - centre[axle]) <= out_cut:
                continue
            if p["size"][axle] > wide_cut:
                continue
            out.append({"index": i, "part": p, "score": disc_score(p["size"], axle, up)})
        return out

    def group_wheels(cands, mode):
        """car = four quadrants; bike = two halves along the forward axis only."""
        found = {}
        for c in cands:
            ct = c["part"]["centre"]
            key = (ct[forward] > centre[forward], ct[axle] > centre[axle]) if mode == "car" \
                else (ct[forward] > centre[forward],)
            found.setdefault(key, []).append(c)
        return found

    # ---------------------------------------------------------------------------------------------
    # CHOOSING THE LAYOUT. Four groups is NOT sufficient evidence of a four-wheel vehicle, and getting
    # this wrong is worse than failing: the Harley (a motorcycle) produced four plausible-looking
    # "wheels" from panniers and fork legs, at y = +-0.27, with radii of 0.179 and 0.096. A vehicle does
    # not have front wheels nearly twice the size of its rear ones, so the RADII are the evidence that
    # four groups were a coincidence - and the layout is only accepted if they agree.
    #
    # This is the same class of mistake as the Black_Jeep's wheel centres landing at |y| = 0.675 and 0.421:
    # a shape test that passes while the answer is wrong, caught only by a consistency check on the result.
    # ---------------------------------------------------------------------------------------------
    chosen = None
    for mode in (["car", "bike"] if layout == "auto" else [layout]):
        cands = build_candidates(mode == "car")
        groups = group_wheels(cands, mode)
        want = 4 if mode == "car" else 2
        note = ""
        ok = len(groups) == want
        if ok:
            radii = []
            for g in groups.values():
                t = pick_tyre(g)
                radii.append(max(t["part"]["size"][i] for i in range(3) if i != axle) * 0.5)
            # THE TOLERANCE DEPENDS ON THE LAYOUT, because the two vehicles make different promises.
            # A car's four wheels are the same size by design, so a 25% spread means the group is not four
            # wheels. A MOTORCYCLE'S ARE NOT: a cruiser's front wheel is routinely larger than its rear, and
            # the Harley measures 0.186 against 0.147 - a 26.5% spread that a car's tolerance rejects by
            # 1.5%. Measured: with the tight tolerance the bike layout was thrown away and the whole split
            # failed, on a mesh whose two wheels are clean, separate and correctly centred.
            limit = 1.25 if mode == "car" else 1.50
            if min(radii) > 0 and max(radii) > min(radii) * limit:
                ok = False
                note = ("  REJECTED - tyre radii inconsistent (%.2fx, limit %.2fx): %s"
                        % (max(radii) / min(radii), limit, [round(r, 4) for r in radii]))
        log("layout %-4s: %d candidate part(s), %d of %d wheel group(s)%s"
            % (mode, len(cands), len(groups), want, note))
        if ok:
            chosen = (mode, cands, groups)
            break
        # On rejection, show what each group actually holds. A bare "inconsistent radii" says a layout is
        # wrong but not WHICH part was picked, and the fix is almost always that some other part in the
        # group has more triangles than the wheel does.
        for key, g in sorted(groups.items(), key=lambda kv: str(kv[0])):
            for c in sorted(g, key=lambda c: c["part"]["tris"], reverse=True)[:3]:
                p = c["part"]
                log("    group %-14s tris=%-5d centre=(%7.4f,%7.4f,%7.4f) size=(%6.4f,%6.4f,%6.4f)"
                    % (str(key), p["tris"], p["centre"].x, p["centre"].y, p["centre"].z,
                       p["size"].x, p["size"].y, p["size"].z))

    if chosen is None:
        rep["ok"] = False
        rep["error"] = "no layout matched"
        log("FAIL: neither a 4-wheel nor a 2-wheel layout could be resolved - not splitting.")
        log("      This mesh is probably a single fused shell; the part-based route does not apply.")
        log("      Fall back to a geometric cut, or split it by hand.")
        bm.free()
        return

    mode, candidates, quadrants = chosen
    rep["layout"] = mode
    log("chosen layout: %s%s" % (mode, "  (auto-detected)" if layout == "auto" else ""))
    for c in sorted(candidates, key=lambda c: c["score"], reverse=True)[:8]:
        p = c["part"]
        log("  part %-3d tris=%-5d centre=(%7.4f,%7.4f,%7.4f) size=(%6.4f,%6.4f,%6.4f) disc=%.3f"
            % (c["index"], p["tris"], p["centre"].x, p["centre"].y, p["centre"].z,
               p["size"].x, p["size"].y, p["size"].z, c["score"]))

    # --- WHICH END IS THE FRONT IS A HEURISTIC, AND IT IS REPORTED AS ONE.
    #
    # A raw mesh carries no arrow saying which way the car points, and getting this wrong is not cosmetic:
    # front wheels are the steered ones, so a swapped pair breaks steering, and it fails silently because
    # both ends look like wheels. The measurement used is overhang - a car's front axle sits closer to its
    # nose than its rear axle sits to its tail. Measured on the Sedan: 0.183 front against 0.221 rear, so
    # the front is the -X end. (Confirmed independently: rendering from inside the cabin looking -X shows
    # the headlights and grille.)
    #
    # It is a heuristic because it is not universal - a mid-engined car or a van can invert it - so the
    # resolved answer is logged with its numbers and `--front-sign` overrides it.
    def side_axle(positive):
        vals = [c["part"]["centre"][forward] for k, g in quadrants.items() if k[0] == positive for c in g]
        return sum(vals) / len(vals) if vals else centre[forward]

    axle_pos, axle_neg = side_axle(True), side_axle(False)
    overhang_pos = abs(hi[forward] - axle_pos)
    overhang_neg = abs(axle_neg - lo[forward])

    if opts.front_sign == "auto":
        front_positive = overhang_pos < overhang_neg
        log("front/rear by overhang: +side %.4f vs -side %.4f -> front is the %s end"
            % (overhang_pos, overhang_neg, "+" if front_positive else "-"))
    else:
        front_positive = opts.front_sign == "+"
        log("front/rear forced by --front-sign %s" % opts.front_sign)
    log("  (override with --front-sign + or - if the car points the other way)")
    rep["overhang"] = {"plus": round(overhang_pos, 4), "minus": round(overhang_neg, 4)}
    rep["front_positive"] = front_positive

    wheels = []
    for key, group in sorted(quadrants.items(),
                             key=lambda kv: (not kv[0][0], kv[0][1] if len(kv[0]) > 1 else False)):
        positive = key[0]
        right = key[1] if len(key) > 1 else None
        # BOTH centre and radius come from the TYRE - the most-tessellated part in the quadrant.
        #
        # This took three attempts, and the two rejected designs are worth recording because each looked
        # reasonable and each failed on a real car:
        #
        #   1. both from the highest DISC SCORE. Measured on the Sedan: the hub scores 0.86 against the
        #      tyre's 0.66 - a hub is thinner and rounder - so the radius came out 0.024 against the tyre's
        #      0.065. It still caught the tyre only because hub and tyre are concentric.
        #   2. centre from the disc score, radius from the most-tessellated part. That fixed the Sedan, then
        #      failed on the Black_Jeep: the disc-score winner for two of its four wheels was an 8-triangle
        #      scrap inboard of the wheel, putting those centres at y=+-0.42 instead of +-0.73. The split
        #      would have cut the wheels out of the wrong place entirely, and it reported four wheels found.
        #
        # A tyre is the biggest part of a wheel by a wide margin - 530-556 tris against 8-96 for everything
        # else here - and its bounding-box centre IS the wheel centre. One part, one answer, no disagreement
        # possible between the two values that define the capture volume.
        tyre = pick_tyre(group)
        radius = max(tyre["part"]["size"][i] for i in range(3) if i != axle) * 0.5
        front = (positive == front_positive)
        prefix = opts.wheel_prefix or "%s_Wheel" % opts.object
        # A bike has a front and a rear and no left or right, so naming it FL/FR/RL/RR would invent a
        # distinction the vehicle does not have.
        if mode == "car":
            name = "%s_%s%s" % (prefix, "F" if front else "R", "R" if right else "L")
        else:
            name = "%s_%s" % (prefix, "Front" if front else "Rear")
        wheels.append({"name": name, "centre": tyre["part"]["centre"], "radius": radius,
                       "capture": radius * opts.radius_factor, "quadrant": (front, right),
                       "tyre_tris": tyre["part"]["tris"], "hub_tris": tyre["part"]["tris"],
                       # Half-width of the geometric cut window along the axle, used only for parts that
                       # SPAN the vehicle. Taken from the tyre's own axle extent: the hub and spokes sit
                       # within the tyre's width, so a window a little wider than the tyre takes them and
                       # leaves the beam.
                       "axle_half": tyre["part"]["size"][axle] * 0.5 * opts.axle_cut,
                       # The cut uses the TYRE radius, NOT `capture`. `capture` is wider than the tyre
                       # (`--radius-factor`, default 1.10) so that loose parts near a wheel (caliper, hub
                       # cap) are picked up whole - but using that same radius to CUT a spanning part
                       # reaches past the tyre's silhouette and drags slices of the axle beam out with the
                       # wheel. Measured: the first cut produced a correct tyre and rim wearing four flat
                       # shards of beam sticking out past the tread. What is inside the tyre is the wheel;
                       # what is outside it is the car.
                       "cut_radius": radius * opts.cut_radius})
        log("wheel %-22s centre=(%7.4f,%7.4f,%7.4f) radius=%.4f capture=%.4f (tyre %d tris)"
            % (name, tyre["part"]["centre"].x, tyre["part"]["centre"].y, tyre["part"]["centre"].z,
               radius, radius * opts.radius_factor, tyre["part"]["tris"]))

    # --- LAYOUT SANITY CHECK. What "a plausible set of wheels" means depends on the layout, and the check
    # has to know which one it is looking at or it reports false problems on a perfectly good split.
    #
    # The car version would have caught the Black_Jeep failure immediately - its reported centres were at
    # |y| = 0.675, 0.421, 0.422, 0.675, which is not two mirrored pairs - while the run otherwise reported a
    # clean, plausible "4 of 4 wheels found".
    problems = []
    if mode == "car":
        front_pair = [w for w in wheels if w["quadrant"][0]]
        rear_pair = [w for w in wheels if not w["quadrant"][0]]
        for label, pair in (("front", front_pair), ("rear", rear_pair)):
            if len(pair) != 2:
                problems.append("%s pair has %d wheel(s)" % (label, len(pair)))
                continue
            offs = [abs(w["centre"][axle]) for w in pair]
            if max(offs) > 0:
                skew = abs(offs[0] - offs[1]) / max(offs)
                if skew > 0.10:
                    problems.append("%s pair is not mirrored: |%s| = %.4f vs %.4f (%.0f%% off)"
                                    % (label, "XYZ"[axle], offs[0], offs[1], skew * 100))
        if len(front_pair) == 2 and len(rear_pair) == 2:
            fx = sum(w["centre"][forward] for w in front_pair) / 2.0
            rx = sum(w["centre"][forward] for w in rear_pair) / 2.0
            if abs(fx - rx) < span[forward] * 0.15:
                problems.append("front and rear axles are only %.3f apart on a %.3f long vehicle"
                                % (abs(fx - rx), span[forward]))
    else:
        # A motorcycle's two wheels are INLINE: far apart along the vehicle and both on the centreline. The
        # car check's "mirrored pair" test is meaningless here - a pair of one - and its absence is exactly
        # why the layout had to be a parameter rather than a guess.
        if len(wheels) != 2:
            problems.append("%d wheels for a two-wheel layout" % len(wheels))
        else:
            a, b = wheels
            sep = abs(a["centre"][forward] - b["centre"][forward])
            if sep < span[forward] * 0.35:
                problems.append("the two wheels are only %.3f apart on a %.3f long vehicle"
                                % (sep, span[forward]))
            for w in wheels:
                off = abs(w["centre"][axle] - centre[axle])
                if off > span[axle] * 0.25:
                    problems.append("%s sits %.3f off the centreline - a bike's wheels are inline"
                                    % (w["name"], off))
    if problems:
        for pr in problems:
            log("WARNING wheel layout looks wrong: %s" % pr)
        rep["layout_problems"] = problems
    else:
        # A layout-NEUTRAL success line. The wheelbase is the same quantity either way - the distance
        # between the outermost wheel positions along the vehicle - so it needs no branch. The previous
        # version of this line named `front_pair`, which only exists in the car path, and it raised
        # UnboundLocalError on the first motorcycle.
        xs = sorted(w["centre"][forward] for w in wheels)
        log("wheel layout check: %d wheel(s) resolved, all radii consistent, wheelbase %.4f"
            % (len(wheels), xs[-1] - xs[0]))

    # A wheel radius is a property of the CAR, so all four should be close. A large spread means the tyre
    # was mis-identified on one corner, which is worth saying out loud rather than shipping four differently
    # sized capture radii.
    radii = [w["radius"] for w in wheels]
    if max(radii) > min(radii) * 1.25:
        log("WARNING wheel radii are inconsistent: %s - the tyre pick is suspect on at least one corner"
            % [round(r, 4) for r in radii])
        rep["radius_warning"] = [round(r, 4) for r in radii]

    # --- assign geometry to wheels. THIN parts are taken whole; SPANNING parts are CUT.
    #
    # This started as whole-part assignment with a gate that excluded anything wider than a quarter of the
    # vehicle. That was wrong, and the failure is worth recording because it looked completely fine in
    # every measurement: the Sedan's axle assembly is ONE connected part that runs the full 1.5 m width,
    # and its two ENDS are the hub and spoke assemblies. Gating the whole part put the rims on the BODY, so
    # the split produced four bare tyres with a hole straight through each one, and the car kept its spokes.
    # Every count looked right - 690 tris per wheel, 4 wheels found, axles on the body - because the counts
    # never asked WHAT was in the wheel. Rendering one object in isolation is what showed it.
    #
    # So a spanning part is now cut geometrically. The capture region is a proper cylinder: within
    # `capture` of the wheel centre in the plane perpendicular to the axle, AND within `axle_half` along
    # the axle. An earlier attempt at the cut used the perpendicular distance alone, which captures the
    # ENTIRE axle beam - the beam's cross-section is small and sits right on the axle line - so the
    # along-axle window is what separates "the hub at this corner" from "the rod between the wheels".
    face_owner = [None] * len(bm.faces)
    whole, cut_faces, cut_parts = 0, 0, 0

    # World-space vertex positions, computed once. The tests below are per-VERTEX, so recomputing the
    # matrix multiply inside the loops would dominate the run on a 29k-triangle car.
    mwv = [mw @ v.co for v in bm.verts]

    def inside(c, w, limit):
        radial = sum(((c[a] - w["centre"][a]) ** 2) for a in range(3) if a != axle) ** 0.5
        return radial <= limit and abs(c[axle] - w["centre"][axle]) <= w["axle_half"]

    for p in parts:
        vids = sorted({v.index for f in p["faces"] for v in f.verts})

        # A part is taken WHOLE only if ALL of it fits inside a wheel's capture volume.
        #
        # The rule used to be "the part's centroid is near a wheel", which is the same mistake as testing a
        # face by its centroid and fails the same way: a big part passes on the position of its middle.
        # Measured on the Black_Jeep - 400 parts, many of them fender flares and suspension arms sitting
        # right beside a wheel - that handed 2,500-3,400 triangles to each wheel against a 530-triangle
        # tyre, so flares and suspension would have rotated with the wheels. Requiring the whole part to fit
        # is size-independent and needs no threshold.
        target = None
        for w in wheels:
            if vids and all(inside(mwv[i], w, w["capture"]) for i in vids):
                target = w
                break
        if target is not None:
            for f in p["faces"]:
                face_owner[f.index] = target
            whole += 1
            continue

        # Otherwise CUT it: a face joins a wheel only if EVERY ONE OF ITS VERTICES is inside.
        #
        # Testing the face centroid instead lets a big triangle through whenever its middle lands inside the
        # wheel while its corners are outside - and axle geometry is chunky, so those faces are large. The
        # result was a correct tyre and rim wearing flat shards of beam past the tread: the wheel measured
        # 0.65 m tall against the tyre's 0.55. A ragged seam inside the arch is invisible; a shard is not.
        touched = False
        for f in p["faces"]:
            hit = None
            for w in wheels:
                if all(inside(mwv[v.index], w, w["cut_radius"]) for v in f.verts):
                    hit = w
                    break
            face_owner[f.index] = hit
            if hit is not None:
                cut_faces += 1
                touched = True
        if touched:
            cut_parts += 1

    log("assignment: %d part(s) fit a wheel whole, %d part(s) CUT (%d faces moved to wheels)"
        % (whole, cut_parts, cut_faces))
    if cut_parts and cut_faces == 0:
        log("WARNING %d part(s) were cut but produced no faces - the axle window may be too narrow, and "
            "the rims are probably still on the body" % cut_parts)
        rep["cut_warning"] = True

    # --- DEBURR. A wheel picks up small disconnected slivers that sit inside its capture volume without
    # being part of the wheel - measured on the Black_Jeep, a few faces of fender flare floating beside the
    # tyre. They are invisible in a still frame and obvious the moment the wheel turns, because they rotate
    # with it. Connectivity within each wheel's own faces is what separates them: a lug nut or a valve stem
    # is joined to the rim, a sliver of flare is joined to nothing.
    #
    # A face-count floor, not a size floor, because a stray sliver of a large panel can be physically big
    # while being a handful of triangles - which is exactly what the flare fragment was.
    dropped_faces = 0
    if opts.min_fragment_faces > 0:
        for w in wheels:
            mine = [f for f in bm.faces if face_owner[f.index] is w]
            if not mine:
                continue
            parent_v = {}

            def vfind(a):
                while parent_v[a] != a:
                    parent_v[a] = parent_v[parent_v[a]]
                    a = parent_v[a]
                return a

            for f in mine:
                for v in f.verts:
                    parent_v.setdefault(v.index, v.index)
                first = f.verts[0].index
                for v in f.verts[1:]:
                    ra, rb = vfind(first), vfind(v.index)
                    if ra != rb:
                        parent_v[rb] = ra
            groups = {}
            for f in mine:
                groups.setdefault(vfind(f.verts[0].index), []).append(f)
            if len(groups) <= 1:
                continue
            biggest = max(len(g) for g in groups.values())
            for g in groups.values():
                if len(g) < opts.min_fragment_faces and len(g) < biggest:
                    for f in g:
                        face_owner[f.index] = None
                    dropped_faces += len(g)
        if dropped_faces:
            log("deburr: dropped %d sliver face(s) that were inside a wheel but not part of it"
                % dropped_faces)
        rep["deburr_faces"] = dropped_faces

    counts = {w["name"]: 0 for w in wheels}
    counts["BODY"] = 0
    tris = {k: 0 for k in counts}
    for f in bm.faces:
        key = face_owner[f.index]["name"] if face_owner[f.index] else "BODY"
        counts[key] += 1
        tris[key] += len(f.verts) - 2
    log("faces     : %s" % counts)
    log("triangles : %s" % tris)
    rep["assignment"] = counts
    rep["tris"] = tris
    rep["cut_parts"] = cut_parts
    rep["cut_faces"] = cut_faces
    total_wheel_tris = sum(tris[w["name"]] for w in wheels)
    if total_wheel_tris == 0:
        rep["ok"] = False
        rep["error"] = "no geometry was captured by any wheel"
        log("FAIL: no geometry captured by any wheel - not splitting.")
        bm.free()
        return
    log("wheel geometry = %d tris of %d (%.1f%%)"
        % (total_wheel_tris, sum(tris.values()), 100.0 * total_wheel_tris / max(sum(tris.values()), 1)))

    rep.update({"wheels": [{"name": w["name"], "centre": [round(v, 4) for v in w["centre"]],
                           "radius": round(w["radius"], 4)} for w in wheels],
               "ok": True})

    if opts.dry_run:
        log("--dry-run: nothing written")
        bm.free()
        return

    # --- build the output objects. Faces are moved by deleting from a COPY OF `bm`, never from
    # `obj.data`: when --weld ran, `bm` no longer matches the mesh datablock, and a delete-by-index
    # against `obj.data` would then remove the wrong faces. Copying `bm` also preserves face order and
    # indices exactly, which is what the `keep_flags` lists are indexed by.
    # EVERY slot, in order: `bm2.to_mesh()` keeps each face's own `material_index`, so appending only slot 0
    # would leave every face that used another slot pointing at the wrong material or past the end of the
    # list. With the full list copied, the indices the faces already carry resolve to what they used to be.
    src_mats = list(obj.data.materials)
    bm.faces.ensure_lookup_table()

    def build(name, keep_flags, origin=None):
        bm2 = bm.copy()
        bm2.faces.ensure_lookup_table()
        drop = [bm2.faces[f.index] for f, keep in zip(bm.faces, keep_flags) if not keep]
        if drop:
            bmesh.ops.delete(bm2, geom=drop, context="FACES")
        loose = [v for v in bm2.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm2, geom=loose, context="VERTS")
        me = bpy.data.meshes.new(name)
        bm2.to_mesh(me)
        bm2.free()
        for m in src_mats:
            me.materials.append(m)
        new = bpy.data.objects.new(name, me)
        new.matrix_world = mw
        for coll in obj.users_collection:
            coll.objects.link(new)
        # A wheel's origin goes on its own axle; the body keeps the car's origin.
        if origin is not None:
            set_origin(new, origin)
        log("  built %-24s faces=%-6d verts=%-6d origin=(%7.3f,%7.3f,%7.3f)"
            % (name, len(me.polygons), len(me.vertices),
               new.matrix_world.translation.x, new.matrix_world.translation.y,
               new.matrix_world.translation.z))
        return new

    built = []
    body_name = opts.body_name or "%s_Body" % opts.object
    built.append(build(body_name, [face_owner[f.index] is None for f in bm.faces]))
    for w in wheels:
        built.append(build(w["name"],
                           [face_owner[f.index] is not None
                            and face_owner[f.index]["name"] == w["name"] for f in bm.faces],
                           origin=w["centre"]))

    # Remove the original only after every replacement exists, so a failure part-way leaves the file usable.
    bpy.data.objects.remove(obj, do_unlink=True)
    bm.free()

    rep["built"] = [(o.name, len(o.data.polygons)) for o in built]
    os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    log("SAVED %s (%.1f MB) with %d objects" % (opts.out, os.path.getsize(opts.out) / 1024 / 1024,
                                                len(built)))
    log("DONE_SPLIT")


def main():
    opts = parse_opts()
    run(opts)
    path = opts.report or (os.path.splitext(opts.out)[0] + ".split.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    print("[split] report: %s" % path)


main()
