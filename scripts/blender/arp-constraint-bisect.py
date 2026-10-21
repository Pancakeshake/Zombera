"""Find the MINIMAL set of constraints responsible for the 0.15 m rest offset.

Established so far: with every constraint muted the rest deviation is 0.000000, so the skeleton is
sound and the offset is entirely in the constraint layer. Guessing which constraint is wrong has already
produced one refuted hypothesis (a scale artifact - refuted: the rest_length/length ratio stays exactly
2.0 at every object scale, because both quantities scale together).

So measure it instead. For each constraint on a deform bone, mute ONLY that constraint, evaluate, and
record the rest deviation. A constraint whose removal drops the deviation is causal; one that changes
nothing is a bystander. Then mute cumulatively in order of effect to confirm a minimal repair set.

The full rig has 262 constraints, so this evaluates ~262 times - a few minutes, and it is the only way
to get from "some constraint is wrong" to "these constraints are wrong" without guesswork.

Usage: blender --background --factory-startup --python arp-constraint-bisect.py -- <blend> <mesh> <rig>
"""
import json
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]
OUT = args[3] if len(args) > 3 else None

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]

rest = [obj.matrix_world @ v.co for v in obj.data.vertices]


def deviation():
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        pts = [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()
    return max((a - b).length for a, b in zip(rest, pts))


def set_all_muted(state):
    for pb in rig.pose.bones:
        for c in pb.constraints:
            c.mute = state
    bpy.context.view_layer.update()


# Collect every constraint that sits on the deform chain (the bone itself, or a parent of one).
deform = {b.name for b in rig.data.bones if b.use_deform}
entries = []
for pb in rig.pose.bones:
    for ci, c in enumerate(pb.constraints):
        entries.append((pb.name, ci, c.type, c.name))
print("CB total constraints = %d, on deform bones = %d"
      % (len(entries), sum(1 for e in entries if e[0] in deform)))

set_all_muted(False)
baseline = deviation()
print("CB baseline rest_dev = %.6f" % baseline)

set_all_muted(True)
zero = deviation()
print("CB all-muted rest_dev = %.6f" % zero)

# --- single-constraint removal, from the all-muted state: UNMUTE one and see if the offset returns.
# Starting from muted and enabling one at a time isolates a constraint's own contribution cleanly.
set_all_muted(True)
causal = []
for bone, ci, ctype, cname in entries:
    pb = rig.pose.bones[bone]
    c = pb.constraints[ci]
    c.mute = False
    d = deviation()
    c.mute = True
    contribution = d - zero
    if contribution > 1e-5:
        causal.append({"bone": bone, "index": ci, "type": ctype, "name": cname,
                       "dev_when_enabled": round(d, 6),
                       "contribution": round(contribution, 6),
                       "on_deform_bone": bone in deform})
        print("CB CAUSAL %-20s [%d] %-16s dev=%.6f  (+%.6f)%s"
              % (bone, ci, ctype, d, contribution, "  DEFORM" if bone in deform else ""))

causal.sort(key=lambda e: -e["contribution"])
print("CB causal constraints = %d" % len(causal))
for e in causal[:15]:
    print("CB top %-20s %-16s contribution=%.6f deform=%s"
          % (e["bone"], e["type"], e["contribution"], e["on_deform_bone"]))

# --- cumulative: unmute ONLY the causal ones and measure the resulting offset
set_all_muted(True)
for e in causal:
    rig.pose.bones[e["bone"]].constraints[e["index"]].mute = False
d_causal = deviation()
print("CB with ONLY the %d causal constraints enabled: rest_dev = %.6f" % (len(causal), d_causal))

if OUT:
    payload = {"baseline": baseline, "all_muted": zero, "causal": causal,
               "dev_with_only_causal_enabled": d_causal,
               "total_constraints": len(entries),
               "constraints_on_deform_bones": sum(1 for e in entries if e[0] in deform)}
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=2)
    print("CB report: %s" % OUT)

print("DONE_CB")
