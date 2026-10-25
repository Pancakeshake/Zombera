"""Cold-verify the equipped master blend. Opens the SAVED file; reuses none of the equip run's state.

Checks, in the order that a mistake would hide:
  1. the two collections exist and hold the expected garments
  2. every garment is bound to ITS body's rig and to no other
  3. every garment vertex is weighted, and every group names a real bone of that rig
  4. each garment sits at its designed stand-off from its own body
  5. the `Clothes Source` originals were NOT mutated (still unweighted, unparented)
  6. the rest of the master is untouched: object/mesh/armature counts
  7. posing one rig moves that body's garments and NOT the other body's - the check that a modifier
     wired to the wrong armature cannot pass

Run:
  blender --background <equipped.blend> --python scripts/blender/VerifyEquippedInMaster.py -- \
      [--render DIR]
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="VerifyEquippedInMaster")
_p.add_argument("--report", default=r"A:\Zombera\clothes-fit\verify-equipped.txt")
_p.add_argument("--render", default=None)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])

REPORT = os.path.abspath(opts.report)
_lines = []


def log(msg=""):
    print(msg, flush=True)
    _lines.append(msg)
    try:
        os.makedirs(os.path.dirname(REPORT), exist_ok=True)
        with open(REPORT, "w", encoding="utf-8") as handle:
            handle.write("\n".join(_lines) + "\n")
    except OSError:
        pass


GARMENTS = ("White_Shirt", "Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack")
BODIES = {
    "Male": ("UMA_Human_Male", "Hips", "Weighted_Optimised_Clothes_Male", "_M"),
    "Female": ("UMA_Human_Female", "Hips_Female", "Weighted_Optimised_Clothes_Female", "_F"),
}
# the designed stand-off, same table the equip run uses
ON_BODY_MEDIAN = {"White_Shirt": 0.050, "Camo_Pants": 0.050, "Camo_Hat": 0.050,
                  "Camo_boots": 0.075, "Backpack": 0.320}

checks = {}


def check(name, ok, detail):
    checks[name] = bool(ok)
    log("  %-52s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def bvh_of(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return BVHTree.FromPolygons(verts, polys, all_triangles=False)


log("=" * 92)
log("COLD VERIFY: equipped clothes in the saved master")
log("=" * 92)
log("file: %s" % bpy.data.filepath)
log()

log("--- 6. the rest of the master ---")
n_obj, n_mesh, n_arm = len(bpy.data.objects), len(bpy.data.meshes), len(bpy.data.armatures)
log("  objects=%d meshes=%d armatures=%d collections=%d"
    % (n_obj, n_mesh, n_arm, len(bpy.data.collections)))
check("object count is 55 base + 10 garments", n_obj == 65, "%d objects" % n_obj)
check("armature count unchanged (13)", n_arm == 13, "%d armatures" % n_arm)

log()
log("--- 1. the two collections ---")
by_body = {}
for tag, (body_name, rig_name, coll_name, suffix) in BODIES.items():
    coll = bpy.data.collections.get(coll_name)
    check("collection %r exists" % coll_name, coll is not None,
          "%d objects" % (len(coll.objects) if coll else 0))
    if coll is None:
        continue
    names = sorted(o.name for o in coll.objects)
    expected = sorted(g + suffix for g in GARMENTS)
    check("%r holds the 5 garments" % coll_name, names == expected, "%s" % names)
    # Resolved with `.get()` and recorded: `bpy.data.objects[name]` raised KeyError here, INSIDE the loop
    # that reports the miss, so a master with a missing body aborted before `VERDICT` and before the
    # SystemExit at the end - the one file in this slice that gates on its checks had no report of the
    # likeliest failure. A missing object is now a FAIL like any other.
    body = bpy.data.objects.get(body_name)
    rig = bpy.data.objects.get(rig_name)
    check("%r body present" % body_name, body is not None,
          "found" if body else "MISSING - no check below can run for this body")
    check("%r rig present" % rig_name, rig is not None,
          "found" if rig else "MISSING - no check below can run for this body")
    if body is None or rig is None:
        continue
    by_body[tag] = (body, rig, [o for o in coll.objects])

log()
log("--- 2+3. binding and weights ---")
for tag, (body, rig, objs) in by_body.items():
    bone_names = {b.name for b in rig.data.bones}
    for obj in objs:
        base = obj.name[:-2]
        targets = [m.object.name for m in obj.modifiers if m.type == "ARMATURE" and m.object]
        check("%s bound to %s" % (obj.name, rig.name), targets == [rig.name], "%s" % targets)
        check("%s parented to its rig" % obj.name,
              obj.parent is not None and obj.parent.name == rig.name,
              "%s" % (obj.parent.name if obj.parent else "-"))
        unresolved = [g.name for g in obj.vertex_groups if g.name not in bone_names]
        check("%s groups resolve" % obj.name, not unresolved,
              "%d of %d name a real bone" % (len(obj.vertex_groups) - len(unresolved),
                                             len(obj.vertex_groups)))
        count = len(obj.data.vertices)
        unweighted = sum(1 for v in obj.data.vertices
                        if not any(g.weight > 0.0 for g in v.groups))
        check("%s fully weighted" % obj.name, unweighted == 0,
              "%d verts, %d unweighted" % (count, unweighted))

log()
log("--- 4. stand-off from its own body ---")
for tag, (body, rig, objs) in by_body.items():
    bvh = bvh_of(body)
    for obj in objs:
        base = obj.name[:-2]
        allowed = ON_BODY_MEDIAN.get(base)
        if allowed is None:
            # `obj.name[:-2]` maps a duplicate `White_Shirt_M.001` to `White_Shirt_M.0`, and the table
            # lookup then raised KeyError mid-run - again before the VERDICT. An unknown name is a FAIL.
            check("%s stand-off" % obj.name, False,
                  "unexpected name %r (base %r) - no designed stand-off; expected one of %s"
                  % (obj.name, base, ", ".join(sorted(GARMENTS))))
            continue
        pts = world_points(obj)
        dists = sorted(bvh.find_nearest(p, 2.0)[3] or 9.99 for p in pts)
        med = dists[len(dists) // 2]
        check("%s stand-off" % obj.name, med <= allowed,
              "median %.4f (allowed %.3f)" % (med, allowed))

log()
log("--- 5. the Clothes Source originals were not mutated ---")
source = bpy.data.collections.get("Clothes Source")
check("'Clothes Source' still exists", source is not None,
      "%d objects" % (len(source.objects) if source else 0))
if source is not None:
    names = sorted(o.name for o in source.objects)
    check("'Clothes Source' still holds the 5 originals", names == sorted(GARMENTS), "%s" % names)
    for obj in source.objects:
        marked = len(obj.vertex_groups) == 0 and obj.parent is None \
                 and not [m for m in obj.modifiers if m.type == "ARMATURE"]
        check("%s untouched" % obj.name, marked,
              "no groups, no parent, no armature modifier" if marked else "MODIFIED")

log()
log("--- 7. cross-rig isolation: posing one rig must not move the other body's clothes ---")
POSE_BONES = ("LeftArm", "LeftUpLeg", "LowerBack", "Head")
rest = {}
for tag, (body, rig, objs) in by_body.items():
    rest[tag] = {o.name: world_points(o) for o in objs}
for tag, (body, rig, objs) in by_body.items():
    # No single bone drives all five garments - a LeftArm rotation correctly moves nothing on trousers -
    # so each garment is credited with the bone that moves it most, exactly as the equip run does.
    own_best = {o.name: (0.0, "-") for o in objs}
    other_best = 0.0
    other_name = None
    for bone_name in POSE_BONES:
        bone = rig.pose.bones.get(bone_name)
        if bone is None:
            continue
        for pb in rig.pose.bones:
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (0.0, 0.0, 0.0)
        bone.rotation_mode = "XYZ"
        bone.rotation_euler = (math.radians(30.0), 0.0, 0.0)
        bpy.context.view_layer.update()
        for owner_tag, (owner_body, owner_rig, owner_objs) in by_body.items():
            for obj in owner_objs:
                now = world_points(obj)
                moved = max((a - b).length for a, b in zip(now, rest[owner_tag][obj.name]))
                if owner_tag == tag:
                    if moved > own_best[obj.name][0]:
                        own_best[obj.name] = (moved, bone_name)
                elif moved > other_best:
                    other_best = moved
                    other_name = "%s via %s" % (obj.name, bone_name)
        bone.rotation_euler = (0.0, 0.0, 0.0)
        bpy.context.view_layer.update()
    for obj in objs:
        moved, bone = own_best[obj.name]
        check("%s follows %s" % (obj.name, rig.name), moved > 0.005,
              "moved %.4f m when %s turns 30 deg" % (moved, bone))
    check("nothing on the other body follows %s" % rig.name, other_best < 1e-6,
          "largest wrong-rig movement %.6f m%s"
          % (other_best, (" (%s)" % other_name) if other_name else ""))
    for pb in rig.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

if opts.render:
    outdir = os.path.abspath(opts.render)
    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene
    avail = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    scene.render.engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES")
                                if c in avail), scene.render.engine)
    world = bpy.data.worlds.get("v") or bpy.data.worlds.new("v")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world
    for name, rot, e in (("vk", (0.95, 0.15, 0.6), 4.0), ("vf", (1.2, -0.9, -2.4), 1.6)):
        ld = bpy.data.lights.new(name, type="SUN")
        ld.energy = e
        ob = bpy.data.objects.new(name, ld)
        ob.rotation_euler = rot
        scene.collection.objects.link(ob)
    cd = bpy.data.cameras.new("vc")
    cd.lens = 55
    cam = bpy.data.objects.new("vc", cd)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 1100, 760
    for tag, (body, rig, objs) in by_body.items():
        keep = {body.name} | {o.name for o in objs}
        hidden = []
        for o in bpy.data.objects:
            if o.type == "MESH" and o.name not in keep and not o.hide_render:
                o.hide_render = True
                hidden.append(o)
        pts = []
        for n in keep:
            pts.extend(world_points(bpy.data.objects[n]))
        xs = [p.x for p in pts]
        ys = [p.y for p in pts]
        zs = [p.z for p in pts]
        centre = Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (min(zs) + max(zs)) / 2))
        reach = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
        for view, d in (("front", Vector((0.0, -1.0, 0.06))),
                        ("three_quarter", Vector((-0.85, -0.85, 0.25)))):
            cam.location = centre + d.normalized() * reach * 1.7
            cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
            scene.render.filepath = os.path.join(outdir, "%s-%s.png" % (tag.lower(), view))
            bpy.ops.render.render(write_still=True)
            log("  rendered %s" % scene.render.filepath)
        for o in hidden:
            o.hide_render = False

log()
passed = sum(1 for v in checks.values() if v)
failed = sorted(k for k, v in checks.items() if not v)
log("  %d / %d checks passed" % (passed, len(checks)))
if failed:
    log("  FAILED: %s" % ", ".join(failed))
log()
log("VERDICT: %s" % ("PASS" if not failed else "FAIL"))
if failed:
    raise SystemExit("cold verify failed")
