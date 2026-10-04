"""Compare the bone-name sets of the source UMA body, the generated avatar, and our
authored working rig -- to settle whether the rig we author garments against is the
rig the game actually builds at runtime.

Read-only with respect to the working file: uma_work.blend is opened but never saved.

Run headless:
    blender.exe --background --python scripts/blender/CompareRigs.py
"""

import json
import os

import bpy

OUT_DIR = r"A:\Zombera\artifacts\uma-export"
WORK_BLEND = os.path.join(OUT_DIR, "uma_work.blend")

SOURCES = [
    ("generated_male", os.path.join(OUT_DIR, "HumanMale.fbx")),
    ("generated_female", os.path.join(OUT_DIR, "HumanFemale.fbx")),
    ("source_male", os.path.join(OUT_DIR, "source", "Male_Unified_binary.fbx")),
    ("source_female", os.path.join(OUT_DIR, "source", "Female_Unified_binary.fbx")),
]

IMPORT_OPTIONS = {"automatic_bone_orientation": True}


def snapshot():
    """Armature bone names plus every object name in the current scene."""
    armatures = {}
    for obj in bpy.data.objects:
        if obj.type == "ARMATURE":
            armatures[obj.name] = {
                "bones": [b.name for b in obj.data.bones],
                "deform": [b.name for b in obj.data.bones if b.use_deform],
            }
    return {
        "armatures": armatures,
        "objects": sorted(o.name for o in bpy.data.objects),
        "actions": sorted(a.name for a in bpy.data.actions),
    }


def import_fbx(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path, **IMPORT_OPTIONS)
    return snapshot()


def primary_bones(entry):
    """The largest armature's bone names -- the body rig, not a stray prop rig."""
    arms = entry.get("armatures", {})
    if not arms:
        return None, []
    name = max(arms, key=lambda k: len(arms[k]["bones"]))
    return name, arms[name]["bones"]


report = {}

# --- 1. Our authored working rig -------------------------------------------------
try:
    bpy.ops.wm.open_mainfile(filepath=WORK_BLEND)
    report["work"] = snapshot()
    report["work"]["path"] = WORK_BLEND
except Exception as exc:  # noqa: BLE001 - report, never raise, so one failure is visible
    report["work"] = {"error": repr(exc), "path": WORK_BLEND}

# --- 2. Every FBX ----------------------------------------------------------------
for label, path in SOURCES:
    if not os.path.exists(path):
        report[label] = {"error": "missing", "path": path}
        continue
    try:
        report[label] = import_fbx(path)
        report[label]["path"] = path
    except Exception as exc:  # noqa: BLE001
        report[label] = {"error": repr(exc), "path": path}

# --- 3. Diffs against our work rig ------------------------------------------------
work_arm, work_bones = primary_bones(report["work"])
work_set = set(work_bones)
report["_work_armature"] = work_arm

lines = []
lines.append("BONE-NAME COMPARISON")
lines.append("=" * 72)
lines.append("")
for label in ["work"] + [s[0] for s in SOURCES]:
    entry = report.get(label, {})
    if "error" in entry:
        lines.append("%-18s ERROR %s" % (label, entry["error"]))
        continue
    arm, bones = primary_bones(entry)
    lines.append(
        "%-18s armature=%-16s bones=%-4d objects=%-4d actions=%d"
        % (label, arm, len(bones), len(entry["objects"]), len(entry["actions"]))
    )
lines.append("")
lines.append("Our authored rig: armature=%r  bones=%d" % (work_arm, len(work_bones)))
lines.append("")

for label, _ in SOURCES:
    entry = report.get(label, {})
    if "error" in entry or not entry.get("armatures"):
        lines.append("--- %s: no armature (%s)" % (label, entry.get("error", "none")))
        lines.append("")
        continue
    arm, bones = primary_bones(entry)
    other = set(bones)
    missing = sorted(work_set - other)   # in OUR rig, not in theirs
    extra = sorted(other - work_set)     # in THEIRS, not in ours
    lines.append("--- %s (armature %s) ---" % (label, arm))
    lines.append("  bones in ours only : %d" % len(missing))
    if missing:
        lines.append("    " + ", ".join(missing[:60]))
        if len(missing) > 60:
            lines.append("    ... and %d more" % (len(missing) - 60))
    lines.append("  bones in theirs only: %d" % len(extra))
    if extra:
        lines.append("    " + ", ".join(extra[:60]))
        if len(extra) > 60:
            lines.append("    ... and %d more" % (len(extra) - 60))
    lines.append("  shared             : %d" % len(work_set & other))
    lines.append("")

text = "\n".join(lines)

with open(os.path.join(OUT_DIR, "bone-compare.txt"), "w", encoding="utf-8") as fh:
    fh.write(text)
with open(os.path.join(OUT_DIR, "bone-compare.json"), "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=1)

print(text)
print("WROTE bone-compare.txt / bone-compare.json")
