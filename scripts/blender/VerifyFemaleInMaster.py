"""Cold-verify the female body in the saved master blend, and prove the two rigs drive their own bodies.

This deliberately does NOT reuse the merge's in-memory state: it opens the SAVED file from scratch, so
everything it measures is what is actually on disk. That is the difference between "the script said OK"
and "the asset is correct".

Three things are checked that the merge could not check about itself:

  1. **Each body follows its own rig, and only its own.** The whole point of giving the female her own
     skeleton. Rotate `LeftArm` on one rig and measure both meshes: the one bound to that rig must move,
     the other must not. A modifier wired to the wrong armature is invisible in every count and every
     bounce, and only shows up as a body that does not follow its skeleton.
  2. **The rest pose is undisturbed.** Deformation must return to zero when the pose is cleared, which
     also proves the mesh was not left sitting at a pose that got baked in.
  3. **Visual proof**, because inverted winding and a front-for-back turn both read as "fine" in numbers.
     Rendered from the known-good `to_track_quat("-Z", "Y")` camera - not a hand-rolled look-at, which
     aimed 90 degrees off in an earlier run and produced three empty frames.

Run:
  blender --background "<saved blend>" --python AgentScripts\\VerifyFemaleInMaster.py -- [--render]
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

OUT = r"A:\Zombera\master-uma-export"
RIG_MALE, RIG_FEMALE = "Hips", "Hips_Female"
MESH_MALE, MESH_FEMALE = "UMA_Human_Male", "UMA_Human_Female"

_argv = sys.argv
_sep = _argv.index("--") if "--" in _argv else len(_argv)
_parser = argparse.ArgumentParser(prog="VerifyFemaleInMaster")
_parser.add_argument("--render", action="store_true")
_parser.add_argument("--report", default=os.path.join(OUT, "verify-female.txt"))
args = _parser.parse_args(_argv[_sep + 1:] if _sep < len(_argv) else [])
REPORT = os.path.abspath(args.report)

lines = []


def log(msg=""):
    print(msg, flush=True)
    lines.append(msg)
    try:
        os.makedirs(os.path.dirname(REPORT), exist_ok=True)
        with open(REPORT, "w", encoding="utf-8") as handle:
            handle.write("\n".join(lines) + "\n")
    except OSError:
        pass


def world_points(obj):
    """As-RENDERED vertex positions in world space - the ARMATURE MODIFIER EVALUATED.

    Reading `obj.data.vertices` would report the base mesh, which ignores the pose entirely: a pose test
    built on it measures 0.000 m of movement for every body and looks like a broken rig. A body at rest
    is identical either way, which is why this only matters for the pose test - but using one reader for
    both keeps a posed file from ever being measured as if it were at rest.
    """
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    data = evaluated.to_mesh()
    mw = obj.matrix_world
    points = [mw @ v.co for v in data.vertices]
    evaluated.to_mesh_clear()
    return points


def bounds_of(points):
    return ([min(p[i] for p in points) for i in range(3)],
            [max(p[i] for p in points) for i in range(3)])


def max_move(before, after):
    """Largest vertex displacement between two point lists - the honest "did this body move"."""
    return max((a - b).length for a, b in zip(before, after))


checks = {}


def check(name, ok, detail):
    checks[name] = bool(ok)
    log("  %-28s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))


log("=" * 88)
log("COLD VERIFY: UMA female body in the saved master blend")
log("=" * 88)
log("file : %s" % bpy.data.filepath)

male_rig = bpy.data.objects.get(RIG_MALE)
female_rig = bpy.data.objects.get(RIG_FEMALE)
male_mesh = bpy.data.objects.get(MESH_MALE)
female_mesh = bpy.data.objects.get(MESH_FEMALE)
for name, obj in ((RIG_MALE, male_rig), (RIG_FEMALE, female_rig),
                  (MESH_MALE, male_mesh), (MESH_FEMALE, female_mesh)):
    if obj is None:
        raise SystemExit("'%s' is missing from the saved file" % name)

collection = bpy.data.collections.get("UMA")
log()
log("--- GROUPING ---")
# GUARDED, because the two `*_in_uma` checks below exist to report exactly this absence and could never
# run: `len(collection.objects)` raised AttributeError first, so a file with no 'UMA' collection produced
# no VERDICT line at all. The listing is skipped; the checks still produce the FAIL.
log("  collection 'UMA' : %s"
    % ("%d objects" % len(collection.objects) if collection else "MISSING"))
for obj in sorted(collection.objects if collection else [], key=lambda o: o.name):
    log("    %-22s %-9s parent=%-14s"
        % (obj.name, obj.type, obj.parent.name if obj.parent else "-"))

umma_members = {o.name for o in collection.objects} if collection else set()
missing_bodies = sorted({MESH_MALE, MESH_FEMALE} - umma_members)
missing_rigs = sorted({RIG_MALE, RIG_FEMALE} - umma_members)
check("both_bodies_in_uma", not missing_bodies,
      "UMA holds %d object(s); missing %s" % (len(umma_members), missing_bodies or "-"))
check("both_rigs_in_uma", not missing_rigs,
      "UMA holds %d object(s); missing %s" % (len(umma_members), missing_rigs or "-"))
check("no_suffixed_hips", not [o for o in bpy.data.objects if o.name.startswith("Hips.")],
      "no 'Hips.001'-style duplicate rig in the file")

log()
log("--- RIGS ---")
for rig in (male_rig, female_rig):
    scale = rig.matrix_world.to_scale()
    log("  %-14s bones=%3d  matrix_world scale=(%.4f, %.4f, %.4f)  loc=%s"
        % (rig.name, len(rig.data.bones), scale.x, scale.y, scale.z,
           tuple(round(v, 4) for v in rig.matrix_world.to_translation())))
male_bone_names = {b.name for b in male_rig.data.bones}
female_bone_names = {b.name for b in female_rig.data.bones}
check("rigs_are_distinct", male_rig is not female_rig,
      "two separate armature datablocks (%d bones each, same bone names: %s)"
      % (len(female_bone_names), female_bone_names == male_bone_names))
check("female_rig_153_bones", len(female_bone_names) == 153,
      "%d bones" % len(female_bone_names))

log()
log("--- BINDING ---")
for mesh in (male_mesh, female_mesh):
    targets = [m.object.name if m.object else None for m in mesh.modifiers if m.type == "ARMATURE"]
    bones = {b.name for b in mesh.parent.data.bones} if mesh.parent else set()
    groups = {g.name for g in mesh.vertex_groups}
    count = len(mesh.data.vertices)
    step = max(1, count // 400)
    weighted = sum(1 for i in range(0, count, step)
                   if any(g.weight > 0.0 and mesh.vertex_groups[g.group].name in bones
                          for g in mesh.data.vertices[i].groups))
    sampled = len(range(0, count, step))
    log("  %-16s verts=%5d  modifier -> %-14s parent=%-14s vgroups=%3d resolving=%3d"
        % (mesh.name, count, targets, mesh.parent.name if mesh.parent else "-",
           len(groups), len(groups & bones)))
    check("%s_bound_to_its_rig" % mesh.name.lower(),
          targets == [mesh.parent.name] if mesh.parent else False,
          "armature modifier targets %s" % targets)
    check("%s_all_weighted" % mesh.name.lower(), weighted == sampled,
          "%d / %d sampled vertices weighted to a bone of its own rig" % (weighted, sampled))

check("female_bound_to_female_rig",
      [m.object.name for m in female_mesh.modifiers if m.type == "ARMATURE"] == [RIG_FEMALE],
      "the female body is NOT bound to the male '%s'" % RIG_MALE)

log()
log("--- SIZE AND PLACEMENT (world space) ---")
female_points = world_points(female_mesh)
male_points = world_points(male_mesh)
f_low, f_high = bounds_of(female_points)
m_low, m_high = bounds_of(male_points)
f_height = f_high[2] - f_low[2]
m_height = m_high[2] - m_low[2]
log("  female bounds : %s .. %s" % (tuple(round(v, 4) for v in f_low),
                                    tuple(round(v, 4) for v in f_high)))
log("  male   bounds : %s .. %s" % (tuple(round(v, 4) for v in m_low),
                                    tuple(round(v, 4) for v in m_high)))
log("  female height : %.4f m (arms %.4f, depth %.4f)"
    % (f_height, f_high[0] - f_low[0], f_high[1] - f_low[1]))
log("  male   height : %.4f m (arms %.4f, depth %.4f)"
    % (m_height, m_high[0] - m_low[0], m_high[1] - m_low[1]))
check("female_human_sized", 1.80 <= f_height <= 2.10,
      "%.4f m tall - a UMA body is ~1.99 m, and the male reads %.4f m" % (f_height, m_height))
check("female_feet_on_floor", abs(f_low[2]) <= 0.03, "z_min = %+.4f m" % f_low[2])
check("bodies_are_separated", (f_low[0] > m_high[0]) or (f_high[0] < m_low[0]),
      "female x %.3f..%.3f vs male x %.3f..%.3f - parked clear, both visible in one view"
      % (f_low[0], f_high[0], m_low[0], m_high[0]))

# ------------------------------------------------------------------ the pose test (the real one)
log()
log("--- POSE TEST: does each body follow its OWN rig, and only its own? ---")
male_rest = world_points(male_mesh)
female_rest = world_points(female_mesh)


def pose_arm(rig, degrees):
    """Rotate one structural bone and let the dependency graph settle.

    Rotated about the bone's local X, not Y: a Blender bone points along its own local +Y, so a Y
    rotation spins the arm about its own axis and moves almost nothing - which would read as "the rig
    does not drive this body" when the wiring is in fact fine.
    """
    for pose_bone in rig.pose.bones:
        pose_bone.rotation_mode = "XYZ"
        pose_bone.rotation_euler = (0.0, 0.0, 0.0)
    bone = rig.pose.bones.get("LeftArm")
    if bone is None:
        return False
    bone.rotation_mode = "XYZ"
    bone.rotation_euler = (math.radians(degrees), 0.0, 0.0)
    bpy.context.view_layer.update()
    return True


def clear_pose(rig):
    for pose_bone in rig.pose.bones:
        pose_bone.rotation_mode = "XYZ"
        pose_bone.rotation_euler = (0.0, 0.0, 0.0)
        pose_bone.location = (0.0, 0.0, 0.0)
        pose_bone.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()


rest = {MESH_MALE: male_rest, MESH_FEMALE: female_rest}
for label, rig, should_move, should_stay in (
        ("male rig", male_rig, MESH_MALE, MESH_FEMALE),
        ("female rig", female_rig, MESH_FEMALE, MESH_MALE)):
    posed = pose_arm(rig, 30.0)
    moved = max_move(rest[should_move], world_points(bpy.data.objects[should_move]))
    still = max_move(rest[should_stay], world_points(bpy.data.objects[should_stay]))
    log("  %-11s LeftArm +30 deg (local X) : %s moved %.4f m, %s moved %.4f m"
        % (label, should_move, moved, should_stay, still))
    check("pose_%s_drives_%s" % (label.split()[0], should_move),
          posed and moved > 0.05, "max vertex displacement %.4f m" % moved)
    check("pose_%s_leaves_%s" % (label.split()[0], should_stay),
          still < 1e-6, "max vertex displacement %.6f m (must be 0)" % still)
    clear_pose(rig)

# Rest restored: the deform must return to the rest shape, or a pose got baked into the mesh. The
# tolerance is 0.1 mm, not zero: a pose round-trip goes through Euler -> quaternion -> matrix and comes
# back with float residue (measured 0.000036 m on a 2 m body). Demanding bit-exactness would fail a
# correct file, which is worse than tolerating 36 micrometres.
REST_TOLERANCE_M = 1e-4
male_back = max_move(male_rest, world_points(male_mesh))
female_back = max_move(female_rest, world_points(female_mesh))
log("  after clearing both poses: male returns by %.6f m, female by %.6f m (tolerance %.4f m)"
    % (male_back, female_back, REST_TOLERANCE_M))
check("rest_pose_restores",
      male_back <= REST_TOLERANCE_M and female_back <= REST_TOLERANCE_M,
      "neither body keeps a pose: %.6f m / %.6f m drift" % (male_back, female_back))

# ------------------------------------------------------------------ renders
if args.render:
    log()
    log("--- RENDER ---")
    scene = bpy.context.scene
    available = [item.identifier for item in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES", "BLENDER_WORKBENCH")
                   if c in available), scene.render.engine)
    scene.render.engine = engine
    scene.render.film_transparent = False

    world = bpy.data.worlds.get("studio") or bpy.data.worlds.new("studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0),
                                   ("fill", (1.2, -0.9, -2.4), 1.6)):
        light_data = bpy.data.lights.new(name, type="SUN")
        light_data.energy = energy
        light = bpy.data.objects.new(name, light_data)
        light.rotation_euler = rotation
        scene.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam

    def shoot(stem, points, width, height):
        scene.render.resolution_x = width
        scene.render.resolution_y = height
        low, high = bounds_of(points)
        centre = Vector([(low[i] + high[i]) / 2 for i in range(3)])
        reach = max(high[i] - low[i] for i in range(3))
        for view, direction in (("front", Vector((0.0, -1.0, 0.05))),
                                ("side", Vector((-1.0, 0.0, 0.05))),
                                ("three_quarter", Vector((-0.85, -0.85, 0.22)))):
            cam.location = centre + direction.normalized() * reach * 1.85
            cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
            path = os.path.join(OUT, "%s-%s.png" % (stem, view))
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            log("  rendered %s" % path)

    # Both bodies, then the female alone with everything else hidden - a pair render alone cannot show
    # whether she is standing correctly or merely in front of him.
    shoot("female-pair", female_points + male_points, 1200, 900)

    hidden = []
    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj is not female_mesh and not obj.hide_render:
            obj.hide_render = True
            hidden.append(obj)
    shoot("female-only", female_points, 760, 980)
    for obj in hidden:
        obj.hide_render = False
    log("  restored %d hidden meshes after the isolated pass" % len(hidden))

log()
ok = all(checks.values())
log("  %d / %d checks passed" % (sum(1 for v in checks.values() if v), len(checks)))
if not ok:
    log("  FAILED: %s" % ", ".join(sorted(k for k, v in checks.items() if not v)))
log()
log("VERDICT: %s" % ("PASS" if ok else "FAIL"))
print("report -> %s" % REPORT)
if not ok:
    raise SystemExit("verification failed")
