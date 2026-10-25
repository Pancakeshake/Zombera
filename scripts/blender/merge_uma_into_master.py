"""Append the UMA body (rig + skinned meshes + weights) into a master .blend.

WHY THIS EXISTS
Master.blend holds the character *sources* (13 high-poly zombies, the retopo variants and their 24-bone
rigs, weapons, a vehicle) and NOTHING UMA. It carries no armature with UMA's bone names and no mesh with a
usable skin: every zombie source mesh has `vgroups=0`. The UMA character - the 153-bone `Hips` rig, the
`UMA_Human_Male` body and the `Shirt_Fix` garment, all three skinned with 102 vertex groups - lives in
`artifacts/uma-export/uma_work.blend`.

So "get the UMA character and weights into Master.blend" is an APPEND of the UMA working set, and the two
things worth being careful about are the ones this script exists to get right:

  1. **Weights must still bind after the append.** A SkinnedMeshRenderer needs the armature modifier to
     name an armature that is also in the file, and every vertex group to name a bone that armature
     actually has. Appending the armature alongside the meshes is what makes that work - appending a mesh
     alone would arrive with 102 vertex groups and no bones to drive them. The script verifies binding by
     bone NAME after the merge rather than trusting that append resolved the pointer.

  2. **The six UMA objects do not all live in the same collection.** In `uma_work.blend` the armature and
     body sit in `Collection`, the shirt sits in the scene root, and `_Archive` holds the original 2014
     import. Only the first two groups are the live working set, so this script appends a named ALLOWLIST
     (`--objects`) instead of "everything in the file" - appending `_Archive` would double the skeleton.

USAGE

    blender.exe --background <master.blend> --python merge_uma_into_master.py -- ^
        --output <out.blend> --source <uma_work.blend> --collection UMA [--offset X,Y,Z] [--report <txt>]

`--background <master.blend>` is the BASE: the file is loaded, the UMA set is appended to it, and the
result is written to `--output`. Pass the same path for both to edit in place - the script takes a
`<output>.pre-uma.blend` backup first when it is about to overwrite its own input.

All arguments are optional except that they are read positionally as `--key value` pairs after `--`.
"""

import json
import os
import shutil
import sys

import bpy

# ---------------------------------------------------------------------------------------------------
# Arguments
# ---------------------------------------------------------------------------------------------------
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

SOURCE = os.path.abspath(opts.get("source", r"A:\Zombera\artifacts\uma-export\uma_work.blend"))
OUTPUT = os.path.abspath(opts.get("output", r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"))
COLLECTION = opts.get("collection", "UMA")
REPORT = os.path.abspath(opts.get("report", r"A:\Zombera\artifacts\merge-uma-master\merge-report.txt"))
OFFSET = [float(v) for v in opts.get("offset", "0,0,0").split(",")]

# The live UMA working set. `_Archive` is deliberately excluded: it holds the original 2014 UMA import
# (Global/Male_Unified/Position/UMA_Male_Rig) which would add a second, stale skeleton to the scene.
OBJECTS = [n.strip() for n in opts.get(
    "objects", "Hips,UMA_Human_Male,Shirt_Fix").split(",") if n.strip()]

log_lines = []


def log(msg=""):
    """Print and persist each line as it happens.

    An uncaught exception inside a `--background --python` script kills Blender before any end-of-run
    write, so a report assembled only at the end is missing exactly when it is most needed. Measured
    here: a TypeError in the weight sampling left the run's whole APPEND and VERIFY output unreadable.
    Rewriting a ~4 KB file per line costs nothing and makes the log always current.
    """
    print(msg)
    log_lines.append(msg)
    try:
        os.makedirs(os.path.dirname(REPORT), exist_ok=True)
        with open(REPORT, "w", encoding="utf-8") as handle:
            handle.write("\n".join(log_lines) + "\n")
    except OSError:
        pass


# ---------------------------------------------------------------------------------------------------
# 1. Describe the base BEFORE anything is appended, so the report can show a real delta
# ---------------------------------------------------------------------------------------------------
base_path = bpy.data.filepath
log("=" * 78)
log("MERGE UMA INTO MASTER")
log("=" * 78)
log("BASE   : %s" % base_path)
log("SOURCE : %s" % SOURCE)
log("OUTPUT : %s" % OUTPUT)
log("OBJECTS: %s" % ", ".join(OBJECTS))
log("OFFSET : %s" % OFFSET)


def snapshot():
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    return {
        "objects": len(bpy.data.objects),
        "meshes": len(meshes),
        "armatures": len(arms),
        "materials": len(bpy.data.materials),
        "images": len(bpy.data.images),
        "actions": len(bpy.data.actions),
        "names": set(bpy.data.objects.keys()),
    }


before = snapshot()
log()
log("--- BASE STATE ---")
for k in ("objects", "meshes", "armatures", "materials", "images", "actions"):
    log("  %-12s %d" % (k, before[k]))

# Name collisions matter: Blender silently renames an appended object to `Name.001`, which would leave the
# mesh pointing at an armature under a different name than every reference to it.
collisions = [n for n in OBJECTS if n in before["names"]]
if collisions:
    log("  WARNING: name collisions with the base - appended copies will be suffixed: %s"
        % ", ".join(collisions))

if not os.path.exists(SOURCE):
    raise SystemExit("source blend not found: %s" % SOURCE)


def ensure_collection(name, parent):
    existing = bpy.data.collections.get(name)
    if existing is not None:
        return existing, False
    coll = bpy.data.collections.new(name)
    parent.children.link(coll)
    return coll, True


# ---------------------------------------------------------------------------------------------------
# 2. Append - ALL names in ONE call.
#
# This is the trap that cost a run. `bpy.ops.wm.append` pulls a datablock's DEPENDENCIES with it, and the
# UMA objects hang off a four-deep empty chain (`Male_Unified <- UMA_Male_Rig <- Global <- Position <-
# Hips`). Appending the three names one at a time re-walked that chain each time: the rig came in once, then
# `UMA_Human_Male` dragged a SECOND `Hips` in, then `Shirt_Fix` a THIRD. Measured - 17 objects and three
# copies of every empty.
#
# The copies are not merely clutter. The first `Hips` datablock kept the name; the second became `Hips.001`
# and the appended meshes' armature modifiers pointed AT IT, so `Hips` looked correct in the outliner while
# every weight in the file was bound to a duplicate. One call lets Blender resolve the shared chain once.
# ---------------------------------------------------------------------------------------------------
target, created = ensure_collection(COLLECTION, bpy.context.scene.collection)
log()
log("--- APPEND ---")
log("  target collection '%s' %s" % (COLLECTION, "(created)" if created else "(already existed)"))

missing = []
try:
    bpy.ops.wm.append(
        filepath=os.path.join(SOURCE, "Object", OBJECTS[0]),
        directory=SOURCE + "/Object/",
        files=[{"name": n} for n in OBJECTS],
        do_reuse_local_id=True,
    )
except Exception as exc:                                                # noqa: BLE001 - report and abort
    raise SystemExit("append failed: %s: %s" % (type(exc).__name__, exc))

appended = [bpy.data.objects[n] for n in OBJECTS if n in bpy.data.objects]
for n in OBJECTS:
    if n not in bpy.data.objects:
        missing.append((n, "not present after append"))
        log("  FAILED  %-20s not present after append" % n)
        continue
    obj = bpy.data.objects[n]
    log("  OK      %-20s type=%-9s verts=%s vgroups=%d modifiers=%s"
        % (n, obj.type,
           len(obj.data.vertices) if obj.type == "MESH" else "-",
           len(obj.vertex_groups),
           ",".join(m.type for m in obj.modifiers) if obj.type == "MESH" else "-"))

if not appended:
    raise SystemExit("nothing was appended - aborting rather than writing an unchanged file")

# Anything else that arrived is a dependency (the empty chain above the rig). Keep it - it carries the UMA
# transform - but name it so the report shows what came along.
after = snapshot()
extra_names = sorted(after["names"] - before["names"] - set(OBJECTS))
log()
log("  dependencies pulled in alongside (%d): %s"
    % (len(extra_names), ", ".join(extra_names) if extra_names else "(none)"))

# A dependency chain that arrived twice would name a duplicate armature, and a modifier aimed at that
# duplicate would leave the real armature unused. Detect it instead of trusting the append. Only names
# derived from the appended dependency set count - the base file ships its own `Stripper.001`/`Swat.001`
# (a second variant of each zombie) and warning about those would train the reader to ignore this line.
dep_roots = set(OBJECTS) | set(extra_names)
dupes = sorted(n for n in after["names"]
               if n.rsplit(".", 1)[-1].isdigit() and n.rsplit(".", 1)[0] in dep_roots)
if dupes:
    log("  WARNING: the append duplicated datablocks: %s" % ", ".join(dupes))
else:
    log("  no duplicate datablocks from the append")

# ---------------------------------------------------------------------------------------------------
# 3. Offset, then re-home into the target collection
# ---------------------------------------------------------------------------------------------------
if any(abs(v) > 1e-9 for v in OFFSET):
    log()
    log("--- OFFSET ---")
    for obj in appended:
        if obj.parent is not None:
            # A parented mesh inherits its parent's move; nudging it too would double the offset.
            log("  skip  %-20s (parented to %s)" % (obj.name, obj.parent.name))
            continue
        obj.location = [obj.location[k] + OFFSET[k] for k in range(3)]
        log("  move  %-20s -> (%.3f, %.3f, %.3f)" % (obj.name, *obj.location))

moved = 0
for obj in appended:
    if obj.library is not None:
        continue
    if target.name in [c.name for c in obj.users_collection] and len(obj.users_collection) == 1:
        continue
    for coll in list(obj.users_collection):
        coll.objects.unlink(obj)
    target.objects.link(obj)
    moved += 1
log()
log("--- COLLECTIONS ---")
log("  re-homed %d object(s) into '%s'" % (moved, COLLECTION))
for obj in appended:
    log("  %-20s in [%s]" % (obj.name, ", ".join(c.name for c in obj.users_collection)))

# ---------------------------------------------------------------------------------------------------
# 3b. Re-wire, defensively.
#
# Even with a single append call the modifier target is worth re-checking rather than trusting: a copy of
# the armature under a suffixed name is exactly how a file ends up looking right in the outliner while
# every weight in it is bound to the wrong skeleton. With one armature in the appended set the correct
# target is unambiguous, so re-point anything else at it and say so.
# ---------------------------------------------------------------------------------------------------
log()
log("--- REWIRE ---")

appended_arms = [o for o in appended if o.type == "ARMATURE"]
appended_meshes = [o for o in appended if o.type == "MESH"]

if len(appended_arms) == 1:
    canonical = appended_arms[0]
    for obj in appended_meshes:
        arm_mods = [m for m in obj.modifiers if m.type == "ARMATURE"]
        if not arm_mods:
            mod = obj.modifiers.new(name="Armature", type="ARMATURE")
            mod.object = canonical
            log("  added armature modifier  %-20s -> %s" % (obj.name, canonical.name))
            continue
        for mod in arm_mods:
            if mod.object is canonical:
                log("  ok                       %-20s -> %s" % (obj.name, canonical.name))
                continue
            was = mod.object.name if mod.object else "<None>"
            mod.object = canonical
            log("  RE-POINTED               %-20s %s -> %s" % (obj.name, was, canonical.name))
else:
    log("  SKIPPED: %d armatures in the appended set, target is ambiguous"
        % len(appended_arms))

# ---------------------------------------------------------------------------------------------------
# 4. VERIFY THE BINDING. This is the whole point of the exercise, so it is measured, not assumed:
#    an armature is only useful if each skinned mesh names a bone that exists in it.
# ---------------------------------------------------------------------------------------------------
log()
log("--- VERIFY ---")

arms = appended_arms
if not arms:
    log("  FAIL: no armature was appended - the meshes have nothing to bind to")

# A failed append leaves the file incomplete, so it fails the verdict too. `missing` is reported in
# RESULT but did not reach this flag, which let a partial merge print `binding_ok = True` and save.
overall_ok = bool(arms) and not missing

for arm in arms:
    bones = {b.name for b in arm.data.bones}
    log("  armature '%s' bones=%d deform=%d scale=%.4f"
        % (arm.name, len(bones), len([b for b in arm.data.bones if b.use_deform]),
           arm.matrix_world.to_scale().x))

    for obj in appended_meshes:
        vg_names = {g.name for g in obj.vertex_groups}
        matched = vg_names & bones
        unmatched = sorted(vg_names - bones)

        # Which armature does the modifier actually point at?
        mod_targets = [m.object.name if m.object else None
                       for m in obj.modifiers if m.type == "ARMATURE"]

        bound_ok = all(t == arm.name for t in mod_targets) and bool(mod_targets)

        log("    mesh '%s' verts=%d vgroups=%d" % (obj.name, len(obj.data.vertices), len(vg_names)))
        log("      armature modifier -> %s %s"
            % (", ".join(str(t) for t in mod_targets) or "<none>", "OK" if bound_ok else "MISSING/WRONG"))
        log("      vertex groups matching bones: %d / %d" % (len(matched), len(vg_names)))
        if unmatched:
            log("      UNMATCHED groups (weights that will not deform): %s"
                % ", ".join(unmatched[:12]))
        if not bound_ok:
            overall_ok = False

        # Per-vertex: is every vertex actually weighted to at least one bone that exists here?
        # Iterate by index rather than with an extended slice (`vertices[::step]`). Blender 5.1's
        # `bpy_prop_collection` raised `TypeError: slice indices must be integers` on the slice form even
        # with an int step, which cost two runs - and it fails at the very end, after the append work, so
        # the failure looks like a merge problem when it is only the measurement.
        unweighted = 0
        total = 0
        count = len(obj.data.vertices)
        step = max(1, count // 400)
        for i in range(0, count, step):
            total += 1
            v = obj.data.vertices[i]
            live = [g for g in v.groups
                    if g.weight > 0.0 and obj.vertex_groups[g.group].name in bones]
            if not live:
                unweighted += 1
        pct = (100.0 * unweighted / total) if total else 0.0
        log("      sampled %d of %d verts: %d with no bone-backed weight (%.1f%%)"
            % (total, count, unweighted, pct))
        if pct > 0.0:
            overall_ok = False

# Materials travel with the objects, but a mesh whose slots all resolved to nothing would render grey.
log()
log("--- MATERIALS (appended meshes) ---")
for obj in [o for o in appended if o.type == "MESH"]:
    names = [m.name if m else "<empty slot>" for m in obj.data.materials]
    log("  %-20s %s" % (obj.name, ", ".join(names) if names else "(none)"))

log()
log("--- RESULT ---")
for k in ("objects", "meshes", "armatures", "materials", "images", "actions"):
    log("  %-12s %d -> %d" % (k, before[k], snapshot()[k]))
log("  binding_ok = %s" % overall_ok)
if missing:
    log("  FAILED APPENDS: %s" % json.dumps(missing, indent=1))

# A merge that did not verify must not overwrite the master: no save, no "MERGE DONE", non-zero exit.
# `SystemExit` with a message is this script's existing failure convention (see the append guards above).
if not overall_ok:
    log("  REFUSING TO SAVE: verification failed - %s was not written" % OUTPUT)
    raise SystemExit("binding_ok = False - refusing to write %s" % OUTPUT)

# ---------------------------------------------------------------------------------------------------
# 5. Save
# ---------------------------------------------------------------------------------------------------
log()
log("--- SAVE ---")
os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)

# Overwriting the file we opened is legal but irreversible, so refresh a single copy of its state on
# EVERY run that is about to overwrite it - not only the first. The old `if not os.path.exists` kept the
# backup of the state before the FIRST run and then silently overwrote the master on every re-run (the
# normal case when tuning an offset). One fixed name keeps this bounded to one extra ~389 MB file.
if os.path.abspath(OUTPUT) == os.path.abspath(base_path):
    backup = OUTPUT[:-len(".blend")] + ".pre-uma.blend"
    shutil.copy2(OUTPUT, backup)
    log("  backup refreshed: %s" % backup)

bpy.ops.wm.save_as_mainfile(filepath=OUTPUT)
log("  SAVED %s (%.1f MB)" % (OUTPUT, os.path.getsize(OUTPUT) / (1024.0 * 1024.0)))
log("MERGE DONE")

os.makedirs(os.path.dirname(REPORT), exist_ok=True)
with open(REPORT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(log_lines) + "\n")
print("report -> %s" % REPORT)
