"""Slice a sleeve at stations along the arm axis: is the TUBE round up there, and how much cloth is beyond?

The rim of this shirt is a boundary loop, and on the female it was measured covering only 153 deg of the arm:
its vertices are bunched on one arc, i.e. the opening is folded shut on one side. Snapping those vertices onto a
circle cannot open it, because they all sit at the same angle. A re-CUT can - a plane across the sleeve produces
new vertices everywhere it meets the tube - but only if the tube's own cross-section at that station is a circle.
If the tube is itself collapsed there, a cut produces a flat slit and nothing is gained; the cut has to be made
further up the arm, which shortens the sleeve.

So this measures, for stations stepping along the arm axis from the rim inward toward the shoulder:

  * the CROSS-SECTION the plane actually meets (cut vertices only - a fresh bmesh per station, non-destructive):
    vertex count, angular coverage about the plane point, min/mean/max radius
  * how much of the sleeve lies BEYOND that station, which is what a clear-outer bisect would delete

Read-only. Run against the shirt in a build:

  blender --background A:\\Zombera\\clothes-fit\\build16.blend --python AgentScripts\\probe_cuff_sections.py -- \
      --shirt White_Shirt_F --body UMA_Human_Female --step 0.02 --span 0.20
"""

import argparse
import math
import sys

import bmesh
import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq                     # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--shirt", default="White_Shirt_F")
p.add_argument("--body", default="UMA_Human_Female")
p.add_argument("--step", type=float, default=0.02, help="station spacing along the arm axis, metres")
p.add_argument("--span", type=float, default=0.20, help="how far back up the sleeve to walk, metres")
p.add_argument("--sleeve-radius", type=float, default=0.12,
               help="faces further than this from the arm axis are not sleeve")
opts = p.parse_args(args)


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return out, polys


def coverage_of(vecs, axis, e1, e2):
    """How much of the full circle these points span, as 2*pi - largest angular gap.

    Also returns the number of distinct angular CLUSTERS (gaps wider than 25 deg), because coverage alone
    cannot tell a pinched circle from two separate lobes of cloth.
    """
    if len(vecs) < 2:
        return 0.0, 0.0, []
    angs = sorted(math.atan2(v.dot(e2), v.dot(e1)) for v in vecs)
    gaps = [(angs[(k + 1) % len(angs)] - angs[k]) % (2.0 * math.pi) for k in range(len(angs))]
    clusters = sum(1 for g in gaps if g > math.radians(25.0))
    return 2.0 * math.pi - max(gaps), clusters, angs


shirt = bpy.data.objects[opts.shirt]
body = bpy.data.objects[opts.body]
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
L = eq.measure_body(body, rig)
pts, tris = world_points(shirt)
print("SECT %s: %d verts / %d faces, uv layers %d"
      % (opts.shirt, len(pts), len(tris), len(shirt.data.uv_layers)))
print("SECT arm_radius landmark %.4f  shoulder_half_width %.4f  centre_x %.4f"
      % (L.get("arm_radius", 0.0), L["shoulder_half_width"], L["centre_x"]))

body_cx = sum((body.matrix_world @ v.co).x for v in body.data.vertices) / len(body.data.vertices)
rings = eq.boundary_rings(tris)
entries = []
for ring in rings:
    c = sum((pts[i] for i in ring), Vector()) / len(ring)
    entries.append((c.z, ring, c))
entries.sort(key=lambda e: -e[0])
print("SECT ring heights %s" % ", ".join("%.4f (%d verts)" % (e[0], len(e[1])) for e in entries))

for tag, (z, ring, centre) in zip(("upper", "lower"), (entries[1], entries[2])):
    best = None
    for a, b in ((L["left_arm"], L["left_hand"]), (L["right_arm"], L["right_hand"])):
        ab = b - a
        t = max(0.0, min(1.4, (centre - a).dot(ab) / max(1e-9, ab.dot(ab))))
        closest = a + ab * t
        d = (centre - closest).length
        if best is None or d < best[0]:
            best = (d, ab.normalized(), a, b)
    _d, axis, arm_head, arm_tail = best
    side = 1.0 if centre.x >= body_cx else -1.0
    helper = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    e1 = axis.cross(helper).normalized()
    e2 = e1.cross(axis).normalized()

    # the rim's own station: distance along the axis from the shoulder head
    t_rim = (centre - arm_head).dot(axis)
    rel = [pts[i] - arm_head for i in ring]
    t_ring = [r.dot(axis) for r in rel]
    perp = [(r - axis * r.dot(axis)) for r in rel]
    radii = [v.length for v in perp]
    cov, clus, _angs = coverage_of(perp, axis, e1, e2)
    print("SECT %s rim: t %.4f..%.4f (mean %.4f), %d verts, radius mean %.4f min %.4f max %.4f, "
          "coverage %.0f deg in %d cluster(s)"
          % (tag, min(t_ring), max(t_ring), t_rim, len(ring), sum(radii) / len(radii),
             min(radii), max(radii), math.degrees(cov), clus))

    # sleeve faces only: near this arm's axis, on this arm's side of the body
    sleeve = []
    for f in tris:
        c = sum((pts[i] for i in f), Vector()) / len(f)
        if (c.x - body_cx) * side <= 0.0:
            continue
        r = c - arm_head
        if (r - axis * r.dot(axis)).length > opts.sleeve_radius:
            continue
        sleeve.append(f)
    beyond = 0
    for f in sleeve:
        if min((pts[i] - arm_head).dot(axis) for i in f) > t_rim:
            beyond += 1
    print("SECT %s sleeve: %d faces near the axis; %d of them lie entire beyond the rim station"
          % (tag, len(sleeve), beyond))
    arm_len = (arm_tail - arm_head).length
    t_all = [(pts[i] - arm_head).dot(axis) for f in sleeve for i in f]
    print("SECT %s arm: head->hand %.4f m (rim at %.1f%% of it); sleeve cloth spans t %.4f..%.4f "
          "(axial length %.4f, rim at %.1f%% of that)"
          % (tag, arm_len, 100.0 * t_rim / arm_len, min(t_all), max(t_all),
             max(t_all) - min(t_all), 100.0 * (t_rim - min(t_all)) / max(1e-6, max(t_all) - min(t_all))))

    # walk stations from the rim BACK toward the shoulder
    n_stations = int(round(opts.span / opts.step))
    for k in range(n_stations + 1):
        t = t_rim - opts.step * k
        plane_co = arm_head + axis * t
        # faces of the sleeve that this plane actually crosses, and how much lies entirely beyond it
        crossed = [f for f in sleeve
                   if min((pts[i] - arm_head).dot(axis) for i in f) < t
                   < max((pts[i] - arm_head).dot(axis) for i in f)]
        # DISTAL faces are what a clear-outer bisect DELETES: every vertex of them is past the plane.
        distal = [f for f in sleeve
                  if min((pts[i] - arm_head).dot(axis) for i in f) >= t]
        if not crossed:
            print("SECT   t %.4f  no sleeve face crosses this station" % t)
            continue
        bm = bmesh.new()
        bm.from_mesh(shirt.data)
        if len(bm.verts) != len(pts):
            bm.free()
            raise SystemExit("bmesh vertex count %d does not match the evaluated mesh %d"
                             % (len(bm.verts), len(pts)))
        bm.verts.ensure_lookup_table()
        inv = shirt.matrix_world.inverted()
        for i, v in enumerate(bm.verts):
            v.co = inv @ pts[i]
        bm.faces.ensure_lookup_table()
        # map a polygon to its bmesh face by its vertex SET: from_mesh preserves the polygon order, but the
        # crossing test ran on evaluated world points, so an index lookup would silently test the wrong face.
        bm.faces.index_update()
        tri_index = {}
        for fi, face in enumerate(bm.faces):
            tri_index[tuple(sorted(face.verts[i].index for i in range(len(face.verts))))] = face
        geom_list, seen_e, seen_v = [], set(), set()
        for f in crossed:
            key = tuple(sorted(f))
            face = tri_index.get(key)
            if face is None:
                continue
            geom_list.append(face)
            for e in face.edges:
                if e.index not in seen_e:
                    seen_e.add(e.index)
                    geom_list.append(e)
            for v in face.verts:
                if v.index not in seen_v:
                    seen_v.add(v.index)
                    geom_list.append(v)
        if not geom_list:
            bm.free()
            print("SECT   t %.4f  sleeve faces did not resolve on the bmesh" % t)
            continue
        result = bmesh.ops.bisect_plane(bm, geom=geom_list, dist=1e-6,
                                        plane_co=(inv @ plane_co),
                                        plane_no=(shirt.matrix_world.inverted().to_3x3() @ axis),
                                        clear_inner=False, clear_outer=False)
        cut = [g for g in result.get("geom_cut", []) if isinstance(g, bmesh.types.BMVert)]
        vecs = []
        for v in cut:
            r = (shirt.matrix_world @ v.co) - plane_co
            vecs.append(r - axis * r.dot(axis))
        cov2, cl2, _a2 = coverage_of(vecs, axis, e1, e2)
        rr = [v.length for v in vecs]
        bm.free()
        if not rr:
            print("SECT   t %.4f  plane met no sleeve geometry" % t)
            continue
        print("SECT   t %.4f  cut %2d verts  coverage %3.0f deg in %d cluster(s)  radius mean %.4f "
              "min %.4f max %.4f  faces DELETED %3d  crosses %3d"
              % (t, len(cut), math.degrees(cov2), cl2, sum(rr) / len(rr), min(rr), max(rr),
                 len(distal), len(crossed)))
print("SECT done")
