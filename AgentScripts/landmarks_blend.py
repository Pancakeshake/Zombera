"""Save a working .blend with the garment landmarks AND the body landmarks as movable empties.

Open `clothes-fit/markers/landmarks.blend`, 3D Viewport, Object Mode. Every marker is an EMPTY, `show_in_front`
so it is visible through cloth and body, and each one carries a `pair` custom property naming its counterpart:

    S_shoulder_L  <->  B_shoulder_L        (garment -> body)
    S_elbow_R     <->  B_elbow_R
    S_neck        <->  B_neck

Move any of them; nothing is parented, so an edit is a pure translation. The pairs are what a placement pass
would read, so when they are where you want them the correspondences are already in the file.

    blender -b clothes-fit/build75.blend --python AgentScripts/landmarks_blend.py
"""
import os

import bpy
from mathutils import Vector

OUT = r"A:\Zombera\clothes-fit\markers\landmarks.blend"
GARMENT = "Swat Armour_M"
RIG = "Hips"
BODY = "UMA_Human_Male"

HEM_BAND = 0.030
CUFF_BAND = 0.035
CUFF_OUTBOARD = 0.30
SHOULDER_INBOARD = 0.15
SHOULDER_OUTBOARD = 0.32
SHOULDER_DEPTH = 0.12
NECK_CENTRE = 0.10
NEIGHBOURHOOD = 0.045
UPPER_BACK = 0.68
LOWER_BACK = 0.36
ARM_STATIONS = (("upper_arm", 0.32), ("elbow", 0.50), ("forearm", 0.70))

DISPLAY = 0.035
COLOURS = {"opening": (1.0, 0.25, 0.55, 1.0), "torso": (0.25, 1.0, 0.35, 1.0), "arm": (1.0, 0.80, 0.20, 1.0),
           "body": (0.25, 0.70, 1.0, 1.0)}

report = []


def say(msg=""):
    report.append(msg)
    print(msg, flush=True)


def world_points(obj, rig):
    """EVALUATED points, mapped to world through the RIG, not the object.

    The fitted garment's raw mesh is in a 100x space: its parent inverse carries a scale of 100 and the armature
    modifier leaves the deformed vertices in the armature's own space. Measured on build 75, `obj.matrix_world @
    v.co` puts the bbox at x 5.2..75.7 m, while `rig.matrix_world @ v.co` puts it at x -0.68..0.65, z 1.07..1.79 -
    which is the body. Anything measured on a fitted garment has to be read this way.
    """
    bpy.context.view_layer.update()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    matrix = rig.matrix_world.copy()
    points = [matrix @ v.co for v in mesh.vertices]
    evaluated.to_mesh_clear()
    return points


def group(points, target, reach=NEIGHBOURHOOD):
    near = [p for p in points if (p - target).length <= reach]
    if not near:
        return target
    centre = Vector((0.0, 0.0, 0.0))
    for p in near:
        centre += p
    return centre / len(near)


def garment_markers(obj, rig):
    points = world_points(obj, rig)
    low = min(p.z for p in points)
    high = max(p.z for p in points)
    left = max(p.x for p in points)
    right = min(p.x for p in points)
    middle = (left + right) / 2.0
    depth = (min(p.y for p in points) + max(p.y for p in points)) / 2.0
    height = high - low
    out = {}

    hem = [p for p in points if p.z <= low + HEM_BAND]
    out["hem"] = ("opening", sum(hem, Vector()) / len(hem))

    near_neck = [p for p in points if abs(p.x - middle) <= NECK_CENTRE]
    out["neck"] = ("opening", group(points, max(near_neck, key=lambda p: p.z)))

    for label, fraction in (("upper_back", UPPER_BACK), ("lower_back", LOWER_BACK)):
        target_z = low + height * fraction
        band = [p for p in points if abs(p.z - target_z) <= 0.035] or \
               [p for p in points if abs(p.z - target_z) <= 0.08]
        out[label] = ("torso", group(points, max(band, key=lambda p: p.y)))

    for side, sign in (("L", +1.0), ("R", -1.0)):
        outboard = [p for p in points if (p.x - middle) * sign >= CUFF_OUTBOARD]
        tip = min(outboard, key=lambda p: p.z)
        cuff = [p for p in outboard if (p - tip).length <= CUFF_BAND]
        out["wrist_" + side] = ("opening", sum(cuff, Vector()) / len(cuff))

        crest = [p for p in points
                 if SHOULDER_INBOARD <= (p.x - middle) * sign <= SHOULDER_OUTBOARD
                 and abs(p.y - depth) <= SHOULDER_DEPTH]
        if not crest:
            crest = [p for p in points if (p.x - middle) * sign >= SHOULDER_INBOARD]
        shoulder = group(points, max(crest, key=lambda p: p.z))
        out["shoulder_" + side] = ("arm", shoulder)

        chord = out["wrist_" + side][1] - shoulder
        for label, fraction in ARM_STATIONS:
            anchor = shoulder + chord * fraction
            band = [p for p in points
                    if abs(p.z - anchor.z) <= 0.030 and (p.x - middle) * sign >= SHOULDER_INBOARD]
            outer = max(band, key=lambda p: (p.x - middle) * sign) if band else anchor
            out["%s_%s" % (label, side)] = ("arm", group(points, outer))
    return out


def body_markers(rig):
    bones = rig.data.bones
    matrix = rig.matrix_world

    def head(name):
        return matrix @ bones[name].head_local

    def tail(name):
        return matrix @ bones[name].tail_local

    out = {
        "neck": head("Neck"),
        "upper_back": head("Spine1"),
        "lower_back": head("LowerBack"),
        # NO 'Hips' BONE in this rig (153 bones, and the object called Hips is the armature). The hem landmark is
        # the midpoint of the two hip joints, which is the pelvis level a waistband or a hem hangs from.
        "hem": (head("LeftUpLeg") + head("RightUpLeg")) * 0.5,
    }
    for side in ("L", "R"):
        shoulder = head("LeftArm" if side == "L" else "RightArm")
        elbow = head("LeftForeArm" if side == "L" else "RightForeArm")
        wrist = head("LeftHand" if side == "L" else "RightHand")
        out["shoulder_" + side] = shoulder
        out["elbow_" + side] = elbow
        out["wrist_" + side] = wrist
        out["upper_arm_" + side] = shoulder + (elbow - shoulder) * 0.5
        out["forearm_" + side] = elbow + (wrist - elbow) * 0.5
    return out


def add_empty(name, point, colour, pair):
    empty = bpy.data.objects.new(name, None)
    empty.empty_display_type = "SPHERE"
    empty.empty_display_size = DISPLAY
    empty.show_in_front = True
    empty.location = point
    empty.color = colour
    empty["pair"] = pair
    empty["source"] = "garment" if name.startswith("S_") else "body"
    collection.objects.link(empty)
    return empty


scene = bpy.context.scene
garment = bpy.data.objects.get(GARMENT)
rig = bpy.data.objects.get(RIG)
if garment is None or rig is None:
    raise SystemExit("need %r and %r in %s" % (GARMENT, RIG, bpy.data.filepath))

collection = bpy.data.collections.new("Landmarks")
scene.collection.children.link(collection)

say("=" * 90)
say("LANDMARKS BLEND")
say("=" * 90)
say("garment : %s  (%d verts)" % (garment.name, len(garment.data.vertices)))
say("rig     : %s  (%d bones)" % (rig.name, len(rig.data.bones)))

for name, (kind, point) in sorted(garment_markers(garment, rig).items()):
    pair = "B_" + name
    add_empty("S_" + name, point, COLOURS[kind], pair)
    say("  S_%-14s (%.4f, %.4f, %.4f)  -> %s" % (name, point.x, point.y, point.z, pair))

for name, point in sorted(body_markers(rig).items()):
    pair = "S_" + name
    add_empty("B_" + name, point, COLOURS["body"], pair)
    say("  B_%-14s (%.4f, %.4f, %.4f)  -> %s" % (name, point.x, point.y, point.z, pair))

# a text block, so the file explains itself without this script
text = bpy.data.texts.new("README_landmarks")
text.write(
    "LANDMARKS - garment (S_) and body (B_) correspondences\n"
    "=======================================================\n"
    "\n"
    "Every marker is an Empty, shown in front, so it is visible through the cloth and the body.\n"
    "Nothing is parented: moving one is a pure translation. Each carries a 'pair' custom property\n"
    "naming its counterpart, e.g. S_elbow_L <-> B_elbow_L.\n"
    "\n"
    "S_ markers sit on the fitted armour (%s) and were placed by geometric rules:\n"
    "  neck        highest point within 0.10 m of the centre line\n"
    "  hem         centroid of the lowest 3 cm\n"
    "  wrist       lowest point outboard of |x| 0.30, 3.5 cm neighbourhood\n"
    "  shoulder    highest point with |x| 0.15..0.32, within 0.12 m of mid-depth\n"
    "  arm x3      the sleeve's OUTER face at 32/50/70%% of shoulder->wrist\n"
    "  upper/lower back  back-most vertex at 68%% / 36%% of the garment height\n"
    "\n"
    "B_ markers sit on the rig's bones:\n"
    "  neck = Neck head, upper_back = Spine1 head, lower_back = LowerBack head, hem = Hips head\n"
    "  shoulder = LeftArm/RightArm head, elbow = LeftForeArm/RightForeArm head, wrist = LeftHand/RightHand head\n"
    "  upper_arm / forearm are the midpoints of those two bones\n"
    "\n"
    "Move any marker that is not where you want it. The pairs are what a placement pass would read.\n"
    % GARMENT)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("")
say("SAVED %s" % OUT)

with open(os.path.join(os.path.dirname(OUT), "landmarks.txt"), "w", encoding="utf-8") as handle:
    handle.write("\n".join(report) + "\n")
print("DONE", flush=True)
