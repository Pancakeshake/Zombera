"""STAGE 2 of the garment pipeline: ADJUST -- swing the sleeves onto the UMA A-pose arm axis.

WHY THE FALLOFF IS GEODESIC, NOT A FUNCTION OF |x|. The first version of this blended the rotation
across the shoulder using `(|x| - x0) / band`. That shears everything at the same x by the same amount,
so the chest, the shoulder cap and the sleeve all move differently and the sleeve flattens into a paddle
-- visible in the render, while the Cuff's direction measured correctly. Distance ALONG THE SURFACE from
the cuff is the right quantity: it is 0 at the cuff, ~L at the shoulder, and continues rising across the
chest, so one smooth ramp driven by it rotates the sleeve rigidly and leaves the torso untouched.

The sleeve axis is measured from the CUFF BOUNDARY LOOP's best-fit plane normal -- a cuff is exactly one
closed loop and the normal of its plane IS the arm axis -- never from a thresholded vertex selection,
which was tried and reported a T-posed shirt as "83 degrees below horizontal".

Usage:
    blender --background --factory-startup --python shirt_stage2_adjust.py --
        --src <blend> --out <dir> [--obj Shirt_A] [--name Shirt_A2]
        [--near 0.90] [--far 1.25] [--dry-run]
"""
import argparse
import json
import math
import os
import sys
from collections import deque

import bmesh
import bpy
import numpy as np
from mathutils import Quaternion, Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_stage2_adjust")
p.add_argument("--src", required=True)
p.add_argument("--out", required=True)
p.add_argument("--obj", default=None)
p.add_argument("--name", default=None)
p.add_argument("--near", type=float, default=0.90, help="full rotation out to this fraction of sleeve length")
p.add_argument("--far", type=float, default=1.25, help="no rotation beyond this fraction of sleeve length")
p.add_argument("--dry-run", action="store_true", dest="dry")
opts = p.parse_args(raw)

os.makedirs(opts.out, exist_ok=True)


def say(text):
    print(text, flush=True)


bpy.ops.wm.open_mainfile(filepath=opts.src)
ob = bpy.data.objects[opts.obj] if opts.obj else max(
    (o for o in bpy.data.objects if o.type == "MESH"), key=lambda o: len(o.data.polygons))
if opts.name:
    ob.name = opts.name
    ob.data.name = opts.name

# Work in world space so every measurement below is directly comparable to the rig's.
bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
me = ob.data
n = len(me.vertices)
say("S2 obj=%s verts=%d faces=%d" % (ob.name, n, len(me.polygons)))

# The UMA bind pose, measured from the rig itself (probe_rest_arm_pose.py).
UM_L = Vector((+0.713, +0.115, -0.691)).normalized()
UM_R = Vector((-0.713, +0.115, -0.691)).normalized()
TARGET_DEG = math.degrees(math.asin(-UM_L.z))
say("S2 target arm axis L=%s R=%s -> %.2f deg below horizontal"
    % (tuple(round(v, 3) for v in UM_L), tuple(round(v, 3) for v in UM_R), TARGET_DEG))


def boundary_loops():
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    adj = {}
    for e in boundary:
        for v in e.verts:
            adj.setdefault(v.index, []).append(e)
    loops, used = [], set()
    for e in boundary:
        if e.index in used:
            continue
        comp, stack = [], [e]
        used.add(e.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for v in cur.verts:
                for ne in adj.get(v.index, []):
                    if ne.index not in used:
                        used.add(ne.index)
                        stack.append(ne)
        loops.append(comp)
    out = []
    for comp in sorted(loops, key=len, reverse=True):
        vs = sorted({v.index for e in comp for v in e.verts})
        P = np.array([[*bm.verts[j].co] for j in vs], dtype=float)
        c = P.mean(axis=0)
        d = P - c
        _w, vecs = np.linalg.eigh(d.T @ d / max(1, len(P)))
        out.append({"edges": len(comp), "verts": vs, "centre": Vector(c),
                    "radius": float(np.linalg.norm(d, axis=1).mean()),
                    "normal": Vector(vecs[:, 0])})
    bm.free()
    return out


def measure_loop(loop):
    """Re-measure a loop's centre/normal from CURRENT geometry, using the same vertex set."""
    pts = [me.vertices[j].co for j in loop["verts"]]
    P = np.array([[*q] for q in pts], dtype=float)
    c = P.mean(axis=0)
    d = P - c
    _w, vecs = np.linalg.eigh(d.T @ d / max(1, len(P)))
    return Vector(c), Vector(vecs[:, 0])


def classify(loops):
    big = [l for l in loops if l["edges"] >= 20]
    collar = max(big, key=lambda l: l["centre"].z)
    others = [l for l in big if l is not collar]
    hem = min(others, key=lambda l: l["centre"].z)
    rest = [l for l in others if l is not hem]
    cuffs = sorted(rest, key=lambda l: -abs(l["centre"].x))[:2]
    return hem, collar, cuffs


loops = boundary_loops()
hem, collar, cuffs = classify(loops)
# The shoulder line is the bottom of the neck hole. (Using the collar loop's widest-in-x vertices
# instead put the pivot at the TOP of the collar, z=0.455, and the sleeve swung the wrong way.)
z_shoulder = collar["centre"].z - collar["radius"]
say("S2 hem edges=%d z=%.3f r=%.3f | collar edges=%d z=%.3f r=%.3f | z_shoulder=%.4f"
    % (hem["edges"], hem["centre"].z, hem["radius"], collar["edges"], collar["centre"].z,
       collar["radius"], z_shoulder))
say("S2 cuffs: %s" % [(c["edges"], round(c["centre"].x, 3), round(c["centre"].z, 3)) for c in cuffs])

# ---- surface adjacency, for geodesic distance ---------------------------------
co = [v.co.copy() for v in me.vertices]
adj = [[] for _ in range(n)]
for e in me.edges:
    a, b = e.vertices
    w = (co[a] - co[b]).length
    adj[a].append((b, w))
    adj[b].append((a, w))

report = {"src": opts.src, "z_shoulder": round(z_shoulder, 4), "sleeves": []}

for cuff in cuffs:
    side = 1.0 if cuff["centre"].x > 0 else -1.0
    target = UM_L if side > 0 else UM_R

    axis = cuff["normal"].copy().normalized()
    if axis.x * side < 0:
        axis = -axis                        # orient outward: shoulder -> cuff
    angle_before = math.degrees(math.asin(max(-1.0, min(1.0, -axis.z))))
    q = axis.rotation_difference(target)

    # Self-check the rotation itself before it is applied to anything.
    check = q @ axis
    say("S2 rotation check: q@axis=%s target=%s err=%.4f deg"
        % (tuple(round(v, 4) for v in check), tuple(round(v, 4) for v in target),
           math.degrees(check.angle(target))))

    C = cuff["centre"]
    k = (z_shoulder - C.z) / max(1e-6, -axis.z)     # walk BACK from the cuff to the shoulder line
    S = C - axis * k
    L = (C - S).length

    # Geodesic distance from this cuff, so the ramp follows the SURFACE, not a world axis.
    INF = float("inf")
    dist = [INF] * n
    dq = deque()
    for j in cuff["verts"]:
        dist[j] = 0.0
        dq.append(j)
    while dq:
        u = dq.popleft()
        du = dist[u]
        for v, w in adj[u]:
            nd = du + w
            if nd < dist[v] - 1e-9:
                dist[v] = nd
                dq.append(v)
    reach = sum(1 for d in dist if d < INF)

    near, far = opts.near * L, opts.far * L
    say("S2 side=%+.0f before=%.2f deg rotate=%.2f deg | C=(%+.3f, %+.3f, %+.3f) r=%.3f"
        % (side, angle_before, math.degrees(q.angle), C.x, C.y, C.z, cuff["radius"]))
    say("S2 side=%+.0f shoulder=(%+.3f, %+.3f, %+.3f) sleeve_len L=%.3f blend d=[%.3f..%.3f] reached=%d/%d"
        % (side, S.x, S.y, S.z, L, near, far, reach, n))

    moved = 0
    if not opts.dry:
        for v in me.vertices:
            d = dist[v.index]
            if d >= far:
                continue
            t = 1.0 if d <= near else (far - d) / max(1e-6, far - near)
            t = t * t * (3.0 - 2.0 * t)
            if t <= 1e-4:
                continue
            moved += 1
            qs = Quaternion(q.axis, q.angle * t)
            v.co = S + qs @ (v.co - S)
    say("S2 side=%+.0f moved_verts=%d" % (side, moved))

    # Verify on the SAME vertices, so a re-classification cannot silently measure a different loop.
    c_after, n_after = measure_loop(cuff)
    a2 = n_after.copy().normalized()
    if a2.x * side < 0:
        a2 = -a2
    ang_after = math.degrees(math.asin(max(-1.0, min(1.0, -a2.z))))
    say("S2 VERIFY side=%+.0f angle %.2f -> %.2f deg (target %.2f)  centre z %.3f -> %.3f  err=%.2f deg"
        % (side, angle_before, ang_after, TARGET_DEG, C.z, c_after.z,
           math.degrees(a2.angle(target))))

    report["sleeves"].append({
        "side": side, "angle_before_deg": round(angle_before, 2),
        "angle_after_deg": round(ang_after, 2), "angle_target_deg": round(TARGET_DEG, 2),
        "axis_err_deg": round(math.degrees(a2.angle(target)), 2),
        "cuff_centre_before": [round(float(x), 4) for x in C],
        "cuff_centre_after": [round(float(x), 4) for x in c_after],
        "shoulder": [round(float(x), 4) for x in S], "sleeve_len": round(L, 4),
        "moved_verts": moved,
    })

bpy.context.view_layer.update()

if opts.dry:
    say("S2 DRY RUN -- nothing written")
    print("DONE_STAGE2_DRY")
    raise SystemExit(0)

out_blend = os.path.join(opts.out, "%s.blend" % ob.name)
bpy.ops.wm.save_as_mainfile(filepath=out_blend)
report["out"] = out_blend
with open(os.path.join(opts.out, "stage2-adjust.json"), "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=2)
say("S2 SAVED %s" % out_blend)
print("DONE_STAGE2")
