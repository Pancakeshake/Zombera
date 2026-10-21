"""Sweep conform parameters for one garment and rank the results, in a single Blender session.

Reloading a 289 MB master per candidate costs ~20 s and hides the comparison; the geometry work itself
is milliseconds. This opens the file once, re-places the garment from its source for every candidate,
scores each with `garment_metrics`, and prints a ranked table.

Nothing is saved unless --output is given, and then only the best candidate is written.

Run:
  blender --background <master.blend> --python scripts/blender/SweepShirtFit.py -- \
      --body Male --garment White_Shirt
"""

import argparse
import os
import sys

import bpy
from mathutils import Matrix
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import garment_fit            # noqa: E402
import garment_metrics        # noqa: E402
import EquipClothesOnUmaBody as eq   # noqa: E402

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="SweepShirtFit")
_p.add_argument("--body", default="Male")
_p.add_argument("--garment", default="White_Shirt")
_p.add_argument("--output", default=None)
_p.add_argument("--sleeve-strengths", default="1.0,0.6,0.35")
_p.add_argument("--ramps", default="0.05,0.10,0.16",
                help="sleeve-drop ramp widths in metres. A graded rotation stretches the edges that "
                     "straddle the ramp, so this is the knob for the stretch spike")
_p.add_argument("--render", default=None,
                help="render the top candidates onto the body in this directory, for a visual call")
_p.add_argument("--render-top", type=int, default=3)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])

BODY = eq.BODIES[opts.body]
body = bpy.data.objects[BODY["mesh"]]
rig = bpy.data.objects[BODY["rig"]]
L = eq.measure_body(body, rig)
bvh_data = eq.body_bvh(body)
surface = garment_fit.BodySurface(bvh_data["verts"], bvh_data["polys"], bvh_data["bvh"])

print("=" * 110)
print("SWEEP %s on %s" % (opts.garment, body.name))
print("=" * 110)
print("  body: height %.4f  shoulder_half_width %.4f  arm angle %.2f deg"
      % (L["height"], L["shoulder_half_width"], L["arm_angle_deg"]))

# ---------------------------------------------------------------- the source, baked to world metres
src = bpy.data.objects[opts.garment]
work = src.copy()
work.data = src.data.copy()
work.data.transform(work.matrix_world)
work.matrix_world = Matrix.Identity(4)
source_points = [v.co.copy() for v in work.data.vertices]
tris = [tuple(ply.vertices) for ply in work.data.polygons]
source_lengths = [((e.vertices[0], e.vertices[1]),
                   (work.data.vertices[e.vertices[0]].co
                    - work.data.vertices[e.vertices[1]].co).length)
                  for e in work.data.edges]
print("  source: %d verts, %d tris, %d edges"
      % (len(source_points), len(tris), len(source_lengths)))


def placed_points():
    """Full placement exactly as the equip pipeline does it, from the pristine source each time."""
    return eq.PLACERS[opts.garment]([p.copy() for p in source_points], L, work)


def sleeve_mask(points, strength_sleeve):
    """1.0 on the torso, damped outboard of the shoulder joint where the sleeve is."""
    inner = L["shoulder_half_width"]
    outer = inner + 0.05
    out = []
    for p in points:
        d = abs(p.x - L["centre_x"])
        if d <= inner:
            out.append(1.0)
            continue
        t = min(1.0, (d - inner) / (outer - inner))
        out.append(1.0 + (strength_sleeve - 1.0) * t)
    return out


def evaluate(label, points, garment_bvh_tris):
    m = garment_metrics.analyse(points, tris, surface,
                                garment_bvh=BVHTree.FromPolygons(points, tris, all_triangles=False),
                                source_lengths=source_lengths)
    return label, m


candidates = []
points_by_label = {}          # so the render pass can show exactly what was scored


# ---------------------------------------------------------------- reference: no conform at all
base = placed_points()
for _ in range(2):
    base, _stats = eq.clear_penetration(base, bvh_data["bvh"], 0.015)
candidates.append(evaluate("A no-conform", base, tris))

sleeve_strengths = [float(v) for v in opts.sleeve_strengths.split(",") if v.strip()]

variants = []
for relax in (4, 12, 20):
    for rstrength in (0.35, 0.6):
        variants.append((
            "relax%d s%.2f" % (relax, rstrength),
            dict(standoff=0.015, iterations=6, smooth_passes=2, relax_passes=relax,
                 relax_strength=rstrength, boundary_scale=0.25),
            0.5))

best = None
for label, params, sleeve in variants:
    pts = placed_points()
    if sleeve < 1.0:
        pts, _cstats = garment_fit.conform(pts, tris, surface,
                                           strength=sleeve_mask(pts, sleeve), **params)
    else:
        pts, _cstats = garment_fit.conform(pts, tris, surface, **params)
    for _ in range(2):
        pts, _stats = eq.clear_penetration(pts, bvh_data["bvh"], params["standoff"])
    entry = evaluate(label, pts, tris)
    candidates.append(entry)
    points_by_label[label] = [p.copy() for p in pts]
    s = garment_metrics.score(entry[1])
    if best is None or s < best[0]:
        best = (s, label, pts, params)

# ---------------------------------------------------------------- ramp sweep, no conform
# The stretch spike is created by the PLACEMENT, before any conforming, so it is measured with the
# conform pass off: that isolates the ramp from everything else.
print()
print("RAMP SWEEP (placement only) - watch the stretch figure")
print("-" * 110)
for ramp in [float(v) for v in opts.ramps.split(",") if v.strip()]:
    eq.opts.sleeve_ramp = ramp
    pts = placed_points()
    raw = evaluate("ramp %.2f placement" % ramp, pts, tris)
    pts2 = [p.copy() for p in pts]
    for _ in range(2):
        pts2, _stats = eq.clear_penetration(pts2, bvh_data["bvh"], 0.015)
    cleared = evaluate("ramp %.2f +clearance" % ramp, pts2, tris)
    capped, lstats = garment_fit.limit_stretch(pts2, source_lengths, max_ratio=1.6)
    for _ in range(2):
        capped, _stats = eq.clear_penetration(capped, bvh_data["bvh"], 0.015)
    strained = evaluate("ramp %.2f +clear+cap" % ramp, capped, tris)
    for entry in (raw, cleared, strained):
        candidates.append(entry)
        points_by_label[entry[0]] = None      # placement variants are not re-rendered
        print("  " + garment_metrics.line(entry[0], entry[1]))
eq.opts.sleeve_ramp = 0.05

# ---------------------------------------------------------------- the settled pipeline
# Best-known conform settings, then three different finishing strategies, so the "teleporting clearance"
# defect can be separated from the fit itself.
print()
print("FINISHING STRATEGY (ramp 0.16, conform J settings)")
print("-" * 110)
eq.opts.sleeve_ramp = 0.16
BEST_CONFORM = dict(standoff=0.015, iterations=5, smooth_passes=2, relax_passes=4,
                    boundary_scale=0.25)


def finish(label, pts):
    pts = [p.copy() for p in pts]
    for _ in range(2):
        pts, _s = eq.clear_penetration(pts, bvh_data["bvh"], 0.015)
    return [pts, label]


for label, mode in (("teleport only", "teleport"),
                    ("settle only", "settle"),
                    ("conform+teleport", "conform+teleport"),
                    ("conform+settle", "conform+settle"),
                    ("conform+settle+cap", "conform+settle+cap")):
    pts = placed_points()
    if mode.startswith("conform"):
        strength = sleeve_mask(pts, 0.5)
        pts, _c = garment_fit.conform(pts, tris, surface, strength=strength, **BEST_CONFORM)
    if mode.endswith("teleport"):
        for _ in range(2):
            pts, _s = eq.clear_penetration(pts, bvh_data["bvh"], 0.015)
    elif "settle" in mode:
        pts, _s = garment_fit.settle(pts, tris, surface, standoff=0.015, passes=10,
                                     smooth_passes=2, max_step=0.008, strength=sleeve_mask(pts, 0.5))
    if mode.endswith("+cap"):
        pts, _c = garment_fit.limit_stretch(pts, source_lengths, max_ratio=1.6, passes=6)
        pts, _s = garment_fit.settle(pts, tris, surface, standoff=0.015, passes=6,
                                     smooth_passes=2, max_step=0.006, strength=sleeve_mask(pts, 0.5))
    entry = evaluate(label, pts, tris)
    candidates.append(entry)
    points_by_label[label] = [p.copy() for p in pts]
    print("  " + garment_metrics.line(*entry))
eq.opts.sleeve_ramp = 0.05

print()
print("RESULTS  (lower score is better)")
print("-" * 110)
ranked = sorted(candidates, key=lambda c: garment_metrics.score(c[1]))
for label, m in ranked:
    print("  " + garment_metrics.line(label, m))

# ---------------------------------------------------------------- visual comparison
# The score is a proxy. Renders of the top few on the actual body are what decide it, so this writes
# one image per candidate instead of asking anyone to trust a number.
if opts.render:
    from mathutils import Vector
    outdir = os.path.abspath(opts.render)
    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene
    avail = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    scene.render.engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES")
                                if c in avail), scene.render.engine)
    world = bpy.data.worlds.get("sw") or bpy.data.worlds.new("sw")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world
    for n, rot, e in (("swk", (0.95, 0.15, 0.6), 4.0), ("swf", (1.2, -0.9, -2.4), 1.6)):
        ld = bpy.data.lights.new(n, type="SUN")
        ld.energy = e
        ob = bpy.data.objects.new(n, ld)
        ob.rotation_euler = rot
        scene.collection.objects.link(ob)
    cd = bpy.data.cameras.new("swc")
    cd.lens = 70
    cam = bpy.data.objects.new("swc", cd)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 720, 720

    hidden = []
    for o in bpy.data.objects:
        if o.type == "MESH" and o.name != body.name and not o.hide_render:
            o.hide_render = True
            hidden.append(o)

    body_pts = eq.evaluated_world_points(body)
    low = Vector((min(p.x for p in body_pts), min(p.y for p in body_pts), min(p.z for p in body_pts)))
    high = Vector((max(p.x for p in body_pts), max(p.y for p in body_pts), max(p.z for p in body_pts)))
    top_z = low.z + 0.90 * (high.z - low.z)
    chest = [p for p in body_pts if top_z - 0.30 * (high.z - low.z) <= p.z <= top_z]
    centre = Vector(((min(p.x for p in chest) + max(p.x for p in chest)) / 2,
                     (min(p.y for p in chest) + max(p.y for p in chest)) / 2,
                     (min(p.z for p in chest) + max(p.z for p in chest)) / 2))
    reach = max(max(p.x for p in chest) - min(p.x for p in chest),
                max(p.z for p in chest) - min(p.z for p in chest))

    for rank, (label, m) in enumerate(ranked[:opts.render_top]):
        pts = points_by_label.get(label)
        if pts is None:
            print("  (no stored points for %r, skipped)" % label)
            continue
        me = bpy.data.meshes.new("CAND_%d" % rank)
        me.from_pydata([tuple(p) for p in pts], [], [list(t) for t in tris])
        me.update()
        if src.data.materials and src.data.materials[0]:
            me.materials.append(src.data.materials[0])
        ob = bpy.data.objects.new("CAND_%d" % rank, me)
        scene.collection.objects.link(ob)
        ob.hide_render = False

        direction = Vector((-0.55, -1.0, 0.12)).normalized()
        cam.location = centre + direction * reach * 2.1
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        safe = label.replace(" ", "-").replace("+", "_").replace(".", "")
        scene.render.filepath = os.path.join(outdir, "%d-%s.png" % (rank, safe))
        bpy.ops.render.render(write_still=True)
        print("  rendered %s" % scene.render.filepath)

        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.meshes.remove(me)

    for o in hidden:
        o.hide_render = False

print()
print("BEST: %s  (score %.2f)" % (best[1], best[0]))
print("SWEEP_DONE")
