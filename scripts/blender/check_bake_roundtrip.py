"""Round-trip a known linear colour through a bake-target image, to catch a view transform in the save.

Cycles writes LINEAR floats into the bake image. That image is then saved to PNG and becomes the model's
albedo, so the only correct behaviour is "linear in, same linear value out". If the save applies a view
transform (AgX / Filmic) instead of a plain sRGB transfer, every baked albedo comes out darkened by a
fixed curve - which is invisible in the bake log and only shows up as a model that renders too dark.

Usage:
    blender -b --factory-startup --python scripts/blender/check_bake_roundtrip.py
"""
import json
import os
import sys
import tempfile

import bpy


def log(m):
    print("[rt] %s" % m, flush=True)
    sys.stdout.flush()


def main():
    scene = bpy.context.scene
    log("view_transform=%s  display_device=%s  exposure=%.3f gamma=%.3f"
        % (scene.view_settings.view_transform, scene.display_settings.display_device,
           scene.view_settings.exposure, scene.view_settings.gamma))

    probes = [0.05, 0.25, 0.5, 0.75]

    # What the bake target is created as in qr_bake_textures.py.
    img = bpy.data.images.new("rt_srgb", width=4, height=1, alpha=False)
    img.colorspace_settings.name = "sRGB"
    px = []
    for v in probes:
        px.extend([v, v, v, 1.0])
    img.pixels = px

    out = os.path.join(tempfile.gettempdir(), "bake_roundtrip_srgb.png")
    img.filepath_raw = out
    img.file_format = "PNG"
    img.save()
    log("saved %s" % out)

    back = bpy.data.images.load(out)
    log("reloaded colorspace=%s" % back.colorspace_settings.name)
    got = list(back.pixels)
    ok = True
    for i, v in enumerate(probes):
        r = got[i * 4]
        # PNG is 8-bit, so allow one quantisation step.
        delta = abs(r - v)
        good = delta < 0.01
        ok = ok and good
        log("  linear %.3f -> saved -> linear %.4f   delta=%+.4f  %s"
            % (v, r, r - v, "OK" if good else "CHANGED"))

    log("ROUNDTRIP_%s" % ("OK" if ok else "DISTORTED - the save is applying a view transform"))

    with open(os.path.join(tempfile.gettempdir(), "bake_roundtrip.json"), "w") as fh:
        json.dump({"view_transform": scene.view_settings.view_transform,
                   "display_device": scene.display_settings.display_device,
                   "probes": probes,
                   "linear_after_roundtrip": [got[i * 4] for i in range(len(probes))]}, fh, indent=2)


main()
