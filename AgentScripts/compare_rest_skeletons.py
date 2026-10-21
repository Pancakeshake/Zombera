"""Compare our exported garment's rest skeleton against UMA's own race skeleton, bone by bone.

THE QUESTION. The garment animates correctly in Blender but breaks in UMA. That is consistent, not
contradictory, because the two systems get their bind pose from different places:

  * BLENDER derives it live from the armature's rest pose (deform = pose * rest^-1), so it is
    self-consistent by construction and never consults stored bindposes.
  * UMA REPLACES the garment's bindposes with the RACE's (UmaAlignBindPosesStage), then drives it from
    the race skeleton. That is only valid if the garment's vertices already live in the RACE's rest
    space.

So the thing to measure is the rest space itself. `UmaAlignBindPosesStage` already reported
worstPositionDeltaBefore = 1.478441 m, which is most of a character's height - far too large to be a
pose nuance. This measures it bone by bone so the offending bones are named.

Runs entirely in Blender against UMA's own exported race body, so it needs no Unity API guessing.

Run:
  blender --background --factory-startup --python AgentScripts/compare_rest_skeletons.py -- ^
      --race <HumanMale.fbx> --garment <Shirt_Shell.fbx>
"""

import argparse
import sys

import bpy


def log(message):
    print("[rest] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="compare_rest_skeletons")
    parser.add_argument("--race", required=True, help="UMA race body FBX (bind pose)")
    parser.add_argument("--garment", required=True, help="our exported garment FBX")
    parser.add_argument("--limit", type=int, default=15)
    return parser.parse_args(args)


def load_armature(path):
    """Import one FBX into an empty scene and return {bone name: world head position}."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not armatures:
        return None, None
    armature = armatures[0]
    matrix = armature.matrix_world
    heads = {}
    for bone in armature.data.bones:
        heads[bone.name] = matrix @ bone.head_local
    return armature, heads


def main():
    opts = parse_opts()

    race_arm, race = load_armature(opts.race)
    if race is None:
        raise SystemExit("no armature in %s" % opts.race)
    log("RACE    %r: %d bones, object scale %s"
        % (race_arm.name, len(race), tuple(round(v, 5) for v in race_arm.matrix_world.to_scale())))

    garment_arm, garment = load_armature(opts.garment)
    if garment is None:
        raise SystemExit("no armature in %s" % opts.garment)
    log("GARMENT %r: %d bones, object scale %s"
        % (garment_arm.name, len(garment),
           tuple(round(v, 5) for v in garment_arm.matrix_world.to_scale())))

    shared = sorted(set(race) & set(garment))
    log("shared bone names: %d (race only %d, garment only %d)"
        % (len(shared), len(set(race) - set(garment)), len(set(garment) - set(race))))
    if not shared:
        raise SystemExit("no shared bone names - cannot compare")

    deltas = []
    for name in shared:
        deltas.append(((garment[name] - race[name]).length, name))
    deltas.sort(reverse=True)

    worst = deltas[0][0]
    median = deltas[len(deltas) // 2][0]
    log("rest-position delta over shared bones: worst %.4f m, median %.4f m"
        % (worst, median))
    log("worst %d bones:" % min(opts.limit, len(deltas)))
    for distance, name in deltas[:opts.limit]:
        log("    %-28s %8.4f m   garment=(%.3f, %.3f, %.3f)  race=(%.3f, %.3f, %.3f)"
            % (name, distance,
               garment[name].x, garment[name].y, garment[name].z,
               race[name].x, race[name].y, race[name].z))

    # A pure SPACE offset moves every bone by the same vector; a POSE difference does not. The spread
    # between the worst and the best delta is what distinguishes them.
    log("smallest delta: %.4f m (%s)" % (deltas[-1][0], deltas[-1][1]))
    if worst - deltas[-1][0] < 0.05:
        log("VERDICT: near-uniform offset - the two skeletons differ by a SPACE transform, not a pose")
        mean = [0.0, 0.0, 0.0]
        for name in shared:
            d = garment[name] - race[name]
            for i in range(3):
                mean[i] += d[i]
        mean = [v / len(shared) for v in mean]
        log("  mean offset garment - race = (%.4f, %.4f, %.4f) m" % tuple(mean))
    else:
        log("VERDICT: non-uniform - at least some bones are in a different POSE, not merely a shifted space")

    # The wrapper chain is the one part we synthesise ourselves, so report it explicitly.
    for name in ("Uma_HumanMale", "Root", "Global", "Position", "Hips", "LowerBack", "LeftUpLeg"):
        if name in race or name in garment:
            log("  %-14s garment=%s race=%s"
                % (name,
                   "(%.3f, %.3f, %.3f)" % tuple(garment[name]) if name in garment else "ABSENT",
                   "(%.3f, %.3f, %.3f)" % tuple(race[name]) if name in race else "ABSENT"))


main()
