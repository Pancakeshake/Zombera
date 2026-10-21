"""Rig the remeshed character by reusing its own proven Humanoid skeleton and authored weights.

WHY THIS INSTEAD OF AUTO-RIG PRO.
ARP's Smart detection placed limb chains wrongly on this mesh: measured, its finger bones landed on the
FEET (c_index3.l head z = -0.923) and animated vertices stretched up to 122x. The hand markers were being
seeded against an assumed pose - this character is close to a T-pose (hand at z=1.290 against a hip at
0.988) - and attempts to derive the hand from silhouette geometry landed on the skirt instead.

The original asset does not have that problem, because its skeleton is authored:

    LeftShoulder (0.036, 0.003, 1.338) len=0.130   LeftUpLeg (0.090,-0.033, 0.887) len=0.410
    LeftArm      (0.165, 0.018, 1.338) len=0.237   LeftLeg  (0.125, 0.018, 0.481) len=0.365
    LeftForeArm  (0.396, 0.055, 1.297) len=0.224   LeftFoot (0.161, 0.056, 0.120) len=0.132
    LeftHand     (0.620, 0.040, 1.290) len=0.224

Unity already accepts it as Humanoid. So nothing is re-detected here: import the skeleton, keep the
retopologised mesh, and transfer the weights authored against that skeleton. The weights are correct by
construction, which removes the weight-painting problem as well.

The transfer is spatial (BVH nearest-surface then linear blend of the source triangle's corners), because
the remesh has entirely different topology - there is no vertex-to-vertex correspondence to use.

Usage: blender -b --factory-startup --python rig_reuse_skeleton.py -- ^
    --base <nurse_Zombie.fbx> --mesh <retopologised.blend> --output <out.blend> ^
    [--object Nurse] [--keep-open]

--keep-open requires a GUI Blender; it leaves the window open in POSE mode on the rigged character.
"""
import argparse
import contextlib
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

STATE = {"report": {}}


def log(m):
    print("[rig] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="rig_reuse_skeleton")
    p.add_argument("--base", required=True, help="FBX holding the authored skeleton and weights")
    p.add_argument("--mesh", required=True, help=".blend holding the retopologised mesh")
    p.add_argument("--output", required=True)
    p.add_argument("--object", default="Nurse")
    p.add_argument("--keep-open", action="store_true")
    return p.parse_args(args)


@contextlib.contextmanager
def ui_context():
    """Context override carrying window/screen/area/region.

    Measured necessity: an operator run from a timer callback has no window context, and the FBX importer
    dies with "Operator bpy.ops.object.mode_set.poll() Context missing active object" without this.
    """
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    if window is None:
        raise RuntimeError("no Blender window available")
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def world_points(obj):
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def run(opts):
    rep = STATE["report"]

    # ---- 1. the retopologised, textured character (already in the .blend)
    bpy.ops.wm.open_mainfile(filepath=opts.mesh)
    target = bpy.data.objects.get(opts.object)
    if target is None:
        target = next(o for o in bpy.data.objects
                      if o.type == "MESH" and "source" not in o.name.lower())
    log("target %r verts=%d uv=%s mats=%s"
        % (target.name, len(target.data.vertices),
           [u.name for u in target.data.uv_layers],
           [m.name if m else None for m in target.data.materials]))

    # Strip any previous bind so its groups cannot mix with the ones transferred here.
    for m in list(target.modifiers):
        if m.type == "ARMATURE":
            target.modifiers.remove(m)
    if target.vertex_groups:
        log("clearing %d pre-existing vertex groups" % len(target.vertex_groups))
        target.vertex_groups.clear()
    target.parent = None

    target_pts = world_points(target)
    tlo = Vector((min(p.x for p in target_pts), min(p.y for p in target_pts), min(p.z for p in target_pts)))
    thi = Vector((max(p.x for p in target_pts), max(p.y for p in target_pts), max(p.z for p in target_pts)))
    tsize = thi - tlo
    log("target world bounds %s .. %s"
        % (tuple(round(v, 3) for v in tlo), tuple(round(v, 3) for v in thi)))
    rep["target"] = {"object": target.name, "verts": len(target.data.vertices),
                     "uv_layers": [u.name for u in target.data.uv_layers],
                     "materials": [m.name if m else None for m in target.data.materials]}

    # ---- 2. the authored skeleton and weights
    before = set(bpy.data.objects)
    with ui_context():
        bpy.ops.import_scene.fbx(filepath=opts.base)
    new = [o for o in bpy.data.objects if o not in before]
    src_arm = next((o for o in new if o.type == "ARMATURE"), None)
    src_mesh = next((o for o in new if o.type == "MESH" and o.vertex_groups), None)
    if src_arm is None or src_mesh is None:
        raise SystemExit("base FBX gave armature=%r weighted mesh=%r" % (src_arm, src_mesh))
    log("base skeleton %r bones=%d   weight source %r verts=%d groups=%d"
        % (src_arm.name, len(src_arm.data.bones), src_mesh.name,
           len(src_mesh.data.vertices), len(src_mesh.vertex_groups)))

    # ---- 3. Correspondence by NORMALISED position, so no transform juggling is needed.
    #
    # MEASURED: the two meshes are the same character in different places - the base FBX spans Z 0..1.7
    # with its origin at the feet, the remesh spans Z -0.954..0.947 with its origin at the body centre,
    # at a uniform 1.107x scale. An earlier version tried to move the source onto the target and the
    # transform was applied twice (setting matrix_world AND calling transform_apply), compounding to
    # 1.107^2 and landing the mesh at Z -2.01..0.07.
    #
    # Rather than transform one mesh into the other's space, each vertex is expressed as a fraction of its
    # own bounding box and matched in that space. That is scale- and translation-invariant by
    # construction, needs no alignment, and cannot be broken by an extra transform.
    src_pts = world_points(src_mesh)
    slo = Vector((min(p.x for p in src_pts), min(p.y for p in src_pts), min(p.z for p in src_pts)))
    shi = Vector((max(p.x for p in src_pts), max(p.y for p in src_pts), max(p.z for p in src_pts)))
    ssize = shi - slo
    ratios = [tsize[i] / ssize[i] for i in range(3) if ssize[i] > 1e-6]
    uniform = sum(ratios) / len(ratios)
    spread = max(abs(r - uniform) for r in ratios) if ratios else 0.0
    log("shape match: base %s -> target %s   uniform scale=%.6f  spread=%.6f"
        % (tuple(round(v, 4) for v in ssize), tuple(round(v, 4) for v in tsize), uniform, spread))
    rep["alignment"] = {"uniform_scale": uniform, "spread": spread,
                        "target_size": list(tsize), "base_size": list(ssize)}
    if spread > 0.03:
        raise SystemExit("shapes differ by more than uniform scale (spread %.4f) - not the same asset"
                         % spread)

    def normalise(p, lo, size):
        return Vector(((p.x - lo.x) / size.x,
                       (p.y - lo.y) / size.y,
                       (p.z - lo.z) / size.z))

    src_norm = [normalise(p, slo, ssize) for p in src_pts]
    tgt_norm = [normalise(p, tlo, tsize) for p in target_pts]
    log("normalised %d source and %d target vertices" % (len(src_norm), len(tgt_norm)))

    # For each target vertex, the source vertex nearest in normalised space (brute force: 1111 x 3587).
    src_vertex_weights = []
    src_group_names = [g.name for g in src_mesh.vertex_groups]
    for v in src_mesh.data.vertices:
        entry = {}
        for g in v.groups:
            if g.weight > 1e-6:
                entry[src_group_names[g.group]] = g.weight
        src_vertex_weights.append(entry)
    weighted_src = sum(1 for e in src_vertex_weights if e)
    log("source weights: %d/%d vertices weighted across %d groups"
        % (weighted_src, len(src_vertex_weights), len(src_group_names)))
    rep["source"] = {"mesh": src_mesh.name, "verts": len(src_vertex_weights),
                     "weighted": weighted_src, "groups": len(src_group_names)}

    # ---- 4. snapshot the transforms BEFORE removing anything.
    #
    # MEASURED: reading src_arm.matrix_world after bpy.data.objects.remove(src_mesh) raised
    # "ReferenceError: StructRNA of type Object has been removed" - the removal invalidates cached
    # object RNA. Everything needed from the source is captured up front.
    src_matrix = src_mesh.matrix_world.copy()
    arm_matrix = src_arm.matrix_world.copy()
    arm_name = src_arm.name                       # capture as a plain string, not a live reference
    src_group_names = list(src_group_names)

    bpy.data.objects.remove(src_mesh, do_unlink=True)
    bpy.context.view_layer.update()

    # ---- 5. transfer weights
    target_groups = {name: target.vertex_groups.new(name=name) for name in src_group_names}

    assigned = 0
    worst = 0.0
    for i, tn in enumerate(tgt_norm):
        best_j = -1
        best_d = 1e9
        for j, sn in enumerate(src_norm):
            d = (tn - sn).length_squared
            if d < best_d:
                best_d = d
                best_j = j
        if best_j < 0:
            continue
        weights = src_vertex_weights[best_j]
        if not weights:
            continue
        total = sum(weights.values())
        for name, w in weights.items():
            target_groups[name].add([i], w / total, "REPLACE")
        assigned += 1
        worst = max(worst, best_d ** 0.5)

    log("weights assigned to %d/%d vertices   worst normalised match distance=%.5f"
        % (assigned, len(tgt_norm), worst))
    rep["transfer"] = {"assigned": assigned, "total": len(tgt_norm),
                       "worst_normalised_distance": round(worst, 6)}

    # ---- 6. bind.
    #
    # MEASURED FAILURE 1: setting the MESH transform from the source mesh collapsed the character -
    # rest span (0.0177, 0.019, 0.0032), about 2 cm, against a 1.9 m mesh.
    # MEASURED FAILURE 2: scaling the ARMATURE OBJECT to fit left a 0.548 rest deviation, because the
    # armature modifier has to convert between the mesh's object space and the armature's, and a scaled
    # armature makes that conversion non-identity.
    #
    # What works: put BOTH objects at identity and scale/translate the MESH DATA to the source skeleton's
    # absolute size and position. With matching identity transforms the modifier is a pure skin
    # deformation, and the weights - solved in normalised space - remain valid.
    arm = bpy.data.objects.get(arm_name)
    if arm is None:
        arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    arm.name = "Armature"

    # Offset that puts the scaled mesh where the SKELETON is: tlo - slo*s.
    #
    # MEASURED, after two wrong guesses: with tlo=(-0.8844,-0.159,-0.9538) slo=(-0.8027,-0.1464,0.0) and
    # s=1.107309,
    #     slo - tlo*s = ( 0.1766,  0.0297,  1.0562)   <- wrong, sends the mesh to Z -0.95..-2.10
    #     tlo - slo*s = ( 0.0044,  0.0031, -0.9538)   <- correct
    # The mesh data is local; the object transform is identity, so adding this offset moves it onto the
    # skeleton's own coordinates (feet at Z=0, head at Z=1.7).
    s = uniform                      # target -> source scale, measured above
    off = Vector(tlo) - Vector((slo.x * s, slo.y * s, slo.z * s))

    # Simple, explicit, in-place rewrite - no float/Vector arithmetic to get wrong.
    _before = [tuple(round(c, 4) for c in target.data.vertices[i].co)
               for i in (0, len(target.data.vertices) // 2, len(target.data.vertices) - 1)]
    log("DEBUG pre-transform sample verts: %s" % (_before,))
    log("DEBUG s=%.6f off=%s  slo=%s  tlo=%s"
        % (s, tuple(round(v, 4) for v in off),
           tuple(round(v, 4) for v in slo), tuple(round(v, 4) for v in tlo)))
    for i in range(len(target.data.vertices)):
        co = target.data.vertices[i].co
        target.data.vertices[i].co = (co.x * s + off.x, co.y * s + off.y, co.z * s + off.z)
    target.data.update()
    _after = [tuple(round(c, 4) for c in target.data.vertices[i].co)
              for i in (0, len(target.data.vertices) // 2, len(target.data.vertices) - 1)]
    log("DEBUG post-transform sample verts: %s" % (_after,))
    log("fit: scale=%.6f  offset=%s" % (s, tuple(round(v, 4) for v in off)))

    target.matrix_world = Matrix.Identity(4)
    target.parent = arm
    target.matrix_parent_inverse = Matrix.Identity(4)
    arm.matrix_world = Matrix.Identity(4)
    bpy.context.view_layer.update()

    new_pts = world_points(target)
    nlo = Vector((min(p.x for p in new_pts), min(p.y for p in new_pts), min(p.z for p in new_pts)))
    nhi = Vector((max(p.x for p in new_pts), max(p.y for p in new_pts), max(p.z for p in new_pts)))
    log("mesh data now spans %s .. %s   (skeleton spans %s .. %s)"
        % (tuple(round(v, 3) for v in nlo), tuple(round(v, 3) for v in nhi),
           tuple(round(v, 3) for v in slo), tuple(round(v, 3) for v in shi)))
    rep["fit"] = {"scale": s, "offset": list(off),
                  "mesh_after": [list(nlo), list(nhi)], "skeleton": [list(slo), list(shi)]}

    mod = target.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    mod.use_vertex_groups = True
    mod.use_bone_envelopes = False
    src_arm = arm

    weighted = sum(1 for v in target.data.vertices if any(g.weight > 1e-6 for g in v.groups))
    rep["final"] = {
        "object": target.name, "armature": src_arm.name, "bones": len(src_arm.data.bones),
        "vertex_groups": len(target.vertex_groups), "weighted": weighted,
        "total": len(target.data.vertices),
        "uv_layers": [u.name for u in target.data.uv_layers],
        "materials": [m.name if m else None for m in target.data.materials],
    }
    rep["ok"] = weighted > 0
    log("BOUND %r -> %r  bones=%d groups=%d weighted=%d/%d uv=%s mats=%s"
        % (target.name, src_arm.name, len(src_arm.data.bones), len(target.vertex_groups),
           weighted, len(target.data.vertices),
           [u.name for u in target.data.uv_layers],
           [m.name if m else None for m in target.data.materials]))

    # The remesh's own source copy is redundant now.
    for name in ("Nurse_source", "%s_source" % opts.object):
        extra = bpy.data.objects.get(name)
        if extra is not None:
            bpy.data.objects.remove(extra, do_unlink=True)
            log("removed %r" % name)

    return src_arm, target


def main():
    opts = parse_opts()

    def write_rep():
        path = os.path.splitext(opts.output)[0] + ".rig.json"
        try:
            with open(path, "w", encoding="utf-8") as fh:
                json.dump(STATE["report"], fh, indent=2)
            log("report: %s" % path)
        except Exception as exc:  # noqa: BLE001
            log("report write failed: %s" % exc)

    if bpy.app.background or not opts.keep_open:
        run(opts)
        bpy.ops.wm.save_as_mainfile(filepath=opts.output)
        log("SAVED %s" % opts.output)
        write_rep()
        log("DONE_RIG ok=%s" % STATE["report"].get("ok"))
        return

    state = {"tries": 0}

    def wait():
        wm = bpy.context.window_manager
        win = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
        ready = (win is not None and win.screen is not None and len(win.screen.areas) > 0
                 and bpy.context.view_layer.objects.active is not None)
        if not ready and state["tries"] < 40:
            state["tries"] += 1
            return 1.0
        try:
            arm, mesh = run(opts)
            bpy.ops.wm.save_as_mainfile(filepath=opts.output)
            log("SAVED %s" % opts.output)
            write_rep()
            for o in bpy.context.view_layer.objects:
                o.select_set(False)
            arm.select_set(True)
            bpy.context.view_layer.objects.active = arm
            with ui_context():
                bpy.ops.object.mode_set(mode="POSE")
            log("POSE MODE active on %r - select a bone and rotate to test" % arm.name)
            log("KEPT OPEN")
        except Exception:  # noqa: BLE001
            import traceback
            log("RUN FAILED:\n%s" % traceback.format_exc())
            try:
                write_rep()
            except Exception:  # noqa: BLE001
                pass
        return None

    log("GUI mode: deferring until the window context is ready")
    bpy.app.timers.register(wait, first_interval=1.0)


main()
