"""Which pipeline stage is CREATING the crease? Render each stage combination and score it.

The metrics and the picture disagreed: after adding settle + equidistribute + final relax, the female
shirt scored well (folds 3.65%, bunching 9.8%) while the render showed a crease across her chest. An
earlier sweep variant that had only conform + teleport clearance looked clean. So a LATER stage is the
cause, and the only way to find which is to render the combinations.

One Blender session, one render per combination.

Run:
  blender --background <master.blend> --python scripts/blender/CompareShirtStages.py -- \
      --body Female --garment White_Shirt --render A:\Zombera\clothes-fit\stages
"""

import argparse
import os
import sys

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import garment_fit            # noqa: E402
import garment_metrics        # noqa: E402
import EquipClothesOnUmaBody as eq   # noqa: E402

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="CompareShirtStages")
_p.add_argument("--body", default="Female")
_p.add_argument("--garment", default="White_Shirt")
_p.add_argument("--render", default=None)
_p.add_argument("--standoff", type=float, default=0.015)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])

BODY = eq.BODIES[opts.body]
body = bpy.data.objects[BODY["mesh"]]
rig = bpy.data.objects[BODY["rig"]]
L = eq.measure_body(body, rig)
bvh_data = eq.body_bvh(body)
surface = garment_fit.BodySurface(bvh_data["verts"], bvh_data["polys"], bvh_data["bvh"])

src = bpy.data.objects[opts.garment]
work = src.copy()
work.data = src.data.copy()
work.data.transform(work.matrix_world)
work.matrix_world = Matrix.Identity(4)
source_points = [v.co.copy() for v in work.data.vertices]
tris = [tuple(ply.vertices) for ply in work.data.polygons]
source_lengths = [((e.vertices[0], e.vertices[1]),
                   (work.data.vertices[e.vertices[0]].co
                    - work.data.vertices[e.vertices[1]].co).length) for e in work.data.edges]

print("=" * 104)
print("STAGE COMPARISON  %s on %s" % (opts.garment, body.name))
print("=" * 104)

CONFORM = dict(standoff=opts.standoff, iterations=5, smooth_passes=2, relax_passes=12,
               relax_strength=0.6, boundary_scale=0.25)


def base():
    return eq.PLACERS[opts.garment]([p.copy() for p in source_points], L, work)


def teleport(pts):
    for _ in range(2):
        pts, _s = eq.clear_penetration(pts, bvh_data["bvh"], opts.standoff)
    return pts


def settle(pts, passes=10, step=0.008):
    pts, _s = garment_fit.settle(pts, tris, surface, standoff=opts.standoff, passes=passes,
                                 smooth_passes=2, max_step=step)
    return pts


def equil(pts, passes=12):
    pts, _s = garment_fit.equidistribute(pts, tris, surface, standoff=opts.standoff,
                                         passes=passes, strength=0.5, hold_boundary=True)
    return pts


def iron(pts, passes=12):
    pts, _s = garment_fit.relax_tangential(pts, tris, surface, passes=passes, strength=0.45,
                                           preserve_standoff=opts.standoff * 0.6)
    pts, _s2 = garment_fit.settle(pts, tris, surface, standoff=opts.standoff, passes=4,
                                  smooth_passes=2, max_step=0.008)
    return pts


CASES = [
    ("A conform+teleport", lambda: teleport(garment_fit.conform(base(), tris, surface, **CONFORM)[0])),
    ("B conform+settle", lambda: settle(garment_fit.conform(base(), tris, surface, **CONFORM)[0])),
    ("C +equidistribute", lambda: equil(settle(garment_fit.conform(base(), tris, surface, **CONFORM)[0]))),
    ("D +equidist+iron", lambda: iron(equil(settle(garment_fit.conform(base(), tris, surface, **CONFORM)[0])))),
    ("E conform+equidist", lambda: equil(garment_fit.conform(base(), tris, surface, **CONFORM)[0])),
    ("F conform+iron", lambda: iron(garment_fit.conform(base(), tris, surface, **CONFORM)[0])),
    ("G settle only", lambda: settle(base())),
    ("H settle gentle(40x4mm)", lambda: settle(settle(base(), 40, 0.004), 10, 0.004)),
]

results = []
for label, make in CASES:
    pts = make()
    m = garment_metrics.analyse(pts, tris, surface,
                                garment_bvh=BVHTree.FromPolygons(pts, tris, all_triangles=False),
                                source_lengths=source_lengths)
    results.append((label, m, pts))
    print("  " + garment_metrics.line(label, m))

if opts.render:
    outdir = os.path.abspath(opts.render)
    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene
    avail = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    scene.render.engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES")
                                if c in avail), scene.render.engine)
    world = bpy.data.worlds.get("cs") or bpy.data.worlds.new("cs")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world
    for n, rot, e in (("csk", (0.95, 0.15, 0.6), 4.0), ("csf", (1.2, -0.9, -2.4), 1.6)):
        ld = bpy.data.lights.new(n, type="SUN")
        ld.energy = e
        ob = bpy.data.objects.new(n, ld)
        ob.rotation_euler = rot
        scene.collection.objects.link(ob)
    cd = bpy.data.cameras.new("csc")
    cd.lens = 70
    cam = bpy.data.objects.new("csc", cd)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 640, 640

    hidden = []
    for o in bpy.data.objects:
        if o.type == "MESH" and o.name != body.name and not o.hide_render:
            o.hide_render = True
            hidden.append(o)

    body_pts = eq.evaluated_world_points(body)
    zlo = min(p.z for p in body_pts)
    zhi = max(p.z for p in body_pts)
    band = [p for p in body_pts if zlo + 0.62 * (zhi - zlo) <= p.z <= zlo + 0.90 * (zhi - zlo)]
    centre = Vector(((min(p.x for p in band) + max(p.x for p in band)) / 2,
                     (min(p.y for p in band) + max(p.y for p in band)) / 2,
                     (min(p.z for p in band) + max(p.z for p in band)) / 2))
    reach = max(max(p.x for p in band) - min(p.x for p in band),
                max(p.z for p in band) - min(p.z for p in band))

    for label, _m, pts in results:
        me = bpy.data.meshes.new("CS")
        me.from_pydata([tuple(p) for p in pts], [], [list(t) for t in tris])
        me.update()
        if src.data.materials and src.data.materials[0]:
            me.materials.append(src.data.materials[0])
        ob = bpy.data.objects.new("CS", me)
        scene.collection.objects.link(ob)
        direction = Vector((-0.55, -1.0, 0.12)).normalized()
        cam.location = centre + direction * reach * 2.1
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(outdir, "%s.png" % label.replace(" ", "-"))
        bpy.ops.render.render(write_still=True)
        print("  rendered %s" % scene.render.filepath)
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.meshes.remove(me)

    for o in hidden:
        o.hide_render = False

print("COMPARE_DONE")
