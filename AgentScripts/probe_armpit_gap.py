"""HOW FAR IS THE SHIRT'S ARMPIT FROM THE BODY, AND WHICH PIECE OF CLOTH HOLDS IT THERE?

"The armpit needs to be closer to the body" has three completely different repairs and they are not
interchangeable, so the first job is to find out which one this is:

  1. the SLEEVE TUBE is too fat at the pit   -> shrink the tube's cross-section there (a sleeve-pass change)
  2. the TORSO PANEL bridges the hollow      -> the panel needs to be pulled in (a conform change)
  3. the DELTOID PAD is standing off         -> the pad's rays/standoff are wrong (a pad change)

Guessing between them is how four armpit attempts were wasted earlier. This measures, in the SAME frame
shoulder_pad.py uses (theta 0 = top of the arm, +90 = front of the body, +/-180 = the armpit side), so the
numbers are directly comparable to the pad's own 300/310 deg arc and to what its docstring records.

Two views, because either one alone lies:

  GARMENT-SIDE  every garment vertex in the underside wedge -> signed distance to the body surface, split
                by CONNECTED PIECE, so "the tube is 30 mm out" can be told from "the pad is 12 mm out".

  BODY-SIDE     every body vertex in the same wedge -> distance to the nearest garment surface. That is the
                question the eye actually asks ("is there cloth on this bit of skin"), and it catches the
                torso panel, whose vertices sit far from the arm axis and so barely appear in view 1.

    blender -b <blend> --python AgentScripts\\probe_armpit_gap.py -- --pair "Swat Armour_M|UMA_Human_Male"
"""

import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(_HERE), "scripts", "blender"))
import EquipClothesOnUmaBody as eq  # noqa: E402

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

pairs = []
along_lo, along_hi = -0.10, 0.30
wedge_deg = 115.0
bare_m = 0.020
i = 0
while i < len(tail):
    if tail[i] == "--pair" and i + 1 < len(tail):
        g, b = tail[i + 1].split("|")
        pairs.append((g.strip(), b.strip()))
        i += 2
    elif tail[i] == "--along" and i + 1 < len(tail):
        along_lo, along_hi = [float(p) for p in tail[i + 1].split(",")]
        i += 2
    elif tail[i] == "--wedge" and i + 1 < len(tail):
        wedge_deg = float(tail[i + 1])
        i += 2
    elif tail[i] == "--bare" and i + 1 < len(tail):
        bare_m = float(tail[i + 1])
        i += 2
    else:
        i += 1

if not pairs:
    raise SystemExit("no --pair given")

dg = bpy.context.evaluated_depsgraph_get()
bpy.context.view_layer.update()


def components(mesh):
    """Connected pieces by shared faces - the pads are separate islands, the sleeve is NOT."""
    parent = list(range(len(mesh.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for poly in mesh.polygons:
        idx = list(poly.vertices)
        for k in range(1, len(idx)):
            ra, rb = find(idx[0]), find(idx[k])
            if ra != rb:
                parent[rb] = ra
    out = [0] * len(mesh.vertices)
    for v in range(len(mesh.vertices)):
        out[v] = find(v)
    return out


def tris_of(mesh):
    mesh.calc_loop_triangles()
    return [tuple(t.vertices) for t in mesh.loop_triangles]


for garment_name, body_name in pairs:
    gobj = bpy.data.objects.get(garment_name)
    bobj = bpy.data.objects.get(body_name)
    if gobj is None or bobj is None:
        print("ARMPIT_MISSING garment=%r body=%r" % (garment_name, body_name), flush=True)
        continue

    rig = None
    for mod in bobj.modifiers:
        if mod.type == "ARMATURE" and mod.object is not None:
            rig = mod.object
            break
    if rig is None:
        for cand in bpy.data.objects:
            if cand.type == "ARMATURE" and cand.name.lower() in body_name.lower():
                rig = cand
                break
    if rig is None:
        raise SystemExit("no armature drives %r" % body_name)

    L = eq.measure_body(bobj, rig)
    body_ev = bobj.evaluated_get(dg)
    body_mesh = body_ev.to_mesh()
    body_mw = body_ev.matrix_world
    body_pts = [body_mw @ v.co for v in body_mesh.vertices]
    body_tris = tris_of(body_mesh)
    body_tree = BVHTree.FromPolygons([tuple(p) for p in body_pts], body_tris, all_triangles=True)
    body_ev.to_mesh_clear()

    g_ev = gobj.evaluated_get(dg)
    g_mesh = g_ev.to_mesh()
    g_mw = g_ev.matrix_world
    g_pts = [g_mw @ v.co for v in g_mesh.vertices]
    g_tree = BVHTree.FromPolygons([tuple(p) for p in g_pts], tris_of(g_mesh), all_triangles=True)
    piece = components(g_mesh)
    piece_verts = {}
    for v, root in enumerate(piece):
        piece_verts.setdefault(root, []).append(v)
    rank = {root: order for order, (root, _vs) in
            enumerate(sorted(piece_verts.items(), key=lambda row: -len(row[1])))}
    g_ev.to_mesh_clear()

    print("ARMPIT_PAIR garment=%s body=%s rig=%s verts=%d pieces=%d"
          % (garment_name, body_name, rig.name, len(g_pts), len(piece_verts)), flush=True)

    # Torso centre, with the arm's own verts excluded: otherwise the centroid of a shoulder-height slab
    # sits halfway out along the arm and "inward" points at the elbow.
    slab = [p for p in body_pts if L["left_arm"].z - 0.30 <= p.z <= L["left_arm"].z + 0.02]
    far = [p for p in slab
           if eq.distance_to_segment(p, L["left_arm"], L["left_hand"]) > 0.12
           and eq.distance_to_segment(p, L["right_arm"], L["right_hand"]) > 0.12]
    if not far:
        far = slab
    centre = sum(far, Vector()) / len(far)
    print("ARMPIT_TORSO_CENTRE (%.3f, %.3f, %.3f) from %d body verts"
          % (centre.x, centre.y, centre.z, len(far)), flush=True)

    # THE BAND `conform_chest` ACTUALLY USES, so "this region has no pass" can be checked rather than argued.
    neck = L.get("neck")
    centre_x = L.get("centre_x", 0.0)
    band_half = float(L.get("shoulder_half_width") or 0.20) * 0.85
    y_mid = L.get("y_mid")
    band_lo, band_hi = (neck.z - 0.34, neck.z - 0.10) if neck is not None else (0.0, 0.0)

    def in_band(p):
        if neck is None or p.z < band_lo or p.z > band_hi:
            return False
        if abs(p.x - centre_x) > band_half:
            return False
        if y_mid is not None and p.y > y_mid:
            return False
        return True

    print("ARMPIT_BAND neck_z=%.3f z=%.3f..%.3f half_x=%.3f y_mid=%.3f centre_x=%.3f"
          % (neck.z if neck is not None else 0.0, band_lo, band_hi, band_half,
             y_mid if y_mid is not None else 0.0, centre_x), flush=True)

    for side, sign in (("left", "L"), ("right", "R")):
        S = L["%s_arm" % side]
        W = L["%s_hand" % side]
        A = (W - S).normalized()
        up = Vector((0.0, 0.0, 1.0))
        up = (up - A * up.dot(A)).normalized()
        sidev = A.cross(up)
        if sidev.y > 0.0:
            sidev = -sidev
        if sidev.y >= 0.0:
            print("ARMPIT_WARN %s side vector does not point at -Y" % side, flush=True)

        def frame(p):
            rel = p - S
            along = rel.dot(A)
            radial = rel - A * along
            radius = radial.length
            if radius < 1e-9:
                return along, 0.0, radius
            theta = math.degrees(math.atan2(radial.dot(sidev), radial.dot(up)))
            return along, theta, radius

        # ---- view 1: garment vertices that WRAP the arm (radius bounded, or the hanging hem dominates)
        # Which body surface each garment vertex would land on if it were conformed: `find_nearest` returns a
        # POLYGON index, so the triangle is looked up and classified by the radius of its own corners.
        body_radius = [frame(p)[2] for p in body_pts]
        rows = {}
        for v, p in enumerate(g_pts):
            along, theta, radius = frame(p)
            if not (along_lo <= along <= along_hi):
                continue
            if abs(theta) < wedge_deg:
                continue
            if radius > L["arm_radius"] * 2.6:
                continue                      # the side panel further down the torso, not the pit
            nearest = body_tree.find_nearest(p)
            if nearest[0] is None:
                continue
            loc, nor, _idx, dist = nearest
            signed = (p - loc).dot(nor.normalized())
            # a vertex whose nearest body point is the ARM is wrapping the arm; one whose nearest point is
            # the TORSO is panel. They are different defects with different fixes, so they are counted apart.
            tri = body_tris[nearest[2]]
            body_r = sum(body_radius[i] for i in tri) / len(tri)
            lands = "onArm" if body_r <= L["arm_radius"] * 1.35 else "onTorso"
            wrap = "arm" if radius <= L["arm_radius"] * 1.35 else "torso"
            rows.setdefault("%s:%s:%s" % (wrap, lands, "piece%d" % rank[piece[v]]), []).append(
                (along, theta, radius, dist, signed, body_r))

        print("ARMPIT_GARMENT %s wedge=%.0f deg along=%.2f..%.2f"
              % (side, wedge_deg, along_lo, along_hi), flush=True)
        if not rows:
            # NOT AN EMPTY RESULT - A RESULT. "no garment vertex is under the arm" is a different defect from
            # "the cloth there is 30 mm proud", so print where the cloth actually is before concluding.
            buckets = {}
            for p in g_pts:
                along, theta, radius = frame(p)
                if radius < 0.22 and -0.10 <= along <= 0.40:
                    b = int(math.floor(theta / 30.0)) * 30
                    buckets[b] = buckets.get(b, 0) + 1
            print("  ARMPIT_DEBUG %s near-arm verts=%d theta(30deg buckets)=%s"
                  % (side, sum(buckets.values()),
                     " ".join("%+d:%d" % (k, buckets[k]) for k in sorted(buckets))), flush=True)
        for key in sorted(rows):
            vals = rows[key]
            ds = sorted(r[3] for r in vals)
            inside = sum(1 for r in vals if r[4] < -0.002)
            # radial distance to the arm axis separates the tube (about the arm radius) from the torso panel
            rad = sorted(r[2] for r in vals)
            print("  %-22s n=%-4d dist min=%.4f median=%.4f p90=%.4f max=%.4f m | radius %.3f..%.3f | "
                  "theta %.0f..%.0f | along %.2f..%.2f | inside=%d"
                  % (key, len(vals), ds[0], ds[len(ds) // 2], ds[min(len(ds) - 1, int(len(ds) * 0.9))], ds[-1],
                     rad[0], rad[-1], min(r[1] for r in vals), max(r[1] for r in vals),
                     min(r[0] for r in vals), max(r[0] for r in vals), inside), flush=True)
        agg = {}
        for key, vals in rows.items():
            agg.setdefault(":".join(key.split(":")[:2]), []).extend(vals)
        for wrap in sorted(agg):
            ds = sorted(v[3] for v in agg[wrap])
            print("  TOTAL %-14s n=%-4d dist min=%.4f median=%.4f p90=%.4f max=%.4f m"
                  % (wrap, len(ds), ds[0], ds[len(ds) // 2], ds[min(len(ds) - 1, int(len(ds) * 0.9))], ds[-1]),
                  flush=True)

        # ---- view 2: body vertices in the same wedge, and how much cloth sits on them
        crease = {"arm": [], "torso": []}
        for p in body_pts:
            along, theta, radius = frame(p)
            if not (along_lo <= along <= along_hi):
                continue
            if abs(theta) < wedge_deg:
                continue
            if radius > L["arm_radius"] * 2.6:
                continue
            crease["arm" if radius <= L["arm_radius"] * 1.35 else "torso"].append((along, theta, radius, p))
        for part in ("arm", "torso"):
            rows_b = crease[part]
            if not rows_b:
                print("ARMPIT_BODY %-4s %-5s crease=0" % (side, part), flush=True)
                continue
            scored = []
            for along, theta, radius, p in rows_b:
                nearest = g_tree.find_nearest(p)
                scored.append((1e9 if nearest[0] is None else nearest[3], along, theta, radius, p))
            dists = sorted(s[0] for s in scored)
            bare = sum(1 for d in dists if d > bare_m)
            print("ARMPIT_BODY %-4s %-5s crease=%-4d cloth dist min=%.4f median=%.4f p90=%.4f max=%.4f | "
                  "bare>%.3f m = %d (%.0f%%) | crease radius %.3f..%.3f m (arm %.3f)"
                  % (side, part, len(rows_b), dists[0], dists[len(dists) // 2],
                     dists[min(len(dists) - 1, int(len(dists) * 0.9))], dists[-1],
                     bare_m, bare, 100.0 * bare / len(rows_b),
                     min(c[2] for c in rows_b), max(c[2] for c in rows_b), L["arm_radius"]), flush=True)
            for dist, along, theta, radius, p in sorted(scored, reverse=True)[:4]:
                print("    WORST %-5s dist=%.4f m along=%.3f theta=%+.0f radius=%.3f world=(%.3f, %.3f, %.3f)"
                      % (part, dist, along, theta, radius, p.x, p.y, p.z), flush=True)
            hits = sum(1 for (_d, _a, _t, _r, p) in scored if in_band(p))
            print("    BAND %-5s %d of %d body vert(s) in this region are inside the chest-conform band"
                  % (part, hits, len(rows_b)), flush=True)

print("ARMPIT_DONE", flush=True)
