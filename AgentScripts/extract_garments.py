"""Reduce the 265 MB master to a small work blend holding just the rig and the finished garments.

WHY A WORK BLEND AT ALL. The export needs several passes (orientation, wrapper bones, UV repair, join) and
each pass re-opens the file. Against the master that is a 265 MB load every time; against this it is 3-4 MB.
The reduction is only about speed - nothing here changes geometry.

THE ONE THING THAT IS EASY TO GET WRONG. The garments hang off an EMPTY chain (UMA_Male_Rig -> Global ->
Position -> Hips) and the armature itself is a child of it, at scale 0.01. Deleting the empties without
first folding their transform into each survivor would silently rescale the rig, so every kept object has its
matrix_world captured BEFORE the unparent and restored AFTER.

READS THE MASTER, NEVER SAVES IT. Writes only the work blend and a JSON report.
"""

import json
import os
import sys

import bpy
from mathutils import Matrix

MASTER = r"C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend"
OUT_BLEND = r"A:\Zombera\artifacts\uma-export\garment_work.blend"
OUT_REPORT = r"A:\Zombera\artifacts\uma-export\extract-report.json"

ARMATURE_NAME = "Hips"
DEFAULT_TARGETS = ["Shirt_Shell", "Pants_Shell", "BackPack_Retopo", "BackPack_Retopo.001",
                   "Boots", "Camo_Hat_Retopo"]

# Collections worth listing so a reference body can be found without dumping the whole file.
INTERESTING_COLLECTIONS = ("UMA", "Clothes", "Weighted_Optimised_Clothes")

lines = []


def say(text):
    lines.append(text)
    print(text)


def targets_from_argv():
    if "--" not in sys.argv:
        return DEFAULT_TARGETS
    extra = [a for a in sys.argv[sys.argv.index("--") + 1:] if a.strip()]
    return extra or DEFAULT_TARGETS


def main():
    targets = targets_from_argv()
    bpy.ops.wm.open_mainfile(filepath=MASTER)
    say("opened %s" % MASTER)

    # Unhide before reading ANY matrix: a viewport-hidden object is excluded from the depsgraph and its
    # matrix_world then reads stale, missing the parent transforms. That measurement error has already cost
    # this project one wrong diagnosis, so it is neutralised at the door.
    for obj in bpy.data.objects:
        obj.hide_viewport = False
        obj.hide_render = False
        try:
            obj.hide_set(False)
        except RuntimeError:
            pass
    bpy.context.view_layer.update()

    missing = [n for n in targets if bpy.data.objects.get(n) is None]
    if missing:
        raise SystemExit("missing from the master: %s" % ", ".join(missing))

    armature = bpy.data.objects.get(ARMATURE_NAME)
    if armature is None:
        raise SystemExit("no armature named %r" % ARMATURE_NAME)

    # Pose state, reported before anything is touched. A posed rig does NOT change the exported rest data
    # (the export reads base mesh vertices plus weights, and use_mesh_modifiers=False), but a pose this far
    # from rest is worth knowing about when a render looks wrong later.
    posed = [b.name for b in armature.pose.bones
             if (b.matrix_basis - Matrix.Identity(4)).median_scale > 1e-9
             or b.matrix_basis.to_translation().length > 1e-9]
    say("armature pose: %d of %d bones off rest %s"
        % (len(posed), len(armature.pose.bones), ("e.g. " + ", ".join(posed[:6])) if posed else ""))

    keep_names = set(targets) | {ARMATURE_NAME}
    keep = [bpy.data.objects[n] for n in keep_names]

    # Capture world matrices first, then unparent, then restore. Doing it in this order is what makes the
    # empties safe to delete.
    saved = {obj.name: obj.matrix_world.copy() for obj in keep}

    doomed = [obj for obj in bpy.data.objects if obj.name not in keep_names]
    say("removing %d objects, keeping %d" % (len(doomed), len(keep)))

    for obj in keep:
        obj.parent = None
    for obj in doomed:
        bpy.data.objects.remove(obj, do_unlink=True)

    for obj in keep:
        obj.matrix_world = saved[obj.name]
    bpy.context.view_layer.update()

    drift = {}
    for obj in keep:
        before = saved[obj.name].to_translation()
        after = obj.matrix_world.to_translation()
        drift[obj.name] = round((after - before).length, 9)

    say("")
    say("=== kept objects (world transform preserved) ===")
    for obj in sorted(keep, key=lambda o: o.name):
        scale = obj.matrix_world.to_scale()
        say("  %-22s %-8s scale=(%.6f, %.6f, %.6f)  world-drift=%.9f"
            % (obj.name, obj.type, scale.x, scale.y, scale.z, drift[obj.name]))
    worst = max(drift.values()) if drift else 0.0
    if worst > 1e-5:
        raise SystemExit("unparenting moved an object (worst %.6f) -- aborting" % worst)

    if armature.data.bones.get("Root") is None:
        say("  NOTE: no bone named 'Root'. UMA's slot builder resolves one by name; the export synthesises it.")

    # Anything still in the file, for reference.
    remaining = sorted(o.name for o in bpy.data.objects)
    say("  file now holds: %s" % ", ".join(remaining))

    # A reference body would let the garment orientation be measured rather than assumed. Report candidates
    # from the collections that would hold one, plus the biggest meshes overall.
    body_candidates = []
    for coll_name in INTERESTING_COLLECTIONS:
        coll = bpy.data.collections.get(coll_name)
        if coll is None:
            continue
        for obj in coll.all_objects:
            if obj.type == "MESH":
                body_candidates.append({"collection": coll_name, "name": obj.name,
                                        "verts": len(obj.data.vertices)})
    say("")
    say("=== collections of interest (%d meshes) ===" % len(body_candidates))
    for entry in sorted(body_candidates, key=lambda e: -e["verts"])[:15]:
        say("  %-28s %-26s verts=%d" % (entry["collection"], entry["name"], entry["verts"]))

    os.makedirs(os.path.dirname(OUT_BLEND), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    size_mb = os.path.getsize(OUT_BLEND) / (1024.0 * 1024.0)
    say("")
    say("saved %s (%.2f MB)" % (OUT_BLEND, size_mb))

    report = {
        "master": MASTER,
        "work": OUT_BLEND,
        "work_mb": round(size_mb, 2),
        "kept": remaining,
        "targets": targets,
        "posed_bones": len(posed),
        "worst_unparent_drift": worst,
        "body_candidates": body_candidates,
    }
    with open(OUT_REPORT, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    say("WROTE %s" % OUT_REPORT)
    print("EXTRACT_DONE")


main()
