"""Generate hair / clothing colour variants of a zombie's albedo atlas, in Blender.

WHY TEXTURES AND NOT A SHADER. A Meshy zombie ships as ONE material with ONE albedo atlas that already
contains skin, hair, denim and plaid tiled across the same image, so nothing in the material separates
"hair pixels" from "jeans pixels". The Unity route - a mask texture plus a custom shader to blend tints -
works but adds a shader to maintain and needs a per-character mask installed alongside. Doing it here
produces plain PNGs that drop into the existing `Universal Render Pipeline/Lit` material with no shader,
no mask, and no runtime cost: a variant is just a different `_BaseMap`.

WHAT IS ACTUALLY CHANGED IN THE PIXELS. Only the HAIR and CLOTHING regions are touched; skin, blood and
every seam are left exactly as authored. Within a region the target colour is applied to the pixel's own
LUMINANCE rather than multiplied into it, because a multiply cannot make dark hair blonde - it can only
darken what is already there. Mapping the greyscale through the target colour keeps every strand, fold and
shadow that the original artist baked in, and lets one colour work on both light and dark source pixels.

REGIONS COME FROM THE SKELETON, not hand painting. The mask is derived from the mesh's bone weights (see
bake_region_mask.py): each vertex's dominant bone names its body part, and the bone REST HEIGHTS give cut
lines that are identical across every character in the set. Hair vs skin - the one cut the skeleton cannot
make, since every head vertex weights to `Head` - is split by surface direction: scalp points up and out,
face points forward and down.

Usage:
    blender --background --factory-startup --python make_colour_variants.py -- ^
        --rigged <rigged.blend> --object <mesh> --atlas <albedo.png> --out <dir> ^
        [--variant Name=R,G,B:HairR,HairG,HairB ...] [--preview <img.png>]
"""

import argparse
import colorsys
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="make-colour-variants")
p.add_argument("--rigged", required=True, help=".blend holding the rigged retopo mesh")
p.add_argument("--object", required=True)
p.add_argument("--atlas", required=True, help="albedo PNG/JPG to recolour")
p.add_argument("--out", required=True, help="output directory for variant textures")
p.add_argument("--variant", action="append", default=[],
               help="Name=hairR,hairG,hairB:clothR,clothG,clothB  (or Name=skip)")
p.add_argument("--unused-helper", default="", help=argparse.SUPPRESS)
opts = p.parse_args(args)

if not opts.variant:
    raise SystemExit("pass at least one --variant Name=hr,hg,hb:cr,cg,cb")


def log(m):
    print("[variants] %s" % m, flush=True)
    sys.stdout.flush()


# ---------------------------------------------------------------------------------------------
# 1. Region classification from the skeleton (same rules as bake_region_mask.py)
# ---------------------------------------------------------------------------------------------
HEAD_BONES = {"Head", "head_end", "headfront", "neck"}

# Arms split by dominant bone, as in AgentScripts/bake_region_mask.py: hand and forearm are SKIN (may
# be bare), the shoulder and upper arm are CLOTH because these characters wear long sleeves - that
# sleeve is exactly what a cloth variant is meant to recolour. Every other bone is cloth as well.
SKIN_ARM_BONES = {"LeftHand", "RightHand", "LeftForeArm", "RightForeArm"}


def build_vertex_regions():
    bpy.ops.wm.open_mainfile(filepath=opts.rigged)
    obj = bpy.data.objects.get(opts.object)
    if obj is None:
        raise SystemExit("object %r not found" % opts.object)
    arm = obj.find_armature()
    if arm is None:
        raise SystemExit("mesh is not bound to an armature")
    head = arm.data.bones.get("Head")
    if head is None:
        raise SystemExit("no Head bone")

    head_head = head.head_local.copy()
    up = (head.tail_local - head_head).normalized()
    fwd = head.matrix_local.to_3x3() @ __import__("mathutils").Vector((0.0, 1.0, 0.0))

    names = ["hair", "skin", "cloth"]
    idx = {n: i for i, n in enumerate(names)}
    per_vert = []
    for v in obj.data.vertices:
        best, bw = None, 0.0
        for g in v.groups:
            if g.weight > bw:
                bw, best = g.weight, obj.vertex_groups[g.group].name
        co = v.co
        if best in HEAD_BONES or best is None:
            offset = co - head_head
            along = offset.dot(up)
            forward = offset.dot(fwd)
            is_hair = (along > 0.045) and not (forward > 0.035 and along < 0.075)
            per_vert.append(idx["hair" if is_hair else "skin"])
        elif best in SKIN_ARM_BONES:
            per_vert.append(idx["skin"])
        else:
            per_vert.append(idx["cloth"])
    return obj, per_vert, names


# ---------------------------------------------------------------------------------------------
# 2. Rasterise those regions into the atlas' UV space
# ---------------------------------------------------------------------------------------------
def rasterise_regions(obj, per_vert, names, width, height):
    """Return a float mask [h, w, 3] of per-pixel region weights, plus coverage stats.

    VECTORISED PER TRIANGLE. A per-pixel Python loop over ~1500 triangles covers a few million pixel
    tests, which is minutes of interpreter time for one character and would have to be repeated ten
    times. Each triangle instead builds its own bounding-box index grid and solves the barycentric
    coordinates for every pixel in it at once with numpy - the same arithmetic, roughly a thousand
    times faster, and the bounds keep the work proportional to the triangle rather than the atlas.
    """
    me = obj.data
    uv_layer = me.uv_layers.active
    if uv_layer is None:
        raise SystemExit("mesh has no active UV layer")

    ss = 2
    w2, h2 = width * ss, height * ss
    acc = np.zeros((h2, w2, 3), dtype=np.float32)

    uv = np.empty(len(me.loops) * 2, dtype=np.float32)
    uv_layer.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    vert_of_loop = np.empty(len(me.loops), dtype=np.int32)
    me.loops.foreach_get("vertex_index", vert_of_loop)
    cls_of_loop = np.array(per_vert, dtype=np.int32)[vert_of_loop]

    loop_start = np.empty(len(me.polygons), dtype=np.int32)
    loop_total = np.empty(len(me.polygons), dtype=np.int32)
    me.polygons.foreach_get("loop_start", loop_start)
    me.polygons.foreach_get("loop_total", loop_total)

    for pi in range(len(me.polygons)):
        s = loop_start[pi]
        n = loop_total[pi]
        if n < 3:
            continue
        idxs = np.arange(s, s + n)
        pts = uv[idxs] * np.array([w2, h2], dtype=np.float32)
        cls = cls_of_loop[idxs]
        for k in range(1, n - 1):
            tri = np.array([pts[0], pts[k], pts[k + 1]], dtype=np.float32)
            tri_cls = (cls[0], cls[k], cls[k + 1])

            x0 = max(0, int(np.floor(tri[:, 0].min())))
            x1 = min(w2 - 1, int(np.ceil(tri[:, 0].max())))
            y0 = max(0, int(np.floor(tri[:, 1].min())))
            y1 = min(h2 - 1, int(np.ceil(tri[:, 1].max())))
            if x1 < x0 or y1 < y0:
                continue

            ax, ay = tri[0]
            bx, by = tri[1]
            cx, cy = tri[2]
            denom = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
            if abs(denom) < 1e-9:
                continue

            ys, xs = np.mgrid[y0:y1 + 1, x0:x1 + 1]
            px = xs.astype(np.float32) + 0.5
            py = ys.astype(np.float32) + 0.5

            l1 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / denom
            l2 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / denom
            l3 = 1.0 - l1 - l2

            inside = (l1 >= -0.02) & (l2 >= -0.02) & (l3 >= -0.02)
            if not inside.any():
                continue
            sub = acc[y0:y1 + 1, x0:x1 + 1]
            for weight, ci in ((l1, tri_cls[0]), (l2, tri_cls[1]), (l3, tri_cls[2])):
                sub[:, :, ci] += np.where(inside, np.maximum(weight, 0.0), 0.0)

    acc = acc.reshape(height, ss, width, ss, 3).sum(axis=(1, 3))
    total = acc.sum(axis=2, keepdims=True)
    mask = np.zeros_like(acc)
    nz = total[:, :, 0] > 1e-6
    mask[nz] = acc[nz] / total[nz]

    painted = int(nz.sum())
    log("rasterised: %d/%d atlas pixels covered (%.1f%%), %d untouched"
        % (painted, width * height, 100.0 * painted / (width * height),
           width * height - painted))
    for i, n in enumerate(names):
        log("  region %-6s weight-sum %.0f px" % (n, float(mask[:, :, i].sum())))
    return mask


# ---------------------------------------------------------------------------------------------
# 3. Recolour by luminance, preserving the source detail
# ---------------------------------------------------------------------------------------------
def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def linear_to_srgb(c):
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * (c ** (1.0 / 2.4)) - 0.055)


def recolour_region(pixels_srgb, mask, target_rgb):
    """Map the region's own luminance through a colour ramp built around `target_rgb`.

    A plain multiply cannot lighten: dark hair stays dark under a blonde tint. Instead the region's
    luminance is normalised against the region's own mean and used as a brightness multiplier on the
    target colour, so detail survives and the target colour is what you actually get.
    """
    w = mask[:, :, None]
    lum = (0.2126 * pixels_srgb[:, :, 0:1]
           + 0.7152 * pixels_srgb[:, :, 1:2]
           + 0.0722 * pixels_srgb[:, :, 2:3])

    sel = mask > 0.5
    if not sel.any():
        return pixels_srgb
    mean = float(lum[sel].mean()) or 1.0

    # Ratio around 1.0, damped so a very dark or very bright pixel cannot explode.
    ratio = np.clip(lum / mean, 0.35, 1.9)
    ratio = 1.0 + (ratio - 1.0) * 0.75

    target = np.array(target_rgb, dtype=np.float32).reshape(1, 1, 3)
    tinted = target * ratio
    out = pixels_srgb * (1.0 - w) + tinted * w
    return np.clip(out, 0.0, 1.0)


def parse_variant(spec):
    """`Name=hair:c1,c2,c3:cloth:r,g,b:skin:r,g,b` - any region may be `skip` or omitted entirely.

    All three regions are independently optional because a variant usually changes ONE thing. Requiring
    a value for every slot forced pointless sentinels (`skip` in the hair slot) and then broke on them.
    Order is fixed at hair, cloth, skin; missing trailing slots are simply not applied.
    """
    name, _, rest = spec.partition("=")
    fields = [f.strip() for f in rest.split(":")]
    out = {"hair": None, "cloth": None, "skin": None}
    order = ["hair", "cloth", "skin"]
    i = 0
    for key in order:
        if i >= len(fields):
            break
        token = fields[i]
        if token.lower() == "skip":
            i += 1
            continue
        parts = token.split(",")
        if len(parts) != 3:
            raise SystemExit("bad colour %r in --variant %r (need r,g,b)" % (token, spec))
        out[key] = tuple(float(x) for x in parts)
        i += 1
    return name.strip(), out


def main():
    obj, per_vert, names = build_vertex_regions()
    log("loaded %r verts=%d groups=%d" % (obj.name, len(obj.data.vertices), len(obj.vertex_groups)))

    src = bpy.data.images.load(opts.atlas, check_existing=False)
    w, h = src.size
    if w == 0 or h == 0:
        raise SystemExit("atlas %s has no pixel data" % opts.atlas)
    log("atlas %s %dx%d" % (os.path.basename(opts.atlas), w, h))

    mask = rasterise_regions(obj, per_vert, names, w, h)
    hair_i, cloth_i = names.index("hair"), names.index("cloth")

    base = np.array(src.pixels[:], dtype=np.float32).reshape(h, w, 4)
    base_rgb = base[:, :, :3].copy()
    log("source mean luminance %.4f" % float(base_rgb.mean()))

    os.makedirs(opts.out, exist_ok=True)
    written = []
    for spec in opts.variant:
        name, targets = parse_variant(spec)
        rgb = base_rgb.copy()
        # Skin last so a face tweak cannot be overwritten by a hair or clothing pass.
        for key, ci in (("cloth", cloth_i), ("hair", hair_i), ("skin", names.index("skin"))):
            if targets[key] is not None:
                rgb = recolour_region(rgb, mask[:, :, ci], targets[key])

        out = base.copy()
        out[:, :, :3] = rgb

        # VERIFY BEFORE WRITING, do not assume. A variant whose masked pixels did not move is a silent
        # no-op, and a variant that moved the SKIN is changing the face, which these are not meant to
        # do. A leak means the atlas would ship with a region recoloured that the variant never asked
        # for, so it stops the run instead of being logged beside a texture that was saved anyway.
        parts = []
        leaked = []
        for key in ("hair", "cloth", "skin"):
            sel = mask[:, :, names.index(key)] > 0.5
            d = float(np.abs(rgb[sel] - base_rgb[sel]).mean()) if sel.any() else 0.0
            tag = "CHANGED" if (d > 0.01 and targets[key] is not None) else "kept"
            if d > 0.01 and targets[key] is None:
                tag = "LEAKED"
                leaked.append("%s=%.4f" % (key, d))
            parts.append("%s=%.4f(%s)" % (key, d, tag))
        log("  %-20s %s" % (name, "  ".join(parts)))
        if leaked:
            raise SystemExit("variant %r recoloured a region it was not given (%s); %s.png not written"
                             % (name, ", ".join(leaked), name))

        img = bpy.data.images.new("%s" % name, width=w, height=h, alpha=False)
        img.pixels = out.reshape(-1).tolist()
        path = os.path.join(opts.out, "%s.png" % name)
        img.filepath_raw = os.path.abspath(path)
        img.file_format = "PNG"
        img.save()
        written.append(path)
        bpy.data.images.remove(img)

    log("wrote %d variant texture(s) into %s" % (len(written), opts.out))
    log("DONE_VARIANTS")


main()
