"""ADD THE BUST the garment does not have, as its own island.

WHY A PATCH AND NOT A DEPTH. `expand_chest` already places the chest cloth at the body's own surface plus a
per-race depth, and on the male that is enough: 20 mm of slab over the pecs closes the pink breaks and the chest
reads fuller. On the female it is not, and measuring said why rather than guessing - 65 vertices pushed out 44 mm
and the chest is still a slab with one pink oval where a breast punches through. This garment carries about a
hundred vertices across the whole chest panel, so a face spans roughly 90 mm, which is the width of a breast: a
vertex-level offset can only express form the mesh has vertices to carry, and every quad over the bust stays a
flat plate however far its corners move.

So the bust is built the way the deltoid was - the pattern this project already proved on the same problem. A grid
over each breast, every vertex RAY-CAST onto the body and lifted `standoff` off it, as a separate island that is
not welded to the surrounding cloth. `shoulder_pad.py` records why welding is not attempted (welding means cutting
faces out of a fused shell, and the failure mode of getting it wrong is a hole in the chest, while a patch that
merely sits on the surface fails visibly and harmlessly). The garment already ships 17 islands, so this is the
construction it is built with.

WHERE THE BREAST IS, measured rather than assumed. The apex is the body's most forward vertex on that side inside
the chest band, which needs no anatomy constant and cannot drift when the rig's heights change between races. The
rays are cast from a point behind the apex along a cone about the apex's own normal, so the patch is a DOME over
whatever the body has there: it is breast-shaped on a female and a shallow shield on a male.

WEIGHTS AND UVS ARE NOT INVENTED. The pipeline transfers weights from the body after this runs, and each new
vertex takes the UV of the nearest original vertex, so the camo continues across the seam.

  from bust_pad import add_bust_pads
  points, tris, uvs, stats = add_bust_pads(points, tris, obj, L, body_bvh, body_verts, standoff=0.014)
"""

import math

from mathutils import Vector

# The chest band, measured DOWN FROM THE NECK, matching `CHEST_TOP_M` / `CHEST_DROP_M` in the fit so the two
# passes cannot disagree about where the chest is.
TOP_M = 0.10
DROP_M = 0.34
# How far behind the apex the rays start. Deep enough that the cone's edge rays still leave the body surface at a
# usable angle, shallow enough that they do not graze the other side of the ribcage.
BACK_M = 0.16
# Half-angle of the dome, in degrees, at the patch's rim.
CONE_DEG = 52.0
RINGS = 7
SEGMENTS = 12
STANDOFF = 0.014
# The most forward-point search window, in metres either side of the body's midline and below the neck.
SIDE_MIN_X = 0.030
SIDE_MAX_X = 0.220


def _nearest_uv(source_obj, index, fallback):
    """The UV of a loop that uses this vertex. Mirrors `shoulder_pad._nearest_uv`.

    A vertex can have several; any one is a better guess than a flat colour, because the camo is continuous
    across a seam. Kept as its own copy rather than imported private, so this module does not depend on the
    internals of the deltoid patch.
    """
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


def _apex(body_verts, L, sign):
    """The body's most FORWARD point on one side of the chest - the nipple, measured not assumed."""
    neck = L.get("neck")
    if neck is None:
        return None
    z_lo, z_hi = neck.z - DROP_M, neck.z - TOP_M
    centre_x = L.get("centre_x", 0.0)
    best, best_y = None, 1e9
    for p in body_verts:
        if p.z < z_lo or p.z > z_hi:
            continue
        offset = (p.x - centre_x) * sign
        if offset < SIDE_MIN_X or offset > SIDE_MAX_X:
            continue
        if p.y < best_y:
            best, best_y = p, p.y
    return best


def add_bust_pads(points, tris, source_obj, L, body_bvh, body_verts, uvs_in=None,
                  sides=("left", "right"), standoff=STANDOFF, cone_deg=CONE_DEG, rings=RINGS,
                  segments=SEGMENTS, say=None):
    import bmesh

    bm = bmesh.new()
    uv_layer = None
    # `uvs_in` IS THE WHOLE REASON THIS PASS CAN RUN AFTER THE DELTOID PATCH. Reloading `source_obj` only works
    # while the vertex counts still agree, and by this point they do not: the deltoid patch has already added 220
    # vertices, so `bm.from_mesh` came back with the SOURCE's count, the mismatch sent this down the "rebuild
    # without UVs" path, and the rebuild then dropped every UV on the garment - measured, the whole female armour
    # rendered untextured while the male (which has no bust pad) was fine. Taking the live per-loop list and
    # re-creating it on the rebuilt topology keeps the camo, and it is the same contract `insert_gusset` uses.
    if uvs_in is not None and len(uvs_in) == sum(len(face) for face in tris):
        verts = [bm.verts.new(point) for point in points]
        bm.verts.ensure_lookup_table()
        uv_layer = bm.loops.layers.uv.new("UVMap")
        flat = 0
        for tri in tris:
            try:
                face = bm.faces.new([verts[i] for i in tri])
            except ValueError:
                flat += len(tri)
                continue
            for loop in face.loops:
                uv = uvs_in[flat]
                loop[uv_layer].uv = (uv[0], uv[1])
                flat += 1
        if flat != len(uvs_in):
            # The list no longer describes the faces - better to drop it than to smear the atlas.
            bm.free()
            bm = bmesh.new()
            uv_layer = None
    if uv_layer is None and source_obj is not None and source_obj.data.uv_layers.active is not None:
        bm.from_mesh(source_obj.data)
        if len(bm.verts) == len(points):
            bm.verts.ensure_lookup_table()
            for i, v in enumerate(bm.verts):
                v.co = points[i]
            uv_layer = bm.loops.layers.uv.active
        else:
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
    stats = {"sides": [], "added": 0, "quads": 0, "missed": 0, "uvs": uv_layer is not None, "apex": {}}
    cone = math.radians(cone_deg)

    for side in sides:
        sign = 1.0 if side == "left" else -1.0
        apex = _apex(body_verts, L, sign)
        if apex is None:
            if say:
                say("      %s bust pad: no body vertex in the chest window, skipped" % side)
            continue
        hit = body_bvh.find_nearest(apex, 0.20)
        if hit[0] is None or hit[1] is None:
            if say:
                say("      %s bust pad: no body surface at the apex, skipped" % side)
            continue
        axis = hit[1].normalized()
        # A frame about the breast axis. `hint` is Z unless the axis is nearly vertical, which it is not on a
        # chest, but the guard is what keeps the cross product from degenerating.
        hint = Vector((0.0, 0.0, 1.0))
        if abs(axis.z) > 0.9:
            hint = Vector((1.0, 0.0, 0.0))
        up = (hint - axis * hint.dot(axis)).normalized()
        along = axis.cross(up)
        origin = apex - axis * BACK_M

        def cast(cone_angle, theta):
            direction = (axis * math.cos(cone_angle)
                         + (up * math.cos(theta) + along * math.sin(theta)) * math.sin(cone_angle)).normalized()
            loc, nor, _idx, _dist = body_bvh.ray_cast(origin, direction, BACK_M + 0.30)
            if loc is None or nor is None:
                return None
            return loc + nor.normalized() * standoff

        centre = cast(0.0, 0.0)
        if centre is None:
            if say:
                say("      %s bust pad: the apex ray missed the body, skipped" % side)
            continue
        misses = 0
        grid = []
        for r in range(rings):
            t = (r + 1) / float(rings)
            ring = []
            for c in range(segments):
                theta = 2.0 * math.pi * c / segments
                position = cast(cone * t, theta)
                if position is None:
                    misses += 1
                ring.append(position)
            grid.append(ring)

        # A MISSED RAY IS FILLED FROM ITS OWN RING, not dropped: dropping leaves quads out of the dome and a hole
        # in the bust, which is the failure `shoulder_pad.py` records as a pink slit down the arm.
        for ring in grid:
            good = [p for p in ring if p is not None]
            if not good:
                continue
            mean = sum(good, Vector((0.0, 0.0, 0.0))) / len(good)
            for c in range(segments):
                if ring[c] is None:
                    ring[c] = mean.copy()
        if any(p is None for ring in grid for p in ring):
            if say:
                say("      %s bust pad: a whole ring missed the body, skipped" % side)
            continue

        def nearest_of(position):
            if not bm.verts:
                return 0, fallback_uv
            nearest = min(range(len(original)), key=lambda i: (original[i].co - position).length_squared)
            return nearest, _nearest_uv(source_obj, nearest, fallback_uv)

        centre_index, centre_uv = nearest_of(centre)
        centre_vert = (bm.verts.new(centre), centre_uv)
        ring_verts = []
        for ring in grid:
            rows = []
            for position in ring:
                _index, uv = nearest_of(position)
                rows.append((bm.verts.new(position), uv))
            ring_verts.append(rows)
        bm.verts.ensure_lookup_table()

        made = 0
        for c in range(segments):
            c2 = (c + 1) % segments
            corners = (centre_vert, ring_verts[0][c], ring_verts[0][c2])
            try:
                face = bm.faces.new([corner[0] for corner in corners])
            except ValueError:
                continue
            if uv_layer is not None:
                for loop, corner in zip(face.loops, corners):
                    loop[uv_layer].uv = corner[1]
            if face.normal.dot(axis) < 0.0:
                face.normal_flip()
            made += 1
        for r in range(rings - 1):
            for c in range(segments):
                c2 = (c + 1) % segments
                corners = (ring_verts[r][c], ring_verts[r][c2], ring_verts[r + 1][c2], ring_verts[r + 1][c])
                try:
                    face = bm.faces.new([corner[0] for corner in corners])
                except ValueError:
                    continue
                centre_of_face = sum((v.co for v, _uv in corners), Vector((0.0, 0.0, 0.0))) / 4.0
                if face.normal.dot(centre_of_face - (apex - axis * BACK_M)) < 0.0:
                    face.normal_flip()
                if uv_layer is not None:
                    for loop, corner in zip(face.loops, corners):
                        loop[uv_layer].uv = corner[1]
                made += 1

        if say:
            say("      %s bust pad: %d faces, %d verts, apex (%.3f, %.3f, %.3f), rim %.0f deg, standoff %.4f m, "
                "%d ray(s) filled"
                % (side, made, rings * segments + 1, apex.x, apex.y, apex.z, cone_deg, standoff, misses))
        stats["sides"].append({"side": side, "quads": made})
        stats["added"] += rings * segments + 1
        stats["quads"] += made
        stats["missed"] += misses
        stats["apex"][side] = (apex.x, apex.y, apex.z)

    if stats["quads"] == 0:
        bm.free()
        return points, tris, None, stats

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
