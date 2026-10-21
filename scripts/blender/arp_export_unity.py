"""Export the ARP rig through Auto-Rig Pro's OWN exporter, then prove it is Unity-Humanoid ready.

WHY ARP'S EXPORTER AND NOT BLENDER'S. Blender's `export_scene.fbx` writes the rig as-is, and this rig
cannot be a Unity Humanoid Avatar as-is. Two measured blockers:

  1. `hand.l` / `hand.r` carry ZERO weight - the wrist weights sit on `forearm_twist.l/r` (mass 10.44), so
     Unity's LeftHand/RightHand slots would drive nothing.
  2. The arm hierarchy does not resolve. The arm deforms through `arm_stretch.l` / `forearm_stretch.l`,
     whose parent is `c_traj`, not `shoulder.l`; `forearm_stretch.l` has no child at all, and `hand.l`'s
     parent is `forearm.l`, a CONTROL bone. There is no shoulder -> upper arm -> lower arm -> hand chain.

ARP's exporter exists to solve exactly this. `arp_export_rig_type = 'HUMANOID'` builds a separate
simplified skeleton ("simple bones hierarchy to ensure animation retargetting") and rebakes the control
rig onto it, and `arp_export_twist` transfers twist weights onto the main weights when twist bones are
not exported. Both defaults are the right answer here; they are set explicitly rather than relied on.

Properties come from `scene`, not the operator (`auto_rig_ge.py:11927+`); the operator itself takes only
`filepath`. The full property list is printed at runtime, so a renamed or missing setting shows up in the
log instead of silently doing nothing.

Usage (GUI mode is safer - ARP's export path builds collections and evaluates the depsgraph):

    blender --factory-startup <rigged.blend> --python arp_export_unity.py -- ^
        --output <out.fbx> [--object Nurse] [--rig rig] [--keep-twist] [--bake-anim] [--report <json>]

The input .blend is a LAUNCH ARGUMENT. `bpy.ops.wm.open_mainfile` inside a timer callback is unsafe (it
has produced EXCEPTION_ACCESS_VIOLATION here), so the file must be handed to Blender on the command line.
"""
import argparse
import contextlib
import json
import os
import sys
import traceback

import bpy

STATE = {"report": {}}


def log(msg):
    print("[arp-exp] %s" % msg, flush=True)
    sys.stdout.flush()


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="arp_export_unity")
    p.add_argument("--output", required=True)
    p.add_argument("--object", default="Nurse")
    p.add_argument("--rig", default=None)
    p.add_argument("--keep-twist", action="store_true",
                   help="export twist bones instead of folding their weights into the main bones")
    p.add_argument("--bake-anim", action="store_true",
                   help="bake animations too; off by default since the skeleton alone drives the Avatar")
    p.add_argument("--padded", default=None,
                   help="directory of padded PNGs; REQUIRED for a correct final asset - see apply_padded")
    p.add_argument("--report", default=None)
    p.add_argument("--keep-open", action="store_true")
    return p.parse_args(args)


@contextlib.contextmanager
def ui_context():
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    if window is None:
        raise RuntimeError("no Blender window available")
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def ensure_addon():
    """Make ARP available, then VERIFY by capability rather than by trusting the add-on registry.

    MEASURED TRAP. `addon_utils.enable('auto_rig_pro')` reports failure with
    `Add-on not loaded: "auto_rig_pro", cause: No module named 'auto_rig_pro'` and Blender also logs
    `Extensions: writing cache failed (Permission denied ... extensions\\.cache\\compat.dat)` - yet
    `arp.export` and `scene.arp_export_rig_type` are both present and usable. The extension is packaged as
    `bl_ext.user_default.auto_rig_pro`, so the bare name never resolves, and the cache write failure is
    noise from a sandboxed profile.

    A previous version of this function treated that registry result as fatal and aborted the export. The
    check is therefore on what the add-on actually registered: the operator and the scene properties.
    """
    missing = []
    if not hasattr(bpy.ops.arp, "export"):
        missing.append("bpy.ops.arp.export")
    if not hasattr(bpy.context.scene, "arp_export_rig_type"):
        missing.append("scene.arp_export_rig_type")
    if not missing:
        log("Auto-Rig Pro available (operator + scene properties present)")
        return

    # Not there yet - try to enable it. Any of these may succeed depending on packaging and profile.
    import addon_utils
    for module in ("bl_ext.user_default.auto_rig_pro", "auto_rig_pro"):
        try:
            addon_utils.enable(module, default_set=True, persistent=True)
            log("attempted enable: %s" % module)
        except Exception as exc:  # noqa: BLE001
            log("enable(%s) raised %s: %s" % (module, type(exc).__name__, exc))
    still = [n for n in ("bpy.ops.arp.export",) if not hasattr(bpy.ops.arp, "export")]
    still += [n for n in ("scene.arp_export_rig_type",)
              if not hasattr(bpy.context.scene, "arp_export_rig_type")]
    if still:
        raise SystemExit("Auto-Rig Pro unavailable even after enabling - missing %s" % still)
    log("Auto-Rig Pro became available after enabling")


def image_darkness(rep, tag):
    """Median luminance and black fraction of each baked channel.

    This is the measurement that makes stage 2b non-optional: a coarse retopo mesh covers ~28% of its
    atlas, so the bake leaves the rest black and mipmapping averages that black into the islands. Measured
    on this character, the unpadded basecolor is **58% pure black with p50 = 0.000**; the padded one is
    11% black with p50 = 0.234. Reporting it here means a forgotten `--padded` is visible in the log rather
    than only showing up as dark blotches in the engine.
    """
    import numpy as np
    out = {}
    for img in bpy.data.images:
        if not img.users or not img.name.startswith("Nurse_"):
            continue
        try:
            px = np.array(img.pixels[:], dtype=np.float32).reshape(-1, 4)[:, :3].mean(axis=1)
        except Exception:  # noqa: BLE001
            continue
        out[img.name] = {"p50": round(float(np.percentile(px, 50)), 4),
                         "black_frac": round(float((px < 0.02).mean()), 4)}
        log("%s %-28s p50=%.4f  black_frac=%.3f"
            % (tag, img.name, out[img.name]["p50"], out[img.name]["black_frac"]))
    rep["image_darkness"] = out
    return out


def apply_padded(padded_dir, rep):
    """Point the baked channels at their padded files. Same swap stage 4 performs, same reasoning.

    Skipping this is not a cosmetic difference. `rig_with_padded.py` does it for the Data Transfer route;
    the ARP route needs the identical step, because the ARP rig is built from the BAKED mesh and therefore
    inherits its unpadded image references. Exporting without it ships a model whose textures are 58% black.
    """
    swapped, missing = 0, []
    for img in bpy.data.images:
        if not img.users or not img.name.startswith(("Nurse_", "Material_")):
            continue
        stem = img.name if img.name.lower().endswith(".png") else "%s.png" % img.name
        path = os.path.join(padded_dir, stem)
        if not os.path.exists(path):
            missing.append(img.name)
            continue
        old = img.filepath
        img.filepath = path
        img.filepath_raw = path
        try:
            # UNPACK BEFORE RELOAD. With the image already packed, repointing the filepath and calling
            # `reload()` keeps the EXISTING packed buffer, so the pixel data does not change at all.
            # Measured: the swap reported success while `image_darkness` read byte-identical values before
            # and after. `unpack(method='REMOVE')` drops the packed buffer so `reload()` genuinely reads
            # from disk - measured p50 0.0000 -> 0.2340, black_frac 0.580 -> 0.110.
            img.unpack(method="REMOVE")
            img.reload()
            img.pack()
            swapped += 1
            log("  %-30s <- padded (was %s)" % (img.name, os.path.basename(old) or "<packed>"))
        except Exception as exc:  # noqa: BLE001
            log("  %-30s FAILED: %s" % (img.name, exc))
    log("swapped %d channels to padded textures (missing: %s)" % (swapped, missing))
    rep["padded_swapped"] = swapped
    rep["padded_missing"] = missing
    if swapped == 0:
        raise SystemExit("no padded texture was applied - the export would have 58%% black basecolor")


def set_props(opts, rep):
    """Set ARP's export settings from the scene, then report what actually stuck."""
    scn = bpy.context.scene
    settings = {
        "arp_export_rig_type": "HUMANOID",   # the simplified retarget-ready skeleton
        "arp_engine_type": "UNITY",
        "arp_export_twist": opts.keep_twist,  # False => twist weights folded onto the main bones
        "arp_twist_fac": 0.5,
        "arp_bake_anim": opts.bake_anim,
        "arp_units_x100": False,             # 1 unit = 1 m; x100 is for Unreal retargeting
        # ARP's own axis handling. Its default (False) matches Unity's `bakeAxisConversion: 0`, and that
        # combination measured WRONG here: decoding the exported FBX showed the geometry tall along Z while
        # the file declared UpAxis=Y, i.e. Unity would apply no correction to data that needed one, and the
        # character arrived rotated. Measured with the flag on, the export is consistent.
        "arp_export_bake_axis_convert": True,
        "arp_ue_root_motion": False,
        "arp_keep_bend_bones": False,
        "arp_full_facial": False,
        "arp_apply_mods": True,
        "arp_export_noparent": False,
        "arp_ge_sel_only": False,
        "arp_export_tex": False,
    }
    applied, skipped = {}, []
    for key, value in settings.items():
        if not hasattr(scn, key):
            skipped.append(key)
            continue
        try:
            setattr(scn, key, value)
            applied[key] = getattr(scn, key)
        except Exception as exc:  # noqa: BLE001
            skipped.append("%s (%s)" % (key, exc))
    log("ARP settings applied: %s" % applied)
    if skipped:
        log("WARNING settings not present on this ARP build: %s" % skipped)
    rep["settings_applied"] = {k: str(v) for k, v in applied.items()}
    rep["settings_skipped"] = skipped

    # Print every property the panel operator accepts, so a renamed setting cannot silently no-op.
    op_props = sorted(p.identifier for p in bpy.ops.arp.arp_export_fbx_panel.get_rna_type().properties
                      if p.identifier not in ("rna_type",))
    log("arp.arp_export_fbx_panel properties: %s" % op_props)
    rep["operator_properties"] = op_props


def measure_rig(obj, rig, tag, rep):
    """Weights and hierarchy, the two things that decide Unity Humanoid viability."""
    mass = {}
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight > 1e-6:
                n = obj.vertex_groups[g.group].name
                mass[n] = mass.get(n, 0.0) + g.weight
    weighted = sum(1 for v in obj.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    info = {"bones": len(rig.data.bones),
            "deform_bones": len([b for b in rig.data.bones if b.use_deform]),
            "vertex_groups": len(obj.vertex_groups),
            "weighted_verts": weighted,
            "verts": len(obj.data.vertices)}
    log("%s rig bones=%d deform=%d  mesh groups=%d weighted=%d/%d"
        % (tag, info["bones"], info["deform_bones"], info["vertex_groups"],
           weighted, info["verts"]))
    return info, mass


def hierarchy_report(rig, mass, tag, rep):
    """Resolve the Humanoid chain and verify it by PARENT LINKS plus weight mass.

    NAME CONVENTION. ARP's humanoid export keeps its own bone names rather than renaming to Unity's
    (`root.x`, `spine_01.x`, `arm_stretch.l`, ...). Unity's Humanoid importer auto-detects from the
    hierarchy and offers a manual mapping, so the requirement that actually matters is a clean chain with
    every slot weighted - NOT specific names. An earlier version of this check looked for `Hips`,
    `LeftUpperArm` and reported 0/21 resolved on a rig that was in fact correct, so the names below are
    ARP's, mapped to the Unity slot each one fills.

    The mass column is what caught the real defect: before this export `hand.l` was 0.00 and the wrist
    weights sat on `forearm_twist.l/r`, which would have left Unity's LeftHand slot driving nothing.
    """
    slots = {
        "Hips": "root.x",
        "Spine": "spine_01.x", "Chest": "spine_02.x", "UpperChest": "spine_03.x",
        "Neck": "neck.x", "Head": "head.x",
        "LeftShoulder": "shoulder.l",
        "LeftUpperArm": "arm_stretch.l", "LeftLowerArm": "forearm_stretch.l", "LeftHand": "hand.l",
        "RightShoulder": "shoulder.r",
        "RightUpperArm": "arm_stretch.r", "RightLowerArm": "forearm_stretch.r", "RightHand": "hand.r",
        "LeftUpperLeg": "thigh_stretch.l", "LeftLowerLeg": "leg_stretch.l",
        "LeftFoot": "foot.l", "LeftToes": "toes_01.l",
        "RightUpperLeg": "thigh_stretch.r", "RightLowerLeg": "leg_stretch.r",
        "RightFoot": "foot.r", "RightToes": "toes_01.r",
    }
    # slot -> the slot its parent should be, so the chain is verified rather than assumed
    expect_parent = {
        "Spine": "Hips", "Chest": "Spine", "UpperChest": "Chest", "Neck": "UpperChest",
        "Head": "Neck",
        "LeftShoulder": "UpperChest", "LeftUpperArm": "LeftShoulder",
        "LeftLowerArm": "LeftUpperArm", "LeftHand": "LeftLowerArm",
        "RightShoulder": "UpperChest", "RightUpperArm": "RightShoulder",
        "RightLowerArm": "RightUpperArm", "RightHand": "RightLowerArm",
        "LeftUpperLeg": "Hips", "LeftLowerLeg": "LeftUpperLeg", "LeftFoot": "LeftLowerLeg",
        "LeftToes": "LeftFoot",
        "RightUpperLeg": "Hips", "RightLowerLeg": "RightUpperLeg", "RightFoot": "RightLowerLeg",
        "RightToes": "RightFoot",
    }
    resolved, missing, unweighted, broken_parent = {}, [], [], []
    for slot, bone_name in slots.items():
        b = rig.data.bones.get(bone_name)
        if b is None:
            missing.append(slot)
            continue
        resolved[slot] = {"bone": bone_name, "parent": b.parent.name if b.parent else None,
                          "mass": round(mass.get(bone_name, 0.0), 2)}
        if mass.get(bone_name, 0.0) <= 0.0:
            unweighted.append(slot)
    for slot, want in expect_parent.items():
        got = resolved.get(slot)
        if got is None or want not in resolved:
            continue
        if got["parent"] != resolved[want]["bone"]:
            broken_parent.append("%s(%s) parent=%s, expected %s"
                                 % (slot, got["bone"], got["parent"], resolved[want]["bone"]))
    log("%s Humanoid slots resolved: %d/%d   unweighted=%d   broken-parent=%d"
        % (tag, len(resolved), len(slots), len(unweighted), len(broken_parent)))
    for slot in ("Hips", "Spine", "UpperChest", "Neck", "Head", "LeftUpperArm", "LeftLowerArm",
                 "LeftHand", "RightUpperArm", "RightLowerArm", "RightHand",
                 "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes"):
        got = resolved.get(slot)
        if got is None:
            log("%s   %-14s MISSING" % (tag, slot))
        else:
            flag = "  <-- NO WEIGHT" if got["mass"] <= 0 else ""
            log("%s   %-14s -> %-18s parent=%-18s mass=%7.2f%s"
                % (tag, slot, got["bone"], got["parent"], got["mass"], flag))
    if missing:
        log("%s MISSING slots: %s" % (tag, missing))
    if unweighted:
        log("%s UNWEIGHTED slots: %s" % (tag, unweighted))
    if broken_parent:
        log("%s BROKEN parent links: %s" % (tag, broken_parent))
    return resolved, missing, unweighted, broken_parent


def verify_export(path, rep):
    """Re-import into a clean scene - 'it exported' and 'it is usable' are different claims."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    with ui_context():
        bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not meshes or not arms:
        log("VERIFY FAILED: meshes=%d armatures=%d" % (len(meshes), len(arms)))
        return None
    mesh = max(meshes, key=lambda o: len(o.data.vertices))
    rig = arms[0]
    info, mass = measure_rig(mesh, rig, "reimport", rep)
    info["armature"] = rig.name
    info["mesh"] = mesh.name
    resolved, missing, unweighted, broken = hierarchy_report(rig, mass, "reimport", rep)
    info["humanoid_resolved"] = len(resolved)
    info["humanoid_missing"] = missing
    info["humanoid_unweighted"] = unweighted
    info["humanoid_broken_parents"] = broken
    info["uv_layers"] = [u.name for u in mesh.data.uv_layers]
    info["materials"] = [m.name if m else None for m in mesh.data.materials]
    log("reimport uv=%s mats=%s" % (info["uv_layers"], info["materials"]))
    return info


def run(opts, rep):
    ensure_addon()
    if not bpy.data.filepath:
        raise SystemExit("no .blend loaded - pass the rigged file as a launch argument")
    log("opened %s" % bpy.data.filepath)

    body = bpy.data.objects.get(opts.object)
    if body is None or body.type != "MESH":
        raise SystemExit("mesh %r not found" % opts.object)
    rig = bpy.data.objects.get(opts.rig) if opts.rig else next(
        (o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if rig is None:
        raise SystemExit("no armature found")

    before, mass_before = measure_rig(body, rig, "source", rep)
    rep["source"] = before
    hierarchy_report(rig, mass_before, "source", rep)

    # Stage 2b first: the ARP rig is built from the BAKED mesh, so it carries the UNPADDED image
    # references. Swap them before export or the model ships with ~58% black basecolor.
    image_darkness(rep, "before-pad")
    if opts.padded:
        apply_padded(opts.padded, rep)
        after_dark = image_darkness(rep, "after-pad")
        base = after_dark.get("Nurse_basecolor_2048.png")
        if base and base["black_frac"] > 0.25:
            raise SystemExit("basecolor is still %.1f%% black after padding - refusing to export"
                             % (100.0 * base["black_frac"]))
    else:
        log("WARNING --padded not given: exporting with the UNPADDED baked textures. The basecolor is "
            "~58%% black and will mip darken. Pass --padded <dir> for a shippable asset.")
        rep["padded_skipped"] = True

    # The exporter needs the armature active with its meshes selected.
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    body.hide_select = False
    body.select_set(True)
    rig.hide_select = False
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig

    set_props(opts, rep)

    out_dir = os.path.dirname(os.path.abspath(opts.output))
    os.makedirs(out_dir, exist_ok=True)

    # `arp.export` is NOT the entry point - it is a plain Operator with no properties, and calling it with
    # `filepath=` fails with "keyword filepath unrecognized". The export runs through the FileHandler panel
    # operator `arp.arp_export_fbx_panel`, which subclasses ExportHelper and forwards execute() to
    # ARP_OT_export. `quick_export=True` makes its invoke() run execute() immediately instead of opening
    # the file-select dialog (auto_rig_ge.py:11174-11177).
    #
    # `scn.arp_ge_fp` is restored into self.filepath by that same invoke(), so it is set here as well -
    # otherwise a stale path stored in the .blend silently redirects the export.
    bpy.context.scene.arp_ge_fp = os.path.abspath(opts.output)
    log("calling arp.arp_export_fbx_panel -> %s (active=%r selected=%s)"
        % (opts.output, rig.name, [o.name for o in bpy.context.selected_objects]))
    with ui_context():
        result = bpy.ops.arp.arp_export_fbx_panel(filepath=os.path.abspath(opts.output),
                                                  quick_export=True)
    log("arp.arp_export_fbx_panel returned %s" % (result,))
    rep["operator_result"] = str(result)

    if not os.path.exists(opts.output):
        rep["ok"] = False
        rep["error"] = "arp.export produced no file at %s" % opts.output
        log("FAILED: no output file")
        return
    size = os.path.getsize(opts.output)
    log("WROTE %s (%.2f MB)" % (opts.output, size / 1024 / 1024))
    rep["export"] = {"path": opts.output, "bytes": size}

    after = verify_export(opts.output, rep)
    rep["reimport"] = after
    if after:
        checks = {
            "has_mesh": after["verts"] > 0,
            "has_uv": bool(after["uv_layers"]),
            "has_weights": after["weighted_verts"] == after["verts"] and after["verts"] > 0,
            "humanoid_slots_complete": len(after["humanoid_missing"]) == 0,
            "humanoid_slots_weighted": len(after["humanoid_unweighted"]) == 0,
            "humanoid_parents_intact": len(after["humanoid_broken_parents"]) == 0,
            "hierarchy_resolves": after["deform_bones"] > 0,
        }
        for k, v in checks.items():
            log("check %-26s %s" % (k, "OK" if v else "**FAIL**"))
        rep["checks"] = checks
        rep["ok"] = all(checks.values())
    else:
        rep["ok"] = False
    log("DONE_ARPEXPORT ok=%s" % rep.get("ok"))


def main():
    opts = parse_args()
    try:
        run(opts, STATE["report"])
    except Exception:  # noqa: BLE001
        STATE["report"]["fatal"] = traceback.format_exc()
        log("FATAL\n" + STATE["report"]["fatal"])

    path = opts.report or (os.path.splitext(opts.output)[0] + ".arpexport.json")
    try:
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(STATE["report"], fh, indent=2)
        log("report: %s" % path)
    except Exception as exc:  # noqa: BLE001
        log("REPORT FAILED for %r: %s: %s" % (path, type(exc).__name__, exc))
    if not opts.keep_open:
        bpy.ops.wm.quit_blender()


main()
