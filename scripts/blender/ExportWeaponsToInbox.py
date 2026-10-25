"""Normalise every weapon to true metres, pivot at the grip, and add a Muzzle empty.

Run headless:

    blender --background --python scripts/blender/ExportWeaponsToInbox.py

WHY THIS DOES NOT RE-MODEL ANYTHING. Measured in Blender, every source FBX is already ~1.91 m with
correct proportions and a sane vertex count. What is wrong is (a) the length is arbitrary and identical
for a pistol and a rifle, (b) the pivot sits at the model's CENTRE so a grip-held weapon floats, and
(c) no weapon has a muzzle. All three are transforms, so this script applies them and writes to the
inbox; the source FBX is never modified.

The length table is the only editorial content here. It is deliberately per-weapon and in metres, so
"how big is a Glock" is answered once, in one place, rather than inferred from a bounding box.

Output: Assets/00_Inbox/Models/<Item>.fbx (the inbox is FLAT - the category comes from the pipeline
preset, see docs/uma-content-pipeline.md §14), plus a JSON report under artifacts/uma-export/.
"""

import json
import math
import os
import sys
import traceback

import bpy
from mathutils import Matrix, Vector

PROJECT = r"A:\Zombera"
MODELS_ROOT = os.path.join(PROJECT, "Assets", "01_Game", "05_Combat", "Weapons")
INBOX = os.path.join(PROJECT, "Assets", "00_Inbox", "Models")
REPORT = os.path.join(PROJECT, "artifacts", "uma-export", "weapon-export.json")

# Item name (and output filename) -> real-world length of the weapon, in metres.
# Sources for the numbers: the real firearm or tool each model represents. A Uzi is a machine pistol
# with the stock folded, an M14 is a full battle rifle - they are not the same object and must not be
# the same size.
LENGTH_METRES = {
    "Glock": 0.19,
    "Revolver": 0.28,
    "Uzi": 0.47,
    "M14": 1.12,
    "LMG": 1.10,
    "Shotgun": 1.00,
    "50_Cal": 1.45,
    "Rocket_Propelled_Rifl": 1.40,
    "CrossBow": 0.90,
    "Katana": 1.05,
    # TestBlade is DELIBERATELY ABSENT. Its FBX is byte-identical to Katana's (same 1527 verts, same
    # bounds to four decimals), so exporting it again would just re-create a duplicate of a weapon we
    # already have. It is being dropped as an item rather than rescaled.
    "Fire_Axe": 0.75,
    "FryingPan": 0.30,
    "Pool_cue": 1.45,
    "SledgeHammer": 0.90,
}

# Weapons whose barrel points along the LONGEST axis; everything here does. Kept explicit so a future
# model that is long in one axis but fires along another can be declared rather than silently wrong.
GROUPS = ("Pistol", "Rifle", "Shotgun", "Melee", "Bow", "Throwable")

lines = []


def say(text):
    lines.append(text)
    print(text)


def write_report(payload):
    os.makedirs(os.path.dirname(REPORT), exist_ok=True)
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2)


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def mesh_objects():
    return [o for o in bpy.context.scene.objects if o.type == "MESH"]


def clear_muzzle_markers():
    """Delete every existing 'Muzzle*' object so exactly one is created, however often this runs.

    WHY THIS IS NEEDED AT ALL - the export reads back its own output. find_sources() prefers the
    Weapons/<Category>/<Item>/Model/ copy, and UmaIngestStage overwrites that copy with whatever this
    script last wrote to the inbox. So the muzzle this script adds comes back as an input on the next
    run, Blender de-duplicates the name to 'Muzzle.001', and the count grows. MEASURED after two runs:
    every exported FBX held BOTH 'Muzzle' and 'Muzzle.001' as root siblings, and all 14 equip prefabs
    inherited the pair.

    It is harmless today only because the duplicates sit at identical positions - verified, distance
    0.0000 on all 14 - so it was a cosmetic wart rather than a broken muzzle. It would not stay
    harmless: a third run would add 'Muzzle.002', and anything resolving a muzzle by name has to pick
    one. Removing them and creating ours unconditionally makes the marker count 1 by construction, so
    the loop cannot compound.
    """
    doomed = [o for o in bpy.context.scene.objects if o.name.lower().startswith("muzzle")]
    for obj in doomed:
        bpy.data.objects.remove(obj, do_unlink=True)
    return len(doomed)


def world_bounds(objects):
    lo = Vector((1e18, 1e18, 1e18))
    hi = Vector((-1e18, -1e18, -1e18))
    for obj in objects:
        for corner in obj.bound_box:
            w = obj.matrix_world @ Vector(corner)
            lo.x = min(lo.x, w.x); lo.y = min(lo.y, w.y); lo.z = min(lo.z, w.z)
            hi.x = max(hi.x, w.x); hi.y = max(hi.y, w.y); hi.z = max(hi.z, w.z)
    return lo, hi


def find_sources():
    """Every weapon FBX in the project, keyed by file stem."""
    found = {}
    for dirpath, _dirs, filenames in os.walk(MODELS_ROOT):
        for name in filenames:
            if not name.lower().endswith(".fbx"):
                continue
            stem = os.path.splitext(name)[0]
            if stem not in LENGTH_METRES:
                continue
            # Prefer the Model/ copy over any stray duplicate.
            path = os.path.join(dirpath, name)
            if stem not in found or os.sep + "Model" + os.sep in path:
                found[stem] = path
    return found


def normalise(stem, source_path):
    reset_scene()
    bpy.ops.import_scene.fbx(filepath=source_path)

    # Strip any marker a previous run left behind BEFORE anything is measured, so the stale empties can
    # never be exported alongside the one created below.
    stale_markers = clear_muzzle_markers()

    objects = mesh_objects()
    if not objects:
        raise RuntimeError("no mesh objects imported from %s" % source_path)

    lo, hi = world_bounds(objects)
    size = hi - lo
    axis_index = max(range(3), key=lambda i: size[i])
    axis = "XYZ"[axis_index]
    target = LENGTH_METRES[stem]
    factor = target / max(size)

    # ------------------------------------------------------------------ scale about the origin
    # Every object gets the same factor and the same pivot, so relative placement inside a multi-part
    # model (a wrapper plus its gun) is preserved.
    for obj in bpy.context.scene.objects:
        if obj.parent is not None:
            continue  # children follow their parent's matrix
        obj.location = obj.location * factor
        obj.scale = obj.scale * factor

    bpy.context.view_layer.update()

    lo2, hi2 = world_bounds(mesh_objects())
    size2 = hi2 - lo2

    # ------------------------------------------------------------------ pivot to the grip
    # THE GRIP IS THE END THE HAND HOLDS, which for a barrel-aligned model is the LOW end of the
    # longest axis. Moving the mesh so that end sits at the origin puts the pivot where the hand is,
    # so the equip socket needs no offset to look right. Negative axis sign is not a concern: the
    # models are not mirrored, and the end nearer zero is the grip end.
    barrel = max(range(3), key=lambda i: size2[i])

    # ------------------------------------------------------------------ pivot to the grip
    # THE ORIGIN GOES AT THE LOW END OF THE BARREL AXIS, and the mesh moves the OPPOSITE way to get it
    # there: a bound of -0.560 is brought to 0 by adding +0.560, so delta = -low.
    #
    # Two earlier revisions got this wrong in ways worth keeping:
    #   * delta = +near_end  -> identical to -low only when the low end is the near end, which is why
    #     Fire_Axe (low end ~0) passed while every gun landed grip=-length, muzzle=0;
    #   * "pick the end by larger magnitude" -> picks the grip, not the muzzle, and put BOTH markers on
    #     the same point.
    # The comment on the reported numbers is the check that matters: grip must be 0 and muzzle +length.
    low_end = lo2[barrel]
    delta = Vector((0.0, 0.0, 0.0))
    delta[barrel] = -low_end

    for obj in bpy.context.scene.objects:
        if obj.parent is not None:
            continue
        obj.location = obj.location + delta

    bpy.context.view_layer.update()

    # ------------------------------------------------------------------ bake the transform into the mesh
    # EVERY MESH OBJECT IS COLLAPSED TO IDENTITY HERE, so the FBX carries geometry at its final size and
    # no compensating node transform.
    #
    # WHY THIS IS NOT OPTIONAL. Until this step the fit and the pivot lived on the OBJECT (`obj.scale`,
    # `obj.location`), which Blender writes as a nested node transform instead of into the vertices. The
    # exported Glock then held a 0.019 mesh under a x9.947 node, and the 50_Cal a 1.91 mesh under a x75.92
    # node - both "correct" only for a consumer that multiplies the node in. MEASURED, two consumers
    # disagreed by exactly 100x on the same file: Unity imported Inbox/Glock.fbx as 0.190 m but the
    # pipeline's own copy at Model/Glock.fbx as 19.000 m, because the mesh read 0.0191 in one and 1.9101 in
    # the other. A weapon 100x too large is what that looks like in the scene - a rifle the size of a block.
    #
    # With the transform baked there is nothing left to interpret: the vertices ARE metres, every node is
    # identity, and global_scale=1 / apply_unit_scale=True below agree with them. This is also what the
    # garments already rely on - UmaIngestStage sets useFileScale=false precisely so mesh-local lands in
    # metres.
    for obj in bpy.context.scene.objects:
        if obj.type != "MESH":
            continue  # the Muzzle empty is placed in the already-baked space just below

        if obj.data.users > 1:
            obj.data = obj.data.copy()  # never transform a mesh another object also draws

        # matrix_world carries the parent, so this resolves the whole chain and the parent can then be
        # dropped without moving anything.
        obj.data.transform(obj.matrix_world)
        obj.parent = None
        obj.matrix_world = Matrix.Identity(4)
        obj.data.update()

    bpy.context.view_layer.update()

    lo3, hi3 = world_bounds(mesh_objects())
    size3 = hi3 - lo3

    # ------------------------------------------------------------------ muzzle at the far end
    muzzle_local = Vector((0.0, 0.0, 0.0))
    muzzle_local[barrel] = hi3[barrel]
    # Place it at the centre of the other two axes so the marker is inside the silhouette.
    for other in range(3):
        if other == barrel:
            continue
        muzzle_local[other] = (lo3[other] + hi3[other]) * 0.5

    muzzle = bpy.data.objects.new("Muzzle", None)
    muzzle.empty_display_type = "ARROWS"
    muzzle.empty_display_size = max(0.01, min(0.05, target * 0.05))
    muzzle.location = muzzle_local
    bpy.context.scene.collection.objects.link(muzzle)

    # ------------------------------------------------------------------ export
    os.makedirs(INBOX, exist_ok=True)
    out_path = os.path.join(INBOX, stem + ".fbx")
    bpy.ops.export_scene.fbx(
        filepath=out_path,
        use_selection=False,
        object_types={"MESH", "EMPTY"},
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_NONE",
        bake_space_transform=False,
        use_mesh_modifiers=False,
        mesh_smooth_type="FACE",
        path_mode="COPY",
        embed_textures=False,
        axis_forward="-Z",
        axis_up="Y",
    )

    return {
        "item": stem,
        "source": os.path.relpath(source_path, PROJECT).replace("\\", "/"),
        "output": os.path.relpath(out_path, PROJECT).replace("\\", "/"),
        "source_longest": round(max(size), 5),
        "source_axis": axis,
        "target_longest": target,
        "scale_factor": round(factor, 6),
        "result_longest": round(max(size3), 5),
        "barrel_axis": "XYZ"[barrel],
        # AFTER the shift: min should be 0.00 (the grip, at the origin) and max should be the target
        # length (the muzzle). Reporting both ends is what makes a wrong-sign shift impossible to miss -
        # the earlier revision reported only one number, labelled "grip", and it was the muzzle.
        "grip_at": round(lo3[barrel], 5),
        "muzzle_at": round(hi3[barrel], 5),
        "muzzle_marker": round(muzzle_local[barrel], 5),
        # The proof that the bake happened. Every node must be identity, because a surviving non-identity
        # scale is exactly the x9.947 / x75.92 that made some consumers read the model 100x too large.
        # Reporting the worst offender turns a silent 100x scale error into a number in the report.
        "max_node_scale_error": round(max_node_scale_error(), 6),
        # How many stale markers were removed. Non-zero is expected while the source files still carry
        # duplicates from the export/ingest loop; it should fall to 0 once they have been rewritten.
        "stale_markers_removed": stale_markers,
    }


def max_node_scale_error():
    """Largest deviation from an identity scale across every object, mesh or empty."""
    worst = 0.0
    for obj in bpy.context.scene.objects:
        s = obj.scale
        worst = max(worst, abs(s.x - 1.0), abs(s.y - 1.0), abs(s.z - 1.0))
    return worst


def main():
    sources = find_sources()
    missing = sorted(set(LENGTH_METRES) - set(sources))
    say("weapons found=%d  missing=%s" % (len(sources), missing or "none"))

    results = []
    for stem in sorted(LENGTH_METRES):
        if stem not in sources:
            results.append({"item": stem, "ok": False, "error": "source FBX not found"})
            continue
        try:
            entry = normalise(stem, sources[stem])
            # An inverted shift shows up here as grip != 0 or muzzle != length, so assert it rather than
            # trusting the eye. This is the check that would have caught the wrong-sign bug immediately.
            axis = entry["barrel_axis"]
            span_ok = abs(entry["grip_at"]) < 1e-3 and abs(entry["muzzle_at"] - entry["target_longest"]) < 1e-3
            # BOTH conditions, because either one alone exported a broken weapon: a wrong-sign pivot put the
            # muzzle at the grip, and an unbaked object scale made the model 100x too large. Passing only one
            # of them would still mean the asset is wrong.
            scale_ok = entry["max_node_scale_error"] < 1e-3
            entry["span_ok"] = span_ok
            entry["nodes_clean"] = scale_ok
            all_ok = span_ok and scale_ok
            entry["ok"] = all_ok
            say("  {}  {:<24} {:.4f} -> {:.4f} m (x{:.4f})  {}: grip={:.4f} muzzle={:.4f} marker={:.4f} nodeScaleErr={:.6f} staleMuzzles={}".format(
                "OK  " if all_ok else "BAD ",
                stem, entry["source_longest"], entry["result_longest"], entry["scale_factor"],
                axis, entry["grip_at"], entry["muzzle_at"], entry["muzzle_marker"],
                entry["max_node_scale_error"], entry["stale_markers_removed"]))
        except Exception as exc:  # noqa: BLE001 - one bad model must not stop the batch
            entry = {"item": stem, "ok": False,
                     "error": "%s: %s" % (type(exc).__name__, exc),
                     "trace": traceback.format_exc()}
            say("  FAIL {:<24} {}".format(stem, entry["error"]))
        results.append(entry)

    ok = sum(1 for r in results if r.get("ok"))
    write_report(results)
    say("EXPORT_DONE ok=%d failed=%d -> %s" % (ok, len(results) - ok, REPORT))
    # A caller that reads the exit status must be able to see a failed item without parsing stdout.
    sys.exit(0 if ok == len(results) else 1)


main()
