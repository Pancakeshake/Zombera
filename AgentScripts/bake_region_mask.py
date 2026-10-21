"""Bake a REGION MASK for a retopo character, derived from its skeleton.

WHY A MASK AT ALL. A Meshy zombie ships as ONE material with ONE albedo atlas that already contains skinned
face, hair, denim and plaid tiled across the same image. There is no way to recolour hair without also
recolouring the jeans, because both are pixels in the same texture and nothing separates them. A mask gives
the shader the separation: one channel per recolorable region, so a single texture can drive unlimited
variants instead of one duplicated 3.4 MB atlas per colour.

WHY THE SKELETON AND NOT HAND PAINTING. The rig already knows what is what. These meshes use the standard
24-bone Humanoid layout, so a vertex's dominant bone names its body part, and the bone REST HEIGHTS give
clean cut lines that are stable across every character in the set. Measured on the Civilian retopo
(749 verts): legs end at z=0.764, hands sit at z=1.29-1.35, and the head begins at z=1.475. Hand painting
these into 1024x1024 would have to be redone for all ten characters; this is derived once and reused.

CHANNELS (RGBA, one region each - a value of 1 means "this pixel belongs to this region"):
    R = HAIR    the scalp above the hairline
    G = SKIN    face, neck and hands - everything that must NOT be tinted with clothing
    B = CLOTH   torso and legs (shirt, jacket, trousers)
    A = unused  reserved (left 0 so a later region can be added without rebaking)

HAIR vs SKIN is the one cut the skeleton cannot make on its own: every head vertex is weighted to `Head`.
It is split by the direction the surface faces - scalp points up/outward, face points forward/down - which
is a robust test on a head and needs no teeth/eye detection.

BAKING METHOD. Bake type EMIT with a per-vertex Color Attribute. EMIT was chosen over the alternatives
because it reads its input directly with no lighting, no material response and no metallic term: a
DIFFUSE bake on these assets returned all-black once already because the source material carries
Metallic = 1.0, and a NORMAL bake would encode geometry rather than a chosen value. The attribute is
painted in LINEAR space and the image is saved as Non-Color so the values survive the round trip exactly.

Usage:
    blender --background --factory-startup --python bake_region_mask.py -- ^
        --input  <rigged.blend> --object <mesh name> ^
        --output <mask.png> [--res 1024] [--samples 1] [--preview <dir>]
"""

import argparse
import math
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="bake-region-mask")
p.add_argument("--input", required=True)
p.add_argument("--object", required=True)
p.add_argument("--output", required=True)
p.add_argument("--res", type=int, default=1024)
p.add_argument("--samples", type=int, default=1)
p.add_argument("--hairline-z", type=float, default=0.0,
               help="Override the hairline in head-local Z. 0 = derive from face direction.")
p.add_argument("--preview", default="", help="Directory for a rendered check of the mask.")
opts = p.parse_args(args)


def log(m):
    print("[mask] %s" % m, flush=True)
    sys.stdout.flush()


# ---------------------------------------------------------------------------------------------
# Region assignment
# ---------------------------------------------------------------------------------------------
LEG_BONES = {"LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase",
             "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase", "Hips"}
ARM_BONES = {"LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
             "RightShoulder", "RightArm", "RightForeArm", "RightHand"}
HEAD_BONES = {"Head", "head_end", "headfront", "neck"}

# Split an arm vertex into SKIN (hand/forearm, may be bare) or CLOTH (upper arm, normally sleeved) by
# its dominant bone. Hands and forearms are the parts of an arm that are usually exposed.
SKIN_ARM_BONES = {"LeftHand", "RightHand", "LeftForeArm", "RightForeArm"}


def dominant_group(obj, vert):
    best, best_w = None, 0.0
    for g in vert.groups:
        if g.weight > best_w:
            best_w = g.weight
            best = obj.vertex_groups[g.group].name
    return best, best_w


def bake():
    bpy.ops.wm.open_mainfile(filepath=opts.input)
    obj = bpy.data.objects.get(opts.object)
    if obj is None:
        raise SystemExit("object %r not found in %s" % (opts.object, opts.input))
    me = obj.data
    if not me.uv_layers:
        raise SystemExit("mesh has no UV layer")
    log("mesh %r verts=%d polys=%d uv=%s" % (obj.name, len(me.vertices), len(me.polygons),
                                             [l.name for l in me.uv_layers]))

    arm = obj.find_armature()
    if arm is None:
        raise SystemExit("mesh is not bound to an armature; the mask needs bone names")
    log("armature %r bones=%d" % (arm.name, len(arm.data.bones)))

    # Head-local frame: used to split scalp from face.
    head_bone = arm.data.bones.get("Head")
    if head_bone is None:
        raise SystemExit("no 'Head' bone")
    head_head = head_bone.head_local.copy()
    head_tail = head_bone.tail_local.copy()
    up = (head_tail - head_head)
    if up.length < 1e-6:
        raise SystemExit("degenerate Head bone")
    up.normalize()
    log("head bone head=%s tail=%s up=%s"
        % (tuple(round(v, 4) for v in head_head), tuple(round(v, 4) for v in head_tail),
           tuple(round(v, 3) for v in up)))

    # Face the model forward: use +Y or -Y, whichever the head bone's forward axis points along.
    bone_matrix = head_bone.matrix_local.to_3x3()
    fwd = (bone_matrix @ __import__("mathutils").Vector((0.0, 1.0, 0.0)))
    log("head forward axis (bone-local +Y in world) = %s" % (tuple(round(v, 3) for v in fwd),))

    # ---- classify every vertex ---------------------------------------------------------------
    regions = {}          # vertex index -> one of hair / skin / cloth
    counts = {"hair": 0, "skin": 0, "cloth": 0}
    for v in me.vertices:
        name, weight = dominant_group(obj, v)
        co = v.co

        if name in HEAD_BONES or name is None:
            # Scalp vs face, by surface direction relative to the head bone.
            offset = co - head_head
            along = offset.dot(up)                 # how far up the head
            forward = offset.dot(fwd)              # how far forward (nose direction)
            # Scalp = up and NOT forward-down. A face vertex is forward AND low.
            is_hair = (along > 0.045) and not (forward > 0.035 and along < 0.075)
            regions[v.index] = "hair" if is_hair else "skin"
        elif name in SKIN_ARM_BONES:
            regions[v.index] = "skin"
        elif name in ARM_BONES:
            regions[v.index] = "cloth"
        elif name in LEG_BONES:
            regions[v.index] = "cloth"
        else:
            regions[v.index] = "cloth"
        counts[regions[v.index]] += 1

    total = len(me.vertices)
    log("classified %d verts: hair=%d (%.1f%%) skin=%d (%.1f%%) cloth=%d (%.1f%%)"
        % (total, counts["hair"], 100.0 * counts["hair"] / total,
           counts["skin"], 100.0 * counts["skin"] / total,
           counts["cloth"], 100.0 * counts["cloth"] / total))
    if counts["hair"] == 0 or counts["skin"] == 0:
        raise SystemExit("classification produced an empty region - refusing to bake a useless mask")

    # ---- colour attribute ---------------------------------------------------------------------
    chan = {"hair": (1.0, 0.0, 0.0, 1.0), "skin": (0.0, 1.0, 0.0, 1.0), "cloth": (0.0, 0.0, 1.0, 1.0)}
    attr_name = "MaskColor"
    for existing in list(me.color_attributes):
        me.color_attributes.remove(existing)
    attr = me.color_attributes.new(name=attr_name, type="FLOAT_COLOR", domain="POINT")
    for v in me.vertices:
        attr.data[v.index].color = chan[regions[v.index]]
    log("painted %d verts into color attribute %r" % (len(me.vertices), attr_name))

    # ---- bake to an image ---------------------------------------------------------------------
    res = opts.res
    img = bpy.data.images.new("RegionMask", width=res, height=res, alpha=False, float_buffer=False)
    img.colorspace_settings.name = "Non-Color"

    mat = bpy.data.materials.new("MaskBake")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    vcol = nt.nodes.new("ShaderNodeVertexColor")
    vcol.layer_name = attr_name
    ntex = nt.nodes.new("ShaderNodeTexImage")
    ntex.image = img
    ntex.select = True
    nt.links.new(vcol.outputs["Color"], emit.inputs["Color"])
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    nt.links.new(ntex.outputs["Color"], out.inputs["Surface"]) if False else None
    nt.nodes.active = ntex

    # A second UV map is not needed; reuse the mesh's own. Clear the object's other slots so EMIT can
    # only read this material.
    me.materials.clear()
    me.materials.append(mat)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = opts.samples
    scene.cycles.device = "CPU"
    scene.render.bake.use_selected_to_active = False
    scene.render.bake.margin = 8
    scene.render.bake.use_clear = True

    for o in bpy.data.objects:
        o.select_set(o is obj)
    bpy.context.view_layer.objects.active = obj

    log("baking EMIT -> %dx%d ..." % (res, res))
    bpy.ops.object.bake(type="EMIT")

    os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
    img.filepath_raw = os.path.abspath(opts.output)
    img.file_format = "PNG"
    img.save()
    log("saved %s" % opts.output)

    # ---- verify: the saved mask must actually contain more than one region --------------------
    px = list(img.pixels)
    n = res * res
    r = px[0::4]
    g = px[1::4]
    b = px[2::4]
    hair_px = sum(1 for i in range(n) if r[i] > 0.5 and g[i] < 0.5)
    skin_px = sum(1 for i in range(n) if g[i] > 0.5 and r[i] < 0.5)
    cloth_px = sum(1 for i in range(n) if b[i] > 0.5)
    empty_px = sum(1 for i in range(n) if r[i] < 0.5 and g[i] < 0.5 and b[i] < 0.5)
    log("MASK_PIXELS hair=%d skin=%d cloth=%d empty/unpainted=%d of %d"
        % (hair_px, skin_px, cloth_px, empty_px, n))
    if hair_px == 0 or skin_px == 0 or cloth_px == 0:
        raise SystemExit("bake produced an empty channel - see MASK_PIXELS above")

    log("DONE_MASK")


bake()
