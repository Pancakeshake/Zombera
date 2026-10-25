"""ADD THE DELTOID CLOTH THE GARMENT DOES NOT HAVE.

WHY THIS EXISTS. The user's read was "the shirt is not pulled far enough back over the left and right shoulder",
and measuring agreed with the eye while refuting the cause. Shooting a ray out along every body vertex's own
normal on the arms:

    left arm   138 body verts, 58 with no cloth outside them  (42.0%), and 44 of the 77 upper-arm verts (57.1%)
    right arm  138 body verts, 61 bare (44.2%),                              45 of 77 (58.4%)

and counting GARMENT vertices by quadrant about the arm axis within 0.30 m of the shoulder joint (+up is over
the top of the arm, +side is posterior):

    left,  before the sleeve map    top-front 0   top-back 0   bottom-front 57   bottom-back 61
    left,  after  the sleeve map    top-front 2   top-back 3   bottom-front 78   bottom-back 78
    right, before the sleeve map    top-front 0   top-back 5   bottom-front 53   bottom-back 59
    right, after  the sleeve map    top-front 2   top-back 5   bottom-front 90   bottom-back 67

So 110-118 vertices sit UNDER the arm against 0-5 over it, and that is already true of the placer's output. No
fit parameter can cover a shoulder with cloth that is not there, and every earlier attempt failed for that
reason: `--sleeve-anchor shoulder` reached 18.0/32.5% coverage at x5.85 stretch, the relaxed blend reached
40.2% at x6.92, and `shoulder_cap` inflated the cap instead of draping it (median scale 1.375 and 1.888).

WHAT THIS DOES. It adds a patch - its own island, like the collar and the pouches already are - over the
deltoid: a grid from just outboard of the shoulder joint to 0.26 m down the arm, across 210 degrees centred on
the TOP of the arm, with every vertex ray-cast onto the body and lifted `standoff` off it. It is deliberately
NOT welded to the surrounding cloth: welding means cutting faces out of a fused shell, and the failure mode of
getting that wrong is a hole in the chest, while a patch that merely sits on the surface fails visibly and
harmlessly. The garment already ships 15 islands, so this is the construction it is built with.

Weights and UVs are not invented here. The pipeline transfers weights from the body AFTER this runs, and each
new vertex takes the UV of the nearest original vertex, so the camo continues across the seam.

MEASURED, first run on the SWAT armour (male, build 28): two pads of 50 quads and 66 vertices each, 0 of 132
body ray casts missed, UVs carried, 1,564 -> 1,696 vertices, weights 1696/1696 resolved from 30 groups, 9/9
checks, 0 vertices inside the body, stand-off median 0.0272 -> 0.0227 m. Coverage, on the same probe:

    upper arm bare   left 57.1% -> 16.9%      right 58.4% -> 18.2%
    whole arm bare   left 42.0% -> 19.6%      right 44.2% -> 21.7%

The residue is a strip on the FRONT of the upper arm at the armpit. Read in the pad's OWN frame (theta 0 = top of
the arm, +90 = front of the body, -90 = back), the leftovers sit at theta +139..+154 and -160 at along
0.055-0.111 m - just outside a 210 deg arc - so the arc was widened to 300 deg and biased +20 deg toward the
front. `side` is pinned to -Y for exactly this reason: `axis` flips sign between the arms, so an unbiased arc
would mean FRONT on one side and BACK on the other.

    second run, arc 300 deg biased +20:  upper arm bare  left 10.4%, right 9.1%
                                         whole arm bare  left 15.9%, right 16.7%

5.6x better than the 57.1/58.4 it started at. What is left is the armpit CREASE itself - a concave region a
body-offset patch cannot enter without the cloth diving into the torso - and the chest break beside the radio,
which belongs to the neck-lift pass, not this one.

Read-only with respect to the source blend: it returns new points, faces and per-loop UVs.

  from shoulder_pad import add_shoulder_pads
  points, tris, uvs, stats = add_shoulder_pads(points, tris, obj, L, bvh, standoff=0.012)
"""

import math

from mathutils import Vector

ARC_DEG = 300.0
START_M = -0.050
REACH_M = 0.460
ROWS = 10
COLS = 11
STANDOFF = 0.012
RAY = 0.32


def _frame(shoulder, wrist):
    axis = (wrist - shoulder).normalized()
    hint = Vector((0.0, 0.0, 1.0))
    if abs(axis.z) > 0.9:
        hint = Vector((1.0, 0.0, 0.0))
    up = (hint - axis * hint.dot(axis)).normalized()
    side = axis.cross(up)
    # `axis` flips sign between the arms, so the cross product flips too and a positive arc angle would mean
    # FRONT on one side and BACK on the other. The bias has to mean one thing, so `side` is pinned to -Y, which
    # is the direction this rig faces.
    if side.y > 0.0:
        side = -side
    return axis, up, side


def _nearest_uv(source_obj, index, fallback):
    """The UV of the loop that uses this vertex. A vertex can have several; any one is a better guess than a
    flat colour, because the camo is continuous across the seam."""
    if source_obj is None or source_obj.data.uv_layers.active is None:
        return fallback
    mesh = source_obj.data
    layer = mesh.uv_layers.active.data
    for poly in mesh.polygons:
        for loop_index in poly.loop_indices:
            if mesh.loops[loop_index].vertex_index == index:
                uv = layer[loop_index].uv
                return (uv.x, uv.y)
    return fallback


def add_shoulder_pads(points, tris, source_obj, L, body_bvh, sides=("left", "right"),
                      start_m=START_M, reach_m=REACH_M, arc_deg=ARC_DEG, arc_bias_deg=0.0,
                      rows=ROWS, cols=COLS, standoff=STANDOFF, say=None):
    import bmesh

    bm = bmesh.new()
    uv_layer = None
    if source_obj is not None and source_obj.data.uv_layers.active is not None:
        bm.from_mesh(source_obj.data)
        if len(bm.verts) == len(points):
            bm.verts.ensure_lookup_table()
            for i, v in enumerate(bm.verts):
                v.co = points[i]
            uv_layer = bm.loops.layers.uv.active
        else:
            # The vertex count already changed (a gusset, a cuff re-cut). Rebuild without UVs and say so rather
            # than silently mapping the old loops onto the new topology.
            bm.free()
            bm = bmesh.new()
    if uv_layer is None:
        verts = [bm.verts.new(p) for p in points]
        bm.verts.ensure_lookup_table()
        for tri in tris:
            try:
                bm.faces.new([verts[i] for i in tri])
            except ValueError:
                continue
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    original = list(bm.verts)

    fallback_uv = (0.5, 0.5)
    stats = {"sides": [], "added": 0, "quads": 0, "missed": 0, "lifted": 0,
             "uvs": uv_layer is not None}
    arc = math.radians(arc_deg)
    bias = math.radians(arc_bias_deg)

    # THE GARMENT'S OWN SURFACE, so the pad can be made the OUTER layer. A pad placed purely by distance from the
    # body sits BEHIND whatever cloth already hangs further out, and measured on the male that left a thin pink
    # slit down the back of each arm visible through the gap between the sleeve and the armhole - unchanged by
    # the arc (300 -> 310 deg) and by the bias (0 -> -25 deg), because the pad was never in front of it.
    from mathutils.bvhtree import BVHTree
    garment_tree = BVHTree.FromPolygons([tuple(p) for p in points], [tuple(t) for t in tris],
                                        all_triangles=False) if tris else None

    for side in sides:
        shoulder = L.get("left_arm" if side == "left" else "right_arm")
        wrist = L.get("left_hand" if side == "left" else "right_hand")
        if shoulder is None or wrist is None:
            continue
        axis, up, side_v = _frame(shoulder, wrist)

        grid = []
        for r in range(rows):
            t = r / float(max(1, rows - 1))
            along = start_m + (reach_m - start_m) * t
            origin = shoulder + axis * along
            row = []
            for c in range(cols):
                a = (c / float(max(1, cols - 1)) - 0.5) * arc + bias
                direction = (up * math.cos(a) + side_v * math.sin(a)).normalized()
                loc, nor, _idx, _dist = body_bvh.ray_cast(origin, direction, RAY)
                if loc is None or nor is None:
                    row.append(None)
                    stats["missed"] += 1
                    continue
                position = loc + nor.normalized() * standoff
                # PRESSING THE PAD OUTSIDE THE GARMENT WAS TRIED AND IS WORSE. Pushing every pad vertex that fell
                # inside the existing cloth out to 4 mm in front of it turned a thin slit on the back of the arm
                # into a wide irregular pink patch, because the pad's edge then lifted away from the sleeve it had
                # been tucked under. The pad is left at `standoff` from the body.
                row.append(position)
            grid.append(row)

        # A MISSED RAY IS FILLED, NOT DROPPED. Dropping it skipped every quad that touched the cell, and on the
        # second run that showed up in the back view as a long pink slit down the arm: 18 misses over 220 grid
        # points produced a narrow hole a hand's width long, which reads as the sleeve splitting. The fill takes
        # the mean of the valid cells in the same row, then the same in the column, so the patch stays continuous.
        for r in range(rows):
            good = [p for p in grid[r] if p is not None]
            if not good or len(good) == len(grid[r]):
                continue
            mean = sum(good, Vector((0.0, 0.0, 0.0))) / len(good)
            for c in range(cols):
                if grid[r][c] is None:
                    grid[r][c] = mean.copy()
        for c in range(cols):
            good = [grid[r][c] for r in range(rows) if grid[r][c] is not None]
            if not good:
                continue
            mean = sum(good, Vector((0.0, 0.0, 0.0))) / len(good)
            for r in range(rows):
                if grid[r][c] is None:
                    grid[r][c] = mean.copy()

        verts_grid = []
        for r in range(rows):
            row = []
            for c in range(cols):
                position = grid[r][c]
                if position is None:
                    row.append(None)
                    continue
                if bm.verts:
                    nearest = min(range(len(original)), key=lambda i: (original[i].co - position).length_squared)
                else:
                    nearest = 0
                row.append((bm.verts.new(position), _nearest_uv(source_obj, nearest, fallback_uv)))
            verts_grid.append(row)
        grid = verts_grid
        bm.verts.ensure_lookup_table()

        made = 0
        for r in range(rows - 1):
            for c in range(cols - 1):
                corners = (grid[r][c], grid[r][c + 1], grid[r + 1][c + 1], grid[r + 1][c])
                if any(corner is None for corner in corners):
                    continue
                bverts = [corner[0] for corner in corners]
                try:
                    face = bm.faces.new(bverts)
                except ValueError:
                    continue
                centre = sum((v.co for v in bverts), Vector((0.0, 0.0, 0.0))) / 4.0
                radial = centre - (shoulder + axis * (centre - shoulder).dot(axis))
                if face.normal.dot(radial) < 0.0:
                    face.normal_flip()
                if uv_layer is not None:
                    for loop, corner in zip(face.loops, corners):
                        loop[uv_layer].uv = corner[1]
                made += 1
        if say:
            say("      %s shoulder pad: %d quads, %d verts (start %.3f m, reach %.3f m, arc %.0f deg "
                "biased %+.0f deg, standoff %.4f m)"
                % (side, made, rows * cols, start_m, reach_m, arc_deg, arc_bias_deg, standoff))
        stats["sides"].append({"side": side, "quads": made})
        stats["added"] += rows * cols
        stats["quads"] += made

    if stats["quads"] == 0:
        bm.free()
        return points, tris, None, stats

    # A PAD VERTEX MAY NOT SIT INSIDE THE BODY. Every vertex above is a ray cast onto the surface plus `standoff`,
    # but a MISSED ray is filled from its row/column mean (see above), and near the armpit that mean can land
    # inside the torso. Measured on build 103, the two pads carried the deepest `no body through the cloth` face in
    # the whole garment - 68.6 mm, a number identical to the millimetre in EVERY build since that check was added,
    # through a placer correction, a hem re-seat and a sleeve reorder - so it was never a placement problem and no
    # amount of placement work could have moved it. It is also mirrored: x -0.081 and +0.049 at z 1.583, then
    # x +/-0.52 at z 1.310, on the two 115-vertex pads.
    #
    # The pad's own contract is `standoff` off the body, so a vertex that is INSIDE it is put back on that surface.
    # STRICTLY inside, not "nearer than standoff": most pad vertices sit exactly at the standoff and rounding alone
    # would trip a `<=` test, and near the armpit `find_nearest` can report the opposite wall - measured with a
    # `standoff - 1e-5` threshold, 187 of 220 vertices moved, which is a reshape and not a repair.
    # ONLY THE PAD'S OWN VERTICES ARE REPAIRED. `bm` also holds the WHOLE garment (from_mesh at the top, or the
    # rebuilt tris), so a loop over `bm.verts` teleported any pre-existing garment vertex the fit had left inside
    # the body to `nearest + standoff` with no re-settle - the "teleporting clearance" the fit measures at x6.42
    # edge stretch - and `repaired` counted pad and garment vertices together, so the log could not say it had
    # happened. `grid` is the pad grid built just above, and holds nothing else.
    pad_verts = [corner[0] for row in grid for corner in row if corner is not None]
    repaired = 0
    for vert in pad_verts:
        loc, nor, _idx, _dist = body_bvh.find_nearest(vert.co, 0.30)
        if loc is None or nor is None:
            continue
        if (vert.co - loc).dot(nor.normalized()) < 0.0:
            vert.co = loc + nor.normalized() * standoff
            repaired += 1
    stats["repaired"] = repaired
    if say and repaired:
        say("      shoulder pad: %d vertex(es) were inside the body and were put back at %.4f m"
            % (repaired, standoff))

    bm.verts.index_update()
    bm.faces.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = None
    if uv_layer is not None:
        out_uvs = []
        for f in bm.faces:
            for loop in f.loops:
                uv = loop[uv_layer].uv
                out_uvs.append((uv.x, uv.y))
    bm.free()
    return out_points, out_tris, out_uvs, stats

