"""Bring UMA's female base body into the master UMA blend, grouped with the male body and its rig.

WHY THIS EXISTS
`Master_with_UMA.blend` holds exactly one UMA character: the `UMA` collection with `Hips` (the 153-bone
source rig), `UMA_Human_Male` (3,328 verts, 102 vertex groups) and the wrapper empties above the rig.
There is no female body in the file at all, so anything that has to be authored against BOTH playable
races (`HumanMale` / `HumanFemale`) has had to open a second file.

This script adds the female body - `UMA_Human_Female`, 3,488 verts, 102 vertex groups - into that same
`UMA` collection, beside the male.

THE ONE DESIGN DECISION, AND WHY IT IS MEASURED RATHER THAN ASSUMED
The female is bound to HER OWN skeleton, not to the male's `Hips`. All 153 bone NAMES are shared, which
makes binding her to the male rig look free - and it would be wrong, silently:

  * a body bound to a skeleton of different proportions looks PERFECT AT REST. Blender's bind IS the
    armature's rest pose, so rest deformation is the identity no matter where the bones are. The error
    appears only once the rig is posed.
  * measured (see `AgentScripts/probe_skeleton_structural.py` ->
    `master-uma-export/skeleton-structural.txt`): with the unit ratio pinned at 100 the structural bones
    disagree by a median 3.7 cm and a worst 4.6-4.7 cm at `LeftArm` / `RightArm`. Both bodies are the
    same 199.4 cm tall, but her arm span is 9.3 cm narrower.

So she keeps her own 153-bone rig, renamed `Hips_Female` so the outliner never shows two objects called
`Hips`, and a garment authored on her exports against the pivots her geometry actually has.

THE FIVE THINGS THAT MAKE THIS NON-TRIVIAL
1. **The female FBX imports 100x too small.** Her mesh's local coordinates are in METRES (1.9944 tall)
   under a 0.01 object scale, so she lands 2 cm tall in world space. The male's local coordinates are
   CENTIMETRES (199.376 tall) under the same 0.01 scale, which is why he reads as 1.99 m. Same physical
   body size, different units. Both her bone data and her mesh data are scaled x100 so the two rigs share
   one convention.
2. **`matrix_parent_inverse` is NOT identity on the imported female** (it is on the male body). Dropping
   it without baking it into the mesh moves the body by ~1 m, and the armature modifier then rotates
   every vertex about a pivot it is no longer under. It is measured and baked, not assumed to be identity.
3. **Her local frame is not the male's local frame.** Both use local +X as "up", but they are separate
   imports with separate object rotations. The mapping is SOLVED (rigid fit over the 153 shared bone
   heads, scale pinned at 1 after the x100 conversion), never hard-coded.
4. **The master's `Hips` is not the raw import either** - it carries a ~5.9 degree correction from an
   earlier yaw fix. So the female is placed through the master's own `Hips` matrix, not through a freshly
   imported one: upright, the same way round, at the same size, by construction.
5. **A reflection scores as well as a rotation.** A body is near left/right symmetric, so `diag(1,-1,1)`
   fits as well as a rotation and silently mirrors the mesh while inverting every triangle's winding.
   det(R) = +1 is verified and a reflection aborts the run.

The master is never written unless `--output` names it, and even then a `<output>.pre-female.blend` copy
is taken first. `--dry-run` runs every step and every check and writes no .blend at all.

USAGE

    blender.exe --background "<master.blend>" --python AgentScripts\\MergeFemaleUmaBody.py -- ^
        --output "A:\\Zombera\\master-uma-export\\Master_with_UMA_female.blend" ^
        [--fbx <Female_Unified_binary.fbx>] [--collection UMA] [--offset 1.8,0,0] [--dry-run]

`--offset` is in WORLD METRES and parks the female clear of the male so both are visible in one view; the
master's own convention is that everything sits at the origin, so `--offset 0,0,0` restores that.
"""

import argparse
import os
import shutil
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

DEFAULT_FBX = r"A:\Zombera\artifacts\uma-export\source\Female_Unified_binary.fbx"
DEFAULT_OUT = r"A:\Zombera\master-uma-export\Master_with_UMA_female.blend"
DEFAULT_REPORT = r"A:\Zombera\master-uma-export\merge-female-report.txt"

MESH_NAME = "UMA_Human_Female"
RIG_NAME = "Hips_Female"

#: The reference the female is placed against: UMA's own male source body, already in the master.
MALE_RIG = "Hips"
MALE_MESH = "UMA_Human_Male"

#: The unit ratio between the two imports. Both bodies measure 199.4 units-of-1/100 m tall, which is what
#: pins this at 100 instead of leaving it to a free fit. The script re-solves the scale afterwards and
#: reports it, so a wrong value here shows up as a free-fit scale far from 1.0 after the conversion.
UNIT_SCALE = 100.0

#: Hard limits. Anything outside these aborts before a file is written.
MAX_HEIGHT_DIFF_M = 0.03
MAX_FLOOR_GAP_M = 0.03
MAX_FIT_RESIDUAL_M = 0.08
MAX_FACING_GAP_M = 0.25

log_lines = []


def log(msg=""):
    """Print AND persist each line as it happens.

    An uncaught exception inside `--background --python` kills Blender before any end-of-run write, so a
    report assembled only at the end is missing exactly when it is needed. Rewriting a few KB per line
    costs nothing.
    """
    print(msg, flush=True)
    log_lines.append(msg)
    try:
        os.makedirs(os.path.dirname(REPORT), exist_ok=True)
        with open(REPORT, "w", encoding="utf-8") as handle:
            handle.write("\n".join(log_lines) + "\n")
    except OSError:
        pass


# ------------------------------------------------------------------------------------- arguments

_argv = sys.argv
_sep = _argv.index("--") if "--" in _argv else len(_argv)
_parser = argparse.ArgumentParser(prog="MergeFemaleUmaBody")
_parser.add_argument("--fbx", default=DEFAULT_FBX)
_parser.add_argument("--output", default=DEFAULT_OUT)
_parser.add_argument("--report", default=DEFAULT_REPORT)
_parser.add_argument("--collection", default="UMA")
_parser.add_argument("--offset", default="1.8,0,0",
                     help="world-metre offset that parks the female clear of the male")
_parser.add_argument("--keep-empties", action="store_true",
                     help="keep the female FBX's wrapper empties (default: remove them)")
_parser.add_argument("--purge-orphans", action="store_true",
                     help="let the save drop the master's 0-user images (default: preserve them)")
_parser.add_argument("--dry-run", action="store_true", help="do everything except save")
args = _parser.parse_args(_argv[_sep + 1:] if _sep < len(_argv) else [])

REPORT = os.path.abspath(args.report)
OUTPUT = os.path.abspath(args.output)
FBX = os.path.abspath(args.fbx)
OFFSET = Vector([float(v) for v in args.offset.split(",")])


# ------------------------------------------------------------------------------------- helpers


def world_points(obj):
    mw = obj.matrix_world
    return [mw @ v.co for v in obj.data.vertices]


def bounds_of(points):
    return ([min(p[i] for p in points) for i in range(3)],
            [max(p[i] for p in points) for i in range(3)])


def local_heads(arm):
    """Bone head in ARMATURE-LOCAL space - the space weights and the armature modifier live in."""
    return {b.name: np.array([b.head_local.x, b.head_local.y, b.head_local.z])
            for b in arm.data.bones}


def fit_similarity(src, dst, fixed_scale=None):
    """Least-squares similarity minimising |s*R*src + t - dst|, constrained to det(R) = +1.

    Returns (scale, R, residual_per_point). `t` is implied by the two centroids. The reflection guard is
    the important part: a body is near left/right symmetric, so a mirror fits as well as a rotation and
    reverses every triangle's winding while every distance stays identical.
    """
    src_mean = src.mean(axis=0)
    dst_mean = dst.mean(axis=0)
    src_c = src - src_mean
    dst_c = dst - dst_mean
    cov = (dst_c.T @ src_c) / len(src)
    u, d, vt = np.linalg.svd(cov)
    sign = float(np.sign(np.linalg.det(u) * np.linalg.det(vt)))
    flip = np.diag([1.0, 1.0, sign])
    rot = u @ flip @ vt
    if fixed_scale is None:
        var_src = float((src_c ** 2).sum() / len(src))
        scale = float(np.trace(np.diag(d) @ flip) / var_src)
    else:
        scale = float(fixed_scale)
    moved = (scale * (rot @ src_c.T)).T + dst_mean
    return scale, rot, np.linalg.norm(moved - dst, axis=1)


def rotation_angle_deg(rot):
    trace = float(np.trace(rot))
    return float(np.degrees(np.arccos(max(-1.0, min(1.0, (trace - 1.0) / 2.0)))))


def matrix_max_delta(a, b):
    """Largest absolute element difference between two 4x4 matrices."""
    return max(abs(a[r][c] - b[r][c]) for r in range(4) for c in range(4))


def bone_centroids(arm, mesh, points):
    """(bone name, weighted centroid of the vertices it drives, bone head) in ONE common space.

    `points` must be the mesh's vertices expressed in the SAME space as `bone.head_local`, i.e.
    rig-local - not world. That is the space the armature modifier binds in, so it is the only space
    where "is the skeleton inside the body" is a meaningful question.
    """
    pairs = []
    for group in mesh.vertex_groups:
        bone = arm.data.bones.get(group.name)
        if bone is None:
            continue
        acc = Vector((0.0, 0.0, 0.0))
        weight_sum = 0.0
        for vertex in mesh.data.vertices:
            for vg in vertex.groups:
                if vg.group == group.index and vg.weight > 0.0:
                    acc += points[vertex.index] * vg.weight
                    weight_sum += vg.weight
        if weight_sum <= 0.0:
            continue
        pairs.append((group.name, acc / weight_sum, bone.head_local.copy()))
    return pairs


def gap_stats(pairs):
    """How far each bone sits from the vertices it drives. THE number that says the rig is usable."""
    gaps = sorted((centroid - head).length for _, centroid, head in pairs)
    if not gaps:
        return None
    return {"n": len(gaps), "median": gaps[len(gaps) // 2],
            "p90": gaps[int(0.9 * len(gaps))], "max": gaps[-1]}


def weighted_fraction(mesh, bones):
    """Fraction of vertices (sampled) carrying at least one weight that names a real bone."""
    count = len(mesh.data.vertices)
    step = max(1, count // 500)
    total = weighted = 0
    for i in range(0, count, step):
        total += 1
        vertex = mesh.data.vertices[i]
        if any(g.weight > 0.0 and mesh.vertex_groups[g.group].name in bones
               for g in vertex.groups):
            weighted += 1
    return weighted, total


def foot_forward(rig, mesh):
    """How far the toes reach past the head along world Y. The one landmark that CAN see a 180 flip.

    A body is near left/right symmetric, so every global distance scores a rotated body as well as a
    correct one; bounds cannot see a front-for-back turn either. Feet can.
    """
    points = world_points(mesh)
    low = min(p.z for p in points)
    high = max(p.z for p in points)
    feet = [p for p in points if p.z <= low + (high - low) * 0.08]
    head = rig.data.bones.get("Head")
    if not feet or head is None:
        return None
    head_y = (rig.matrix_world @ head.head_local).y
    toe_y = max(p.y for p in feet) if abs(max(p.y for p in feet) - head_y) >= \
        abs(min(p.y for p in feet) - head_y) else min(p.y for p in feet)
    return toe_y - head_y


# ------------------------------------------------------------------------------------- base state

log("=" * 88)
log("MERGE UMA FEMALE BODY INTO THE MASTER UMA BLEND")
log("=" * 88)
log("BASE   : %s" % bpy.data.filepath)
log("FEMALE : %s" % FBX)
log("OUTPUT : %s%s" % (OUTPUT, "   [DRY RUN - NOTHING WILL BE WRITTEN]" if args.dry_run else ""))
log("OFFSET : (%.4f, %.4f, %.4f) m (world)" % (OFFSET.x, OFFSET.y, OFFSET.z))

if not os.path.exists(FBX):
    raise SystemExit("female FBX not found: %s" % FBX)

master_rig = bpy.data.objects.get(MALE_RIG)
master_mesh = bpy.data.objects.get(MALE_MESH)
if master_rig is None:
    raise SystemExit("no '%s' armature in the base file - this is not the UMA master" % MALE_RIG)
if master_mesh is None:
    raise SystemExit("no '%s' mesh in the base file - this is not the UMA master" % MALE_MESH)

collection = bpy.data.collections.get(args.collection)
if collection is None:
    raise SystemExit("no collection '%s' - the UMA group is missing" % args.collection)

male_bones = {b.name for b in master_rig.data.bones}


def male_fingerprint():
    """Enough of the male body to prove this run did not disturb it."""
    mesh = bpy.data.objects[MALE_MESH]
    rig = bpy.data.objects[MALE_RIG]
    step = max(1, len(mesh.data.vertices) // 64)
    checksum = sum(abs(mesh.data.vertices[i].co.x) + abs(mesh.data.vertices[i].co.y)
                   + abs(mesh.data.vertices[i].co.z)
                   for i in range(0, len(mesh.data.vertices), step))
    return {
        "verts": len(mesh.data.vertices),
        "polys": len(mesh.data.polygons),
        "vgroups": len(mesh.vertex_groups),
        "checksum": round(checksum, 6),
        "mods": tuple((m.type, m.object.name if getattr(m, "object", None) else None)
                      for m in mesh.modifiers),
        "parent": mesh.parent.name if mesh.parent else None,
        "rig_matrix": tuple(round(v, 9) for row in rig.matrix_world for v in row),
        "rig_bones": len(rig.data.bones),
    }


before_male = male_fingerprint()
pre_existing = {n for n in (RIG_NAME, MESH_NAME) if bpy.data.objects.get(n)}

log()
log("--- BASE STATE ---")
log("  collection '%s' : %d objects" % (collection.name, len(collection.objects)))
for obj in sorted(collection.objects, key=lambda o: o.name):
    detail = ""
    if obj.type == "MESH":
        detail = " verts=%d vgroups=%d" % (len(obj.data.vertices), len(obj.vertex_groups))
    elif obj.type == "ARMATURE":
        detail = " bones=%d" % len(obj.data.bones)
    log("    %-22s %-9s parent=%-14s%s"
        % (obj.name, obj.type, obj.parent.name if obj.parent else "-", detail))
log("  male body : %d verts, %d polys, %d vgroups, coord checksum=%.3f"
    % (before_male["verts"], before_male["polys"], before_male["vgroups"],
       before_male["checksum"]))
log("  '%s' matrix_world : scale=%s  loc=%s"
    % (MALE_RIG,
       tuple(round(v, 5) for v in master_rig.matrix_world.to_scale()),
       tuple(round(v, 5) for v in master_rig.matrix_world.to_translation())))

# ------------------------------------------------------------------------------------- import

log()
log("--- IMPORT THE FEMALE SOURCE BODY ---")
for name in sorted(pre_existing):
    log("  removing a previous run's '%s'" % name)
    bpy.data.objects.remove(bpy.data.objects[name], do_unlink=True)

import_before = set(bpy.data.objects.keys())
bpy.ops.import_scene.fbx(filepath=FBX, automatic_bone_orientation=True)
added = [bpy.data.objects[n] for n in bpy.data.objects.keys() if n not in import_before]
female_rigs = [o for o in added if o.type == "ARMATURE"]
female_meshes = [o for o in added if o.type == "MESH"]
added_empties = [o for o in added if o.type == "EMPTY"]
log("  objects brought in: %d  (%d armature, %d mesh, %d empty)"
    % (len(added), len(female_rigs), len(female_meshes), len(added_empties)))
if len(female_rigs) != 1 or len(female_meshes) != 1:
    raise SystemExit("expected exactly 1 armature + 1 mesh from the female FBX, got %d + %d"
                     % (len(female_rigs), len(female_meshes)))

female_rig, female_mesh = female_rigs[0], female_meshes[0]
imported_rig_name = female_rig.name
female_rig.name = RIG_NAME
female_mesh.name = MESH_NAME
log("  rig  : '%s' (%d bones) - imported as '%s'"
    % (female_rig.name, len(female_rig.data.bones), imported_rig_name))
log("  mesh : '%s' - %d verts, %d polys, %d vgroups, %d uv layers"
    % (female_mesh.name, len(female_mesh.data.vertices), len(female_mesh.data.polygons),
       len(female_mesh.vertex_groups), len(female_mesh.data.uv_layers)))

female_bones = {b.name for b in female_rig.data.bones}
log("  bone names shared with the master's '%s' : %d / %d   (female-only %d, master-only %d)"
    % (MALE_RIG, len(male_bones & female_bones), len(female_bones),
       len(female_bones - male_bones), len(male_bones - female_bones)))

# ------------------------------------------------------------------------------------- units

log()
log("--- 1. UNITS: the two imports disagree by a power of ten, so normalise to the master's ---")
bpy.context.view_layer.update()


def longest_extent(points):
    """The body's longest dimension. The safest single size measure: both imports lie along world X, so
    world HEIGHT compares different axes and would read as a 136x 'error' that is not one."""
    low, high = bounds_of(points)
    return max(high[i] - low[i] for i in range(3))


female_world = world_points(female_mesh)
male_world = world_points(master_mesh)
log("  female as imported : longest extent %.5f m   (bounds %s .. %s)"
    % (longest_extent(female_world),
       tuple(round(v, 4) for v in bounds_of(female_world)[0]),
       tuple(round(v, 4) for v in bounds_of(female_world)[1])))
log("  master male        : longest extent %.5f m" % longest_extent(male_world))
log("  ratio male/female  : %.4f  -> the female's local coordinates are METRES and the male's are"
    " CENTIMETRES" % (longest_extent(male_world) / longest_extent(female_world)))

# ------------------------------------------------------------------------------------- 2. rig-local

log()
log("--- 2. CONTROL: what a CORRECT body-to-rig gap looks like in this file ---")
# The master's male body is the only reference in the file that is known good, so its gap is the bar the
# female has to reach. Measuring it first is what turns "2 cm sounds small" into a real comparison - an
# ABSOLUTE threshold is exactly how this fault hid: the female's 2.15 cm gap read as tiny only because
# her whole file is 100x short, and it was in fact as large as her body.
male_points = [v.co for v in master_mesh.data.vertices]   # male mesh-local == male rig-local (identity pair)
male_len = longest_extent(male_points)
male_gap = gap_stats(bone_centroids(master_rig, master_mesh, male_points))
log("  master male  : bone -> its own vertices  median %.4f cm  p90 %.4f cm  max %.4f cm  (%d bones)"
    % (male_gap["median"], male_gap["p90"], male_gap["max"], male_gap["n"]))
log("  as a fraction of body length (%.2f cm): median %.4f%%"
    % (male_len, 100.0 * male_gap["median"] / male_len))

log()
log("--- 3. PUT THE FEMALE MESH INTO HER RIG'S SPACE ---")
parent_inverse = female_mesh.matrix_parent_inverse.copy()
basis = female_mesh.matrix_basis.copy()
flat = parent_inverse @ basis
# The authoritative mesh-local -> rig-local transform is the two world matrices, not the parenting pair:
# `matrix_world` is what Blender actually resolves, so it cannot be stale the way the pair can.
mesh_to_rig = female_rig.matrix_world.inverted() @ female_mesh.matrix_world
log("  parent : %s  parent_type=%s"
    % (female_mesh.parent.name if female_mesh.parent else "<none>", female_mesh.parent_type))
log("  |parent_inverse - I| = %.6f   |basis - I| = %.6f   (the male body's parent_inverse is identity:"
    " %.6f)"
    % (matrix_max_delta(parent_inverse, Matrix.Identity(4)),
       matrix_max_delta(basis, Matrix.Identity(4)),
       matrix_max_delta(master_mesh.matrix_parent_inverse, Matrix.Identity(4))))
log("  mesh->rig from WORLD matrices vs from the parenting pair: agree to %.9f"
    % matrix_max_delta(mesh_to_rig, flat))

female_local = [mesh_to_rig @ v.co for v in female_mesh.data.vertices]
female_gap_before = gap_stats(bone_centroids(female_rig, female_mesh, female_local))
female_len = longest_extent(female_local)
log("  female       : bone -> its own vertices  median %.4f cm  p90 %.4f cm  max %.4f cm  (%d bones)"
    % (female_gap_before["median"], female_gap_before["p90"], female_gap_before["max"],
       female_gap_before["n"]))
log("  as a fraction of body length (%.2f cm): median %.4f%%   <- compare with the male's"
    % (female_len, 100.0 * female_gap_before["median"] / female_len))
log("  a gap that is a LARGE FRACTION of the body is mis-framed however small the absolute number is;"
    " that is exactly how this went unseen - 2 cm sounds tiny on a body that is 2 cm long")

# ------------------------------------------------------------------------------------- 4. repair

log()
log("--- 4. REPAIR THE MESH/SKELETON FRAME (the two do not arrive in one frame) ---")
# Same defect as UMA's male source body, and the same repair `PrepareUmaBody.py` established: the mesh and
# the skeleton arrive from the FBX in two different frames, so solve the rigid transform that puts each
# bone back inside the vertices it drives and apply it to the GEOMETRY. Bone positions are never touched,
# which is what makes the weights (index-based, per-bone) still valid afterwards.
pairs = bone_centroids(female_rig, female_mesh, female_local)
centroids = np.array([[c.x, c.y, c.z] for _, c, _ in pairs])
heads = np.array([[h.x, h.y, h.z] for _, _, h in pairs])
free_scale, _, free_res = fit_similarity(centroids, heads)
log("  free-scale fit centroid -> bone: scale=%.6f  residual median=%.5f  max %.5f"
    % (free_scale, float(np.median(free_res)), float(free_res.max())))
log("  (scale must be ~1.0: a frame offset is a rotation + translation, not a size change)")
repair_scale, repair_rot, repair_res = fit_similarity(centroids, heads, fixed_scale=1.0)
repair_det = float(np.linalg.det(repair_rot))
repair_angle = rotation_angle_deg(repair_rot)
repair_translate = heads.mean(axis=0) - (repair_rot @ centroids.mean(axis=0))
log("  rigid repair: rotation %.3f deg, det %+.6f, translation (%.4f, %.4f, %.4f)"
    % (repair_angle, repair_det, repair_translate[0], repair_translate[1], repair_translate[2]))
log("  residual after repair: median %.5f  max %.5f  (rig-local units)"
    % (float(np.median(repair_res)), float(repair_res.max())))
if repair_det < 0:
    raise SystemExit("the repair solved to a reflection (det %+.6f) - refusing to mirror the body"
                     % repair_det)

repair_matrix = Matrix.Translation(Vector([float(v) for v in repair_translate])) @ Matrix([
    [float(repair_rot[r][c]) for c in range(3)] + [0.0] for r in range(3)]
    + [[0.0, 0.0, 0.0, 1.0]])

# Write the repaired rig-local coordinates into the mesh and cut the parenting pair away, so from here on
# mesh-local IS rig-local - exactly the male body's arrangement.
female_mesh.data.transform(repair_matrix @ mesh_to_rig)
female_mesh.matrix_parent_inverse = Matrix.Identity(4)
female_mesh.matrix_basis = Matrix.Identity(4)
bpy.context.view_layer.update()

repaired_local = [v.co for v in female_mesh.data.vertices]
female_gap_after = gap_stats(bone_centroids(female_rig, female_mesh, repaired_local))
male_frac = male_gap["max"] / male_len
female_frac = female_gap_after["max"] / female_len
log("  female AFTER repair: bone -> its own vertices  median %.4f cm  p90 %.4f cm  max %.4f cm"
    % (female_gap_after["median"], female_gap_after["p90"], female_gap_after["max"]))
log("  worst gap as a fraction of body length: female %.4f%%  male %.4f%%"
    % (100.0 * female_frac, 100.0 * male_frac))
if female_frac > max(3.0 * male_frac, male_frac + 0.005):
    raise SystemExit("the repair left the worst gap at %.2f%% of body length against the male's %.2f%%"
                     " - the rig would not bind" % (100.0 * female_frac, 100.0 * male_frac))

# ------------------------------------------------------------------------------------- 5. units

log()
log("--- 5. UNITS: convert the rig to the master's centimetre convention ---")
unit = Matrix.Scale(UNIT_SCALE, 4)
female_rig.data.transform(unit)
female_mesh.data.transform(unit)
bpy.context.view_layer.update()
female_gap_cm = gap_stats(bone_centroids(female_rig, female_mesh,
                                        [v.co for v in female_mesh.data.vertices]))
log("  scaled the rig's BONE data and the mesh data by x%.1f (rig-local metres -> the male's cm)"
    % UNIT_SCALE)
log("  female bone -> its own vertices now : median %.4f cm  max %.4f cm  (x%.0f of before, as it must"
    " be - both sides scaled together)" % (female_gap_cm["median"], female_gap_cm["max"], UNIT_SCALE))
log("  female LowerBack head_local now : (%.4f, %.4f, %.4f) cm"
    % tuple(local_heads(female_rig)["LowerBack"]))
log("  male   LowerBack head_local     : (%.4f, %.4f, %.4f) cm"
    % tuple(local_heads(master_rig)["LowerBack"]))

# ------------------------------------------------------------------------------------- 3. solve

log()
log("--- 6. SOLVE THE FRAME: female-local -> '%s'-local ---" % MALE_RIG)
male_heads = local_heads(master_rig)
female_heads = local_heads(female_rig)
shared = sorted(set(male_heads) & set(female_heads))
source = np.array([female_heads[n] for n in shared])
target = np.array([male_heads[n] for n in shared])

free_scale, _, free_res = fit_similarity(source, target)
log("  free-scale fit over %d shared bones : scale=%.6f  residual median=%.4f cm  max=%.4f cm"
    % (len(shared), free_scale, float(np.median(free_res)), float(free_res.max())))
log("  (after the x%.0f conversion this scale must be ~1.0; anything else invalidates the unit ratio)"
    % UNIT_SCALE)

scale, rot, residual = fit_similarity(source, target, fixed_scale=1.0)
det = float(np.linalg.det(rot))
log("  rigid fit (scale pinned at 1.0) : residual median=%.4f cm  p95=%.4f cm  max=%.4f cm"
    % (float(np.median(residual)), float(np.percentile(residual, 95)), float(residual.max())))
log("  det(R) = %+.8f -> %s" % (det, "proper rotation" if det > 0 else "REFLECTION - REJECTED"))
log("  rotation angle = %.4f deg" % rotation_angle_deg(rot))
if det < 0:
    raise SystemExit("the solved frame is a reflection (det = %.6f); refusing to mirror the body" % det)
if float(np.max(residual)) / 100.0 > MAX_FIT_RESIDUAL_M:
    raise SystemExit("bone fit residual %.4f m exceeds the %.3f m limit - the two rigs do not agree"
                     % (float(np.max(residual)) / 100.0, MAX_FIT_RESIDUAL_M))

translate = target.mean(axis=0) - (rot @ source.mean(axis=0))
log("  local translation : (%.4f, %.4f, %.4f) cm" % tuple(translate))
local_fit = Matrix.Translation(Vector([float(v) for v in translate])) @ Matrix([
    [float(rot[r][c]) for c in range(3)] + [0.0] for r in range(3)] + [[0.0, 0.0, 0.0, 1.0]])

desired_world = Matrix.Translation(OFFSET) @ master_rig.matrix_world @ local_fit
log("  female rig matrix_world = offset @ '%s'.matrix_world @ local_fit" % MALE_RIG)
log("    resulting scale %s  loc %s"
    % (tuple(round(v, 6) for v in desired_world.to_scale()),
       tuple(round(v, 5) for v in desired_world.to_translation())))

# A residual rotation between the two local frames should be small; say so, because a large one means the
# "same skeleton" assumption behind the bone-name match does not hold and the placement needs review.
angle = rotation_angle_deg(rot)
log("  local frames agree to %.2f deg (%s)"
    % (angle, "consistent with two nearby imports of one skeleton" if angle < 10.0
       else "LARGE - the two local frames are not comparable, review the placement"))

# ------------------------------------------------------------------------------------- 4. wire

log()
log("--- 7. RE-PARENT AND WIRE ---")
female_rig.parent = None
female_rig.matrix_world = desired_world
log("  rig '%s' unparented and given its world matrix" % female_rig.name)

female_mesh.parent = female_rig
female_mesh.parent_type = "OBJECT"
female_mesh.matrix_parent_inverse = Matrix.Identity(4)
female_mesh.matrix_basis = Matrix.Identity(4)
log("  mesh '%s' OBJECT-parented to '%s' with identity inverse + basis"
    " (exactly the male body's arrangement)" % (female_mesh.name, female_rig.name))

arm_mods = [m for m in female_mesh.modifiers if m.type == "ARMATURE"]
if arm_mods:
    for extra in arm_mods[1:]:
        female_mesh.modifiers.remove(extra)
    arm_mods[0].object = female_rig
    log("  armature modifier -> '%s' (already bound to her rig)" % female_rig.name)
else:
    mod = female_mesh.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = female_rig
    log("  armature modifier ADDED -> '%s'" % female_rig.name)

bpy.context.view_layer.update()

# ------------------------------------------------------------------------------------- 5. group

log()
log("--- 8. GROUP INTO '%s' ---" % collection.name)
if added_empties and not args.keep_empties:
    log("  removing the %d wrapper empties %s: her rig's world matrix is set explicitly, so the chain"
        " is inert, and two objects called 'Global'/'Position' in one group would be ambiguous"
        % (len(added_empties), [o.name for o in added_empties]))
    for empty in list(added_empties):
        if bpy.data.objects.get(empty.name) is not None:
            bpy.data.objects.remove(empty, do_unlink=True)
    added_empties = []

female_objects = [female_rig, female_mesh] + [o for o in added_empties
                                              if bpy.data.objects.get(o.name) is not None]
moved = 0
for obj in female_objects:
    if [c.name for c in obj.users_collection] == [collection.name]:
        continue
    for coll in list(obj.users_collection):
        coll.objects.unlink(obj)
    collection.objects.link(obj)
    moved += 1
log("  re-homed %d object(s) into '%s'" % (moved, collection.name))
log("  '%s' now holds %d objects:" % (collection.name, len(collection.objects)))
for obj in sorted(collection.objects, key=lambda o: o.name):
    log("    %-22s %-9s [%s]" % (obj.name, obj.type,
                                 ", ".join(c.name for c in obj.users_collection)))

# ------------------------------------------------------------------------------------- 6. verify

log()
log("--- 9. VERIFY ---")
checks = {}


def check(name, ok, detail):
    checks[name] = bool(ok)
    log("  %-26s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))


female_bones_now = {b.name for b in female_rig.data.bones}
groups = {g.name for g in female_mesh.vertex_groups}
matched = groups & female_bones_now
check("rig_bone_count", len(female_bones_now) == 153,
      "%d bones (the master's '%s' has %d)" % (len(female_bones_now), MALE_RIG,
                                               len(master_rig.data.bones)))
check("own_rig_not_male", female_rig is not master_rig
      and female_bones_now == male_bones,
      "her rig is a separate armature with the same %d bone names" % len(female_bones_now))
check("vertex_groups_resolve", len(matched) == len(groups),
      "%d / %d vertex groups name a bone that exists in HER rig" % (len(matched), len(groups)))
if len(matched) != len(groups):
    log("      unmatched: %s" % ", ".join(sorted(groups - female_bones_now)[:12]))

weighted, total = weighted_fraction(female_mesh, female_bones_now)
check("all_verts_weighted", weighted == total, "%d / %d sampled vertices weighted" % (weighted, total))

mod_targets = [m.object.name if m.object else None
               for m in female_mesh.modifiers if m.type == "ARMATURE"]
check("modifier_target", mod_targets == [RIG_NAME],
      "armature modifier -> %s (must be '%s', never '%s')" % (mod_targets, RIG_NAME, MALE_RIG))
check("mesh_local_is_rig_local",
      matrix_max_delta(female_mesh.matrix_parent_inverse, Matrix.Identity(4)) <= 1e-6
      and matrix_max_delta(female_mesh.matrix_basis, Matrix.Identity(4)) <= 1e-6,
      "parent-inverse and basis are identity, so mesh-local == rig-local (the male body's arrangement)")

female_points = world_points(female_mesh)
f_low, f_high = bounds_of(female_points)
male_points = world_points(master_mesh)
m_low, m_high = bounds_of(male_points)
f_height = f_high[2] - f_low[2]
m_height = m_high[2] - m_low[2]
log("  female world bounds : %s .. %s" % (tuple(round(v, 4) for v in f_low),
                                          tuple(round(v, 4) for v in f_high)))
log("  male   world bounds : %s .. %s" % (tuple(round(v, 4) for v in m_low),
                                          tuple(round(v, 4) for v in m_high)))
check("human_sized", abs(f_height - m_height) <= MAX_HEIGHT_DIFF_M,
      "female %.4f m vs male %.4f m (delta %+.4f m, limit %.3f)"
      % (f_height, m_height, f_height - m_height, MAX_HEIGHT_DIFF_M))
check("feet_on_floor", abs(f_low[2]) <= MAX_FLOOR_GAP_M,
      "female z_min=%+.4f m (limit %.3f)" % (f_low[2], MAX_FLOOR_GAP_M))

gap = gap_stats(bone_centroids(female_rig, female_mesh,
                              [v.co for v in female_mesh.data.vertices]))
female_body_len = longest_extent([v.co for v in female_mesh.data.vertices])
final_frac = (gap["max"] / female_body_len) if gap else 1.0
check("skeleton_inside_body", gap is not None
      and final_frac <= max(3.0 * male_frac, male_frac + 0.005),
      "bone -> its own vertices: median %.3f cm, p90 %.3f cm, max %.3f cm = %.2f%% of body length"
      " (the master's male body reads %.3f / %.3f / %.3f cm = %.2f%% - the control, not a guess)"
      % (gap["median"], gap["p90"], gap["max"], 100.0 * final_frac,
         male_gap["median"], male_gap["p90"], male_gap["max"], 100.0 * male_frac)
      if gap else "no weighted bones")

f_forward = foot_forward(female_rig, female_mesh)
m_forward = foot_forward(master_rig, master_mesh)
check("facing_matches_male", f_forward is not None and m_forward is not None
      and (f_forward > 0) == (m_forward > 0),
      "toes reach %+.4f m along world Y past the head (male %+.4f m)"
      % (f_forward or 0.0, m_forward or 0.0))

# A body in the same pose sits within a hand's width of its sibling. Measured with the offset removed, so
# a parked body is not mistaken for a misplaced one. This catches a 180 degree turn, which bounds and
# bone residuals both miss.
shift = [p - OFFSET for p in female_points]
step = max(1, len(shift) // 400)
nearest = sorted(min((point - other).length for other in male_points)
                 for point in shift[::step])
median_nn = nearest[len(nearest) // 2]
check("sits_where_male_stands", median_nn <= MAX_FACING_GAP_M,
      "female->male nearest-vertex distance (offset removed): median %.4f m, p95 %.4f m (limit %.2f)"
      " - a 180 degree turn would read ~0.5 m"
      % (median_nn, nearest[int(0.95 * len(nearest))], MAX_FACING_GAP_M))

other_hips = [o.name for o in bpy.data.objects
              if o.type == "ARMATURE" and o is not master_rig
              and o is not female_rig and {b.name for b in o.data.bones} == male_bones]
check("no_duplicate_rig", not other_hips,
      "no third armature carries the UMA bone set%s"
      % ("" if not other_hips else " - found %s" % other_hips))

after_male = male_fingerprint()
check("male_untouched", after_male == before_male,
      "vert/poly/vgroup counts, coordinate checksum, modifiers, parent and rig matrix all unchanged"
      if after_male == before_male else
      "CHANGED: %s" % {k: (before_male[k], after_male[k])
                       for k in before_male if before_male[k] != after_male[k]})

ok = all(checks.values())
log()
log("  %d / %d checks passed" % (sum(1 for v in checks.values() if v), len(checks)))
if not ok:
    log("  FAILED: %s" % ", ".join(sorted(k for k, v in checks.items() if not v)))
    if not args.dry_run:
        raise SystemExit("checks failed - refusing to write a file")

# ------------------------------------------------------------------------------------- 10. save

log()
log("--- 10. SAVE ---")
if args.dry_run:
    log("  DRY RUN: nothing written - everything above ran against the live scene in memory.")
else:
    # Saving drops any datablock with no users, and this master carries 22 of them: the backpack,
    # camo-hat and camo-pants PBR sets plus a handful of unnamed images, all packed. Measured: 165 images
    # in the master, 143 after a plain save - a 54 MB loss the task never asked for. `use_fake_user` is
    # Blender's only mechanism for keeping them; --purge-orphans opts back in to the cleanup.
    orphans = [i for i in bpy.data.images if i.users == 0 and not i.use_fake_user]
    if orphans and not args.purge_orphans:
        for image in orphans:
            image.use_fake_user = True
        log("  preserved %d orphaned image(s) by setting a fake user - a plain save would have dropped"
            " them (the backpack / camo-hat / camo-pants PBR sets). --purge-orphans to clean them out."
            % len(orphans))
        log("    %s" % ", ".join(sorted(i.name for i in orphans)))
    elif orphans:
        log("  PURGING %d orphaned image(s) as asked: %s"
            % (len(orphans), ", ".join(sorted(i.name for i in orphans))))

    os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
    if os.path.abspath(OUTPUT) == os.path.abspath(bpy.data.filepath):
        backup = OUTPUT[:-len(".blend")] + ".pre-female.blend"
        if not os.path.exists(backup):
            shutil.copy2(OUTPUT, backup)
            log("  backup written: %s" % backup)
        else:
            log("  backup already exists, left alone: %s" % backup)
    bpy.ops.wm.save_as_mainfile(filepath=OUTPUT)
    log("  SAVED %s (%.1f MB)  images: %d"
        % (OUTPUT, os.path.getsize(OUTPUT) / (1024.0 * 1024.0), len(bpy.data.images)))

log()
log("MERGE %s" % ("COMPLETE" if ok else "INCOMPLETE"))
print("report -> %s" % REPORT)
