"""Independently re-verify a merged .blend: does it really hold the UMA rig, body and garment, weighted?

Deliberately does NOT reuse the merge script's logic or its in-memory state. It opens the saved file cold
and checks the things that make the merge useful, then renders a front/side/three-quarter view of just the
UMA set so a claim about "the character is there" can be checked by eye rather than taken on trust.

Run:

    blender.exe --background <merged.blend> --python verify_uma_merge.py -- --rig Hips ^
        --meshes UMA_Human_Male,Shirt_Fix [--out-prefix <dir\\name>] [--no-render]

Exit is non-zero when a check fails, so this can gate a pipeline.
"""

import math
import os
import sys

import bpy

argv = sys.argv
rest = argv[argv.index("--") + 1:] if "--" in argv else []

opts = {}
i = 0
while i < len(rest):
    key = rest[i].lstrip("-")
    if key.startswith("no-"):
        opts[key[3:]] = False
        i += 1
        continue
    val = rest[i + 1] if i + 1 < len(rest) else ""
    if val.startswith("--"):
        opts[key] = True
        i += 1
        continue
    opts[key] = val
    i += 2

RIG = opts.get("rig", "Hips")
MESHES = [n.strip() for n in opts.get("meshes", "UMA_Human_Male,Shirt_Fix").split(",") if n.strip()]
OUT_PREFIX = opts.get("out-prefix", r"A:\Zombera\artifacts\merge-uma-master\uma-in-master")
DO_RENDER = bool(opts.get("render", True))

failures = []


def check(label, ok, detail=""):
    print("  [%s] %-52s %s" % ("PASS" if ok else "FAIL", label, detail))
    if not ok:
        failures.append(label)
    return ok


print("=" * 78)
print("VERIFY UMA MERGE  %s" % bpy.data.filepath)
print("=" * 78)

# ---- the rig ---------------------------------------------------------------------------------------
print()
print("--- RIG ---")
rig = bpy.data.objects.get(RIG)
check("armature '%s' exists" % RIG, rig is not None)
if rig is None:
    print("FAILED: no rig, nothing else can be checked")
    raise SystemExit(1)

check("'%s' is an ARMATURE" % RIG, rig.type == "ARMATURE", rig.type)
bones = {b.name for b in rig.data.bones}
check("rig carries UMA's bone count (153)", len(bones) == 153, "%d bones" % len(bones))

# NB: the armature OBJECT is named `Hips` but UMA's skeleton carries no bone of that name - its roots are
# LeftUpLeg / LowerBack / RightUpLeg. Asserting a `Hips` bone looks reasonable and is malformed; it was the
# first version of this check and it failed against a rig that was completely correct.
for required in ("LowerBack", "Spine", "Spine1", "LeftShoulder", "RightArm", "RightHand",
                 "LeftHand", "LeftUpLeg", "RightUpLeg", "Head"):
    check("bone '%s' present" % required, required in bones)

# The grip is what the weapon work depends on, so the hand bones are worth confirming by pattern rather
# than by spot-checking one name. UMA names them `<Side>HandFinger<NN>_<NN>`.
finger_bones = [n for n in bones if "HandFinger" in n]
check("hand finger bones present", len(finger_bones) >= 30,
      "%d finger bones, e.g. %s" % (len(finger_bones), ", ".join(sorted(finger_bones)[:4])))

# Duplicate skeletons are the failure mode the merge had to avoid: a second `Hips.001` armature means the
# meshes can be bound to a datablock nothing else uses, and the file looks right in the outliner.
arm_names = sorted(o.name for o in bpy.data.objects if o.type == "ARMATURE")
dupe_arms = [n for n in arm_names if n.startswith(RIG + ".")]
check("no duplicate '%s.*' armature" % RIG, not dupe_arms, ", ".join(dupe_arms) or "none")

# ---- the meshes and their weights --------------------------------------------------------------------
print()
print("--- MESHES ---")
meshes = []
for name in MESHES:
    obj = bpy.data.objects.get(name)
    if not check("mesh '%s' exists" % name, obj is not None):
        continue
    meshes.append(obj)

for obj in meshes:
    print()
    print("  '%s'" % obj.name)
    vg = {g.name for g in obj.vertex_groups}
    check("    has vertex groups", len(vg) > 0, "%d groups" % len(vg))

    targets = [m.object.name if m.object else None for m in obj.modifiers if m.type == "ARMATURE"]
    check("    armature modifier points at '%s'" % RIG, targets == [RIG], str(targets))

    matched = vg & bones
    check("    every vertex group names a real bone", len(matched) == len(vg),
          "%d/%d" % (len(matched), len(vg)))

    # Real weights, not just groups: sample and require each vertex to be driven by a bone that exists.
    count = len(obj.data.vertices)
    step = max(1, count // 300)
    zero, sampled = 0, 0
    for i in range(0, count, step):
        sampled += 1
        v = obj.data.vertices[i]
        if not [g for g in v.groups if g.weight > 0.0
                and obj.vertex_groups[g.group].name in bones]:
            zero += 1
    check("    no unweighted vertices in sample", zero == 0, "%d/%d" % (zero, sampled))

    # A skinned mesh whose armature is at a different scale than the mesh is the classic 100x blow-up.
    mesh_scale = obj.matrix_world.to_scale()
    print("      mesh world scale=(%.4f,%.4f,%.4f)  rig world scale=(%.4f,%.4f,%.4f)"
          % (mesh_scale.x, mesh_scale.y, mesh_scale.z, *rig.matrix_world.to_scale()))

# ---- world placement ---------------------------------------------------------------------------------
print()
print("--- WORLD PLACEMENT ---")


def world_bounds(objects):
    xs, ys, zs = [], [], []
    for o in objects:
        if o.type != "MESH":
            continue
        mw = o.matrix_world
        for v in o.data.vertices:
            co = mw @ v.co
            xs.append(co.x)
            ys.append(co.y)
            zs.append(co.z)
    if not xs:
        return None
    return min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)


b = world_bounds(meshes)
if b is not None:
    height = b[5] - b[4]
    print("  UMA set bounds  X %.3f..%.3f  Y %.3f..%.3f  Z %.3f..%.3f  (height %.3f m)"
          % (b[0], b[1], b[2], b[3], b[4], b[5], height))
    # A human is ~1.6-2.1 m. Anything at 0.02 or 200 means the 0.01 armature scale was mishandled.
    check("character is human-sized (1.5-2.2 m)", 1.5 <= height <= 2.2, "%.3f m" % height)
    check("character stands on the floor (feet near z=0)", -0.15 <= b[4] <= 0.25, "z_min=%.3f" % b[4])

# ---- render -------------------------------------------------------------------------------------------
if DO_RENDER:
    print()
    print("--- RENDER ---")
    os.makedirs(os.path.dirname(OUT_PREFIX), exist_ok=True)

    # Hide everything that is not part of the UMA set. Master.blend stacks 39 sources on the origin, so a
    # render without this would be an unreadable pile of overlapping meshes.
    keep = set(meshes) | {rig}
    for o in bpy.data.objects:
        if o.type not in ("MESH", "ARMATURE"):
            continue
        if o in keep:
            continue
        o.hide_render = True
        o.hide_viewport = True

    # Frame the character: centre on the set's bounds with a little headroom.
    if b is not None:
        cx, cy, cz = (b[0] + b[1]) / 2.0, (b[2] + b[3]) / 2.0, (b[4] + b[5]) / 2.0
        size = max(b[1] - b[0], b[3] - b[2], b[5] - b[4])
    else:
        cx, cy, cz, size = 0.0, 0.0, 1.0, 2.0

    cam_data = bpy.data.cameras.new("VerifyCam")
    cam_data.lens = 50
    cam = bpy.data.objects.new("VerifyCam", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam

    key_data = bpy.data.lights.new("VerifyKey", type="SUN")
    key_data.energy = 4.0
    key = bpy.data.objects.new("VerifyKey", key_data)
    bpy.context.scene.collection.objects.link(key)
    key.rotation_euler = (math.radians(55), 0.0, math.radians(35))

    fill_data = bpy.data.lights.new("VerifyFill", type="SUN")
    fill_data.energy = 1.5
    fill = bpy.data.objects.new("VerifyFill", fill_data)
    bpy.context.scene.collection.objects.link(fill)
    fill.rotation_euler = (math.radians(70), 0.0, math.radians(-140))

    scene = bpy.context.scene
    # EEVEE Next is `BLENDER_EEVEE_NEXT` in Blender 4.2+ and 5.x. Read the available engines rather than
    # hard-coding one id, so a rename is a fallback instead of a crash.
    available = scene.render.bl_rna.properties["engine"].enum_items.keys()
    for candidate in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            break
    print("  engine: %s (available: %s)" % (scene.render.engine, ", ".join(available)))
    scene.render.resolution_x = 640
    scene.render.resolution_y = 900
    scene.render.film_transparent = False
    scene.world = scene.world or bpy.data.worlds.new("VerifyWorld")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    if bg is not None:
        bg.inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)

    distance = size * 2.2
    views = [
        ("front", (cx, cy - distance, cz)),
        ("side", (cx + distance, cy, cz)),
        ("three_quarter", (cx + distance * 0.72, cy - distance * 0.72, cz + size * 0.18)),
    ]

    # Aim with the direction vector and Blender's own track-quat rather than hand-rolling Euler angles.
    # The hand-rolled version (`atan2(hypot(dx,dy), -dz)` / `atan2(dy,dx) + pi/2`) rendered three
    # completely empty frames: it yields yaw = 90 degrees for a camera on -Y looking at the origin, i.e.
    # looking 90 degrees off to the side, and an empty frame looks like a geometry or binding failure
    # rather than a camera bug. A camera looks down its local -Z with local +Y up, so `-Z` toward the
    # target and `+Y` up is exactly what `to_track_quat` expresses.
    import mathutils

    for label, pos in views:
        cam.location = pos
        direction = mathutils.Vector((cx - pos[0], cy - pos[1], cz - pos[2]))
        cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        path = "%s-%s.png" % (OUT_PREFIX, label)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        print("  rendered %s" % path)

# ---- verdict ------------------------------------------------------------------------------------------
print()
print("=" * 78)
if failures:
    print("VERIFY FAILED (%d): %s" % (len(failures), "; ".join(failures)))
    print("=" * 78)
    raise SystemExit(1)

print("VERIFY PASSED - UMA rig, body and garment are present, bound and to scale")
print("=" * 78)
