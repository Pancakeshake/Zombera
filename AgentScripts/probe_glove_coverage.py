"""DOES THE PLACED GLOVE COVER EACH OF THE BODY'S FINGERS - and is the thumb bare?

Why this exists: "the left glove is a right glove" has been decided by eye off renders three times, and twice the
decision was wrong because the picture was of the other hand or the glove was rolled ~180 deg. A wrong-hand glove has
an objective signature that no camera angle can hide: the glove's thumb tube lands where the body has no digit, so
the body's THUMB comes out bare while the glove bulges past the pinky. So measure the distance from each finger bone
to the nearest glove vertex, per hand, and report it per finger.

    blender -b clothes-fit/build159/steps/03-assemble/assembled.blend \
        --python AgentScripts/probe_glove_coverage.py -- --stage clothes-fit/build159/placer-preview/stages/*-placer.json

Reads: the stage JSON (world-space points of the placed garment) and the rig in the blend it is opened with.
Prints one line per hand per finger: `covered` (median gap), `worst`, and the fraction of the bone that is bare.

A finger is `BARE` when more than half of its sampled length has no cloth within BARE_MM.
"""
import argparse
import glob
import json
import os
import sys

import bpy
from mathutils import Vector

BARE_MM = 25.0          # a glove sits a few mm off the skin; 25 mm means no cloth there
STEP_MM = 5.0           # sampling along each finger bone, fine enough to catch a fingertip

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument("--stage", default="", help="placer stage JSON (default: newest build's placer dump)")
parser.add_argument("--rig", default="", help="armature object name (default: the one with finger bones)")
parser.add_argument("--body", default="UMA_Human_Male")
opt = parser.parse_args(argv)

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if not opt.stage:
    candidates = sorted(glob.glob(os.path.join(
        ROOT, "clothes-fit", "build*", "placer-preview", "stages", "*-placer.json")))
    if not candidates:
        raise SystemExit("no placer dump - run AgentScripts/preview_glove_placer.py first")
    opt.stage = candidates[-1]
stage = opt.stage if os.path.isabs(opt.stage) else os.path.join(ROOT, opt.stage)
points = [Vector(p) for p in json.load(open(stage, encoding="utf-8"))["points"]]

rigs = [o for o in bpy.data.objects if o.type == "ARMATURE"]
if opt.rig:
    rigs = [o for o in rigs if o.name == opt.rig]
if not rigs:
    raise SystemExit("no armature in this blend")


def chains_of(rig, side):
    """The five finger chains, by the rig's own bone names (the fit uses the same ones to lengthen fingers)."""
    chains = []
    for index in range(1, 6):
        names = ["%sHandFinger%02d_%02d" % (side, index, j) for j in (1, 2, 3)]
        pbs = [rig.pose.bones.get(n) for n in names]
        if any(pb is None for pb in pbs):
            continue
        path = [rig.matrix_world @ pb.head for pb in pbs] + [rig.matrix_world @ pbs[-1].tail]
        chains.append({"name": "%s%02d" % (side[0], index), "path": path})
    return chains


def samples(path, step):
    """Points along a bone polyline every `step` metres, plus both ends."""
    out = [path[0]]
    for a, b in zip(path[:-1], path[1:]):
        count = max(1, int((b - a).length / step))
        for k in range(1, count + 1):
            out.append(a + (b - a) * (k / float(count)))
    return out


def nearest(p, verts):
    return min((p - v).length for v in verts)


best = None
for rig in rigs:
    if chains_of(rig, "Left") and chains_of(rig, "Right"):
        best = rig
        break
if best is None:
    raise SystemExit("no rig carries %sHandFingerNN_NN bones" % ("Left/Right"))
rig = best
print("RIG %s" % rig.name)

# A HAND IS NOT A SIGN OF X: the body's LeftHand is at x = +0.546 on this rig (measured), so split by BONE, not by
# the garment's x. Each side's cloth is every vertex nearer that hand's middle-finger base than the other's.
hands = {}
for side in ("Left", "Right"):
    chains = chains_of(rig, side)
    hands[side] = {"chains": chains, "anchor": chains[2]["path"][0] if len(chains) > 2 else chains[0]["path"][0]}
for side in ("Left", "Right"):
    other = "Right" if side == "Left" else "Left"
    mine = [p for p in points
            if (p - hands[side]["anchor"]).length <= (p - hands[other]["anchor"]).length]
    hands[side]["verts"] = mine
    print("HAND %-5s cloth verts %d  (anchor x %+.3f)" % (side, len(mine), hands[side]["anchor"].x))

worst_overall = []
for side in ("Left", "Right"):
    for chain in hands[side]["chains"]:
        path = chain["path"]
        gaps = [nearest(p, hands[side]["verts"]) for p in samples(path, STEP_MM / 1000.0)]
        bare = sum(1 for g in gaps if g * 1000.0 > BARE_MM) / float(len(gaps))
        gaps_sorted = sorted(gaps)
        median = gaps_sorted[len(gaps_sorted) // 2] * 1000.0
        print("COVER %-5s %-3s median %5.1f mm  worst %5.1f mm  bare %3.0f%%  %s"
              % (side, chain["name"], median, gaps_sorted[-1] * 1000.0, bare * 100.0,
                 "BARE" if bare > 0.5 else "covered"))
        worst_overall.append((median, side, chain["name"], bare))

print("VERDICT %s" % ("; ".join("%s %s median %.1f mm bare %.0f%%" % (s, n, m, b * 100.0)
                                for m, s, n, b in sorted(worst_overall, reverse=True)[:4])))
