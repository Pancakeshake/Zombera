"""COVER THE DELTOID ON THE GARMENT'S OWN SURFACE, instead of laying a patch over it.

WHY THIS REPLACES `shoulder_pad`. The pad works - bare upper arm 57.1% -> 10.4% - but it is a SEPARATE ISLAND: 180
quads and 220 vertices added to a garment that already has 15 pieces, laid over the sleeve with its own rim. In a
render that rim reads as the arm tube splitting, which is what the user reported. It also carries the deepest
`no body through the cloth` face in the whole garment (68.6 mm, identical to the millimetre in every build since
that check was added), because a grid quad spanning the armpit concavity has its centre inside the body no matter
where its corners are.

The cloth over the deltoid ALREADY EXISTS: the sleeve is welded to the torso (one connected piece, measured by
`probe_pieces`), so the bare wedge in the render is body showing THROUGH coarse cloth, not a hole. That is the same
defect the chest and the armpit had, and it has the same answer: give the band vertices, then put them on the body.

So: subdivide the shoulder band of the existing mesh, then push every vertex that is inside the body (or nearer to
it than `standoff`) out to `surface + standoff`. No island, no rim, no added piece.

WHY IT KEYS ON BEING INSIDE THE BODY RATHER THAN ON AN ARC. The pads had to choose an arc (`310 deg biased -25`)
and the residual bare strip moved around it with every build. "Where is the cloth inside the body" needs no arc:
it is the defect itself, and it is measurable per vertex.

Runs AFTER the arms are placed - the rigid sleeve fit pivots on the armhole ring, so nothing may move that ring
beforehand - and before the chest conform. Threads the per-loop UV list like every other geometry-adding pass.

  from deltoid_conform import conform_deltoid
  points, tris, uvs, stats = conform_deltoid(points, tris, obj, L, bvh, uvs_in=uvs, say=log)
"""

import math

from mathutils import Vector

START_ALONG = -0.15
END_ALONG = 0.25
STANDOFF = 0.012
LEVELS = 1
REACH = 2.6          # multiples of the measured arm radius the band may reach out to
RAMP_M = 0.05


def _smooth(t):
    if t <= 0.0:
        return 0.0
    if t >= 1.0:
        return 1.0
    return t * t * (3.0 - 2.0 * t)


def _frames(L, sides):
    out = []
    for side in sides:
        shoulder = L.get(side + "_arm")
        wrist = L.get(side + "_hand")
        if shoulder is None or wrist is None:
            continue
        axis = (wrist - shoulder).normalized()
        hint = Vector((0.0, 0.0, 1.0))
        if abs(axis.z) > 0.9:
            hint = Vector((1.0, 0.0, 0.0))
        up = (hint - axis * hint.dot(axis)).normalized()
        out.append((shoulder, axis))
    return out


def conform_deltoid(points, tris, source_obj, L, bvh, standoff=STANDOFF, uvs_in=None,
                    along=(START_ALONG, END_ALONG), levels=LEVELS, sides=("left", "right"), say=None):
    import bmesh

    stats = {"moved": 0, "band_faces": 0, "added": 0, "worst": 0.0, "why": ""}
    loops = sum(len(face) for face in tris)
    # SEED THE LIST FROM THE SOURCE WHEN THE CALLER HAS NONE. Until this pass existed the shoulder pad was the first
    # producer of the per-loop UV list, so disabling it left every later conform with `None` and the mesh rebuild
    # dropped the whole atlas - measured on build 108: `deltoid conform SKIPPED: no matching UV list`, then
    # `rebuilt mesh UVs LOST: uvs none vs loops 11257`. The object's own loop order is the same order `tris` is in,
    # so reading it directly is exact rather than a guess.
    if (uvs_in is None or len(uvs_in) != loops) and source_obj is not None:
        layer = source_obj.data.uv_layers.active if source_obj.data.uv_layers else None
        if layer is not None and len(layer.data) == loops:
            uvs_in = [(uv.uv[0], uv.uv[1]) for uv in layer.data]
    if uvs_in is None or len(uvs_in) != loops:
        # The rebuild downstream consumes this pass's list; a stale one costs the whole atlas.
        stats["why"] = "no matching UV list"
        if say is not None:
            say("      deltoid conform SKIPPED: %s" % stats["why"])
        return points, tris, uvs_in, stats

    frames = _frames(L, sides)
    if not frames:
        stats["why"] = "no arm landmarks"
        return points, tris, uvs_in, stats
    arm_radius = float(L.get("arm_radius") or 0.07)
    lo, hi = float(along[0]), float(along[1])
    reach = arm_radius * REACH

    def weight_of(co):
        best = 0.0
        for shoulder, axis in frames:
            rel = co - shoulder
            along_m = rel.dot(axis)
            if along_m < lo or along_m > hi:
                continue
            radius = (rel - axis * along_m).length
            if radius > reach:
                continue
            w_along = min(_smooth((along_m - lo) / RAMP_M), _smooth((hi - along_m) / RAMP_M))
            w_reach = 1.0 - _smooth((radius - reach * 0.75) / (reach * 0.25))
            best = max(best, w_along * w_reach)
        return best

    bm = bmesh.new()
    verts = [bm.verts.new(p) for p in points]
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
    bm.faces.ensure_lookup_table()

    # THE BAND IS DEFINED BY THE DEFECT, NOT BY AN ARC: a face is refined when its centre is in the shoulder band.
    band_faces = [face for face in bm.faces
                  if weight_of(sum((v.co for v in face.verts), Vector()) / len(face.verts)) > 0.02]
    before = len(bm.verts)
    old_verts = set(bm.verts)
    if band_faces and levels > 0:
        edges = set()
        for face in band_faces:
            for edge in face.edges:
                edges.add(edge)
        bmesh.ops.subdivide_edges(bm, edges=list(edges), cuts=levels, use_grid_fill=True)
        bm.verts.ensure_lookup_table()
        bm.faces.ensure_lookup_table()
    stats["band_faces"] = len(band_faces)
    stats["added"] = len(bm.verts) - before

    moved, worst = 0, 0.0
    for vertex in bm.verts:
        w = weight_of(vertex.co)
        if w <= 1e-4:
            continue
        p = Vector(vertex.co)
        loc, nor, _idx, _dist = bvh.find_nearest(p, 0.30)
        if loc is None or nor is None:
            continue
        if (p - loc).dot(nor.normalized()) >= standoff:
            continue                      # already outside and clear
        target = loc + nor.normalized() * standoff
        delta = (target - p) * w
        vertex.co = p + delta
        moved += 1
        worst = max(worst, delta.length)

    # A face centre can still be inside on the band's ring, which is new geometry the loop above never sees.
    if levels > 0:
        for vertex in bm.verts:
            if vertex in old_verts:
                continue
            q = vertex.co
            loc, nor, _idx, _dist = bvh.find_nearest(q, 0.30)
            if loc is not None and (q - loc).dot(nor.normalized()) < standoff - 1e-5:
                vertex.co = loc + nor.normalized() * standoff
                moved += 1

    stats.update({"moved": moved, "worst": worst})

    bm.verts.index_update()
    bm.faces.index_update()
    out_points = [Vector(v.co) for v in bm.verts]
    out_tris = [tuple(v.index for v in f.verts) for f in bm.faces]
    out_uvs = []
    for f in bm.faces:
        for loop in f.loops:
            uv = loop[uv_layer].uv
            out_uvs.append((uv.x, uv.y))
    bm.free()

    if say is not None:
        say("      deltoid conform: band %d face(s) refined (%d -> %d verts), %d vert(s) pushed onto the body "
            "+%.4f m, worst %.4f m" % (stats["band_faces"], before, len(out_points), moved, standoff, worst))
    if moved == 0:
        return points, tris, uvs_in, stats
    return out_points, out_tris, out_uvs, stats
