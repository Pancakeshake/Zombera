r"""Which way does the garment face, and which way does the body face, in each frame?

THE QUESTION. Every rigid metric so far has been blind to front/back: a t-shirt is nearly symmetric, so
the fit looks equally good whichever way round it is, and the solved frame was chosen by minimising a
distance that bounds cannot see. The neckline is the one feature that is NOT symmetric - a tee's front
opening sits lower and smaller than its back - so it is the honest discriminator.

Reports, for 4 things, which side is "front":
  master body    : the chest protrudes further than the back, so the deeper side is the front
  slot body      : same test on the JSON dump
  master garment : the lower neckline is the front
  export garment : same test on the exported FBX

If the garment's front agrees with the body's front in the master but NOT in slot space, the solved frame
has flipped the garment relative to the body and no fit number will ever show it.

Run:
    blender --background <master.blend> --python AgentScripts\facing_probe.py -- \
        --mesh Shirt_Shell --json <uma-body.json> --fbx <export.fbx>
"""

import json
import os
import sys

import bpy


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    opts = {}
    key = None
    for token in argv:
        if token.startswith("--"):
            key = token[2:]
            opts[key] = True
        elif key:
            opts[key] = token
            key = None
    return opts


def chest_side(points, label):
    """Which Y side of the body is the chest: it protrudes further than the back does."""
    low = min(p.z for p in points)
    high = max(p.z for p in points)
    band_low = low + (high - low) * 0.55
    band_high = low + (high - low) * 0.78
    band = [p for p in points if band_low <= p.z <= band_high]
    if not band:
        print("[face] %s: no vertices in the chest band" % label)
        return None
    plus = max(p.y for p in band)
    minus = min(p.y for p in band)
    side = "+y" if abs(plus) >= abs(minus) else "-y"
    print("[face] %-14s chest band %d verts  +y max=%+.3f  -y min=%+.3f  -> front is %s"
          % (label, len(band), plus, minus, side))
    return side


def neckline_side(points, label):
    """Which Y side has the LOWER neckline - that is the front of a tee."""
    low = min(p.z for p in points)
    high = max(p.z for p in points)
    cut = low + (high - low) * 0.88
    top = [p for p in points if p.z >= cut]
    if not top:
        print("[face] %s: no vertices in the neck band" % label)
        return None
    plus = [p.z for p in top if p.y > 0]
    minus = [p.z for p in top if p.y < 0]
    if not plus or not minus:
        print("[face] %s: neck band is one-sided" % label)
        return None
    mean_plus = sum(plus) / len(plus)
    mean_minus = sum(minus) / len(minus)
    side = "+y" if mean_plus < mean_minus else "-y"
    print("[face] %-14s neck band %d verts  mean z +y=%.4f  -y=%.4f  -> front (lower) is %s"
          % (label, len(top), mean_plus, mean_minus, side))
    return side


def v3(values):
    from mathutils import Vector
    return [Vector(v) for v in values]


def main():
    opts = parse_args()
    from mathutils import Vector

    # 1. the MASTER body and garment
    body = bpy.data.objects.get("UMA_Human_Male")
    shirt = bpy.data.objects.get(opts.get("mesh", "Shirt_Shell"))
    if body is None or shirt is None:
        raise SystemExit("need UMA_Human_Male and the garment in the blend")

    body_master = [body.matrix_world @ v.co for v in body.data.vertices]
    shirt_master = [shirt.matrix_world @ v.co for v in shirt.data.vertices]
    master_body_side = chest_side(body_master, "master body")
    master_shirt_side = neckline_side(shirt_master, "master shirt")

    # 2. the SLOT body, from the JSON dump
    path = opts.get("json")
    slot_body_points = []
    if path and os.path.exists(path):
        with open(path, encoding="utf-8") as handle:
            payload = json.load(handle)
        for slot in payload["slots"]:
            slot_body_points.extend(Vector(v) for v in slot["vertices"])
    slot_body_side = chest_side(slot_body_points, "slot body") if slot_body_points else None

    # 3. the EXPORTED garment, from the FBX
    slot_shirt_side = None
    fbx = opts.get("fbx")
    if fbx and os.path.exists(fbx):
        bpy.ops.wm.read_homefile(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=fbx)
        meshes = [o for o in bpy.data.objects if o.type == "MESH"]
        if meshes:
            garment = max(meshes, key=lambda o: len(o.data.polygons))
            points = [garment.matrix_world @ v.co for v in garment.data.vertices]
            slot_shirt_side = neckline_side(points, "export shirt")

    print("[face] ---- verdict ----")
    if None in (master_body_side, master_shirt_side, slot_body_side, slot_shirt_side):
        print("[face] incomplete: body=%s/%s garment=%s/%s"
              % (master_body_side, slot_body_side, master_shirt_side, slot_shirt_side))
        return
    master_ok = master_body_side == master_shirt_side
    slot_ok = slot_body_side == slot_shirt_side
    print("[face] master : garment front %s, body front %s -> %s"
          % (master_shirt_side, master_body_side, "AGREES" if master_ok else "FLIPPED"))
    print("[face] slot   : garment front %s, body front %s -> %s"
          % (slot_shirt_side, slot_body_side, "AGREES" if slot_ok else "FLIPPED"))
    if master_ok != slot_ok:
        print("[face] RESULT: the export FLIPS the garment relative to the body")
    else:
        print("[face] RESULT: the export preserves the garment/body relationship")


main()
