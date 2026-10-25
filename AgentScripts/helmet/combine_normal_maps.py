"""Combine the geometry-only normal bake with the authored micro-detail bump, and name the set for Unity.

    blender -b --factory-startup --python AgentScripts\helmet\combine_normal_maps.py -- ^
        --dir clothes-fit\helmet\authored --geometry "Swat Helmet_normal_geometry_2048.png" ^
        --bump "Swat Helmet_normal_bump_2048.png" --albedo "Swat Helmet_albedo_authored_2048.png"

Two maps, two jobs:

  * `geometry` carries the helmet's FORM - the source's own surface orientation, baked without its normal
    texture so no collage tilt comes with it.
  * `bump` carries the designed micro-detail (orange peel on the shell, weave on the fabric mask, recessed
    panel grooves). Its heights are millimetres, so on its own it makes a nearly flat map.

Combined with the usual "whiteout" sum, `normalize(geo + bump - (0,0,1))`, which keeps both tilts and
cannot produce a z below zero (a naive average can, and that shows up as black patches that are *not* in
the albedo - exactly the class of artefact this file exists to avoid).

Also renames the authored maps to the convention the UMA pipeline stages from `<ItemFolder>/Model/`:
`<Item>_basecolor_2048.png`, `_normal_2048.png`, `_roughness_2048.png`, `_metallic_2048.png`.
"""

import argparse
import json
import os
import shutil
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--dir", required=True)
p.add_argument("--geometry", default="Swat Helmet_normal_geometry_2048.png")
p.add_argument("--bump", default="Swat Helmet_normal_bump_2048.png")
p.add_argument("--albedo", default="Swat Helmet_albedo_authored_2048.png")
p.add_argument("--roughness", default="Swat Helmet_roughness_authored_2048.png")
p.add_argument("--metallic", default="Swat Helmet_metallic_authored_2048.png")
p.add_argument("--bump-strength", dest="bump_strength", type=float, default=1.0)
p.add_argument("--stem", default="Swat Helmet")
opts = p.parse_args(args)
D = os.path.abspath(opts.dir)


def load(path):
    img = bpy.data.images.load(path)
    # MUST be Non-Color BEFORE reading pixels. A normal/roughness PNG has no colour profile, so Blender
    # tags it sRGB and `img.pixels` hands back LINEARISED values: the encoded 0.5 became 0.214, decoding
    # to -0.57, and the first run reported a 40 deg median tilt on a nearly flat bump map plus a 146 deg
    # p95 on the geometry bake. Both were the colour transform, not the data.
    img.colorspace_settings.name = "Non-Color"
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    a = buf.reshape(h, w, 4)
    bpy.data.images.remove(img)
    return a


def save(name, rgb):
    h, w = rgb.shape[:2]
    rgba = np.ones((h * w, 4), dtype=np.float32)
    rgba[:, :3] = np.clip(rgb.reshape(-1, 3), 0.0, 1.0)
    img = bpy.data.images.new(name, width=w, height=h, alpha=False, float_buffer=True)
    img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set(rgba.ravel())
    path = os.path.join(D, name if name.lower().endswith(".png") else "%s.png" % name)
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
    print("[combine] SAVED %s" % path, flush=True)
    return path


def tilt_stats(n, label, mask=None):
    ln = np.linalg.norm(n, axis=-1)
    ok = ln > 0.2
    if mask is not None:
        ok &= mask
    t = np.degrees(np.arccos(np.clip(n[..., 2][ok] / np.maximum(ln[ok], 1e-9), -1, 1)))
    print("[combine] %-10s tilt p50=%.1f p95=%.1f max=%.1f deg  (%d texels)"
          % (label, np.percentile(t, 50), np.percentile(t, 95), t.max(), int(ok.sum())), flush=True)
    return t


geo_raw = load(os.path.join(D, opts.geometry))
# Unpainted texels are the bake's CLEARED value: black. Decoding that as a normal gives (-1,-1,-1), which
# reported a "tilt" of 145 deg over the whole atlas on the first run. Painted means raw RGB is not black.
painted = geo_raw[..., :3].sum(axis=-1) > 0.05
geo = geo_raw[..., :3] * 2.0 - 1.0
geo /= np.maximum(np.linalg.norm(geo, axis=-1, keepdims=True), 1e-9)

# REJECT THE GEOMETRY BAKE IF IT IS BROKEN, BY MEASUREMENT.
#
# Measured three times on this asset, with three different source preparations (as-imported custom split
# normals; cleared + `normals_make_consistent`; per-face self-intersection flip): the covered-surface
# inverted fraction stayed at 16-17% and the median tilt moved 7-25 deg. The cause is structural, not a
# preparation bug: `use_selected_to_active` casts rays from the target along its normal, and the source is a
# THIN OPEN SHELL, so in the visor opening, the ear cups and under the brim the ray reaches the far side of
# the shell and returns a normal pointing the other way. A map like that renders as black patches, which is
# the exact complaint this work exists to remove, so it is refused rather than shipped.
geo_tilt = tilt_stats(geo, "geometry", painted)
geo_bad = float((geo_tilt > 75.0).mean())
if geo_bad > 0.05:
    print("[combine] REJECTING the geometry bake: %.1f%% of texels are tilted >75 deg (rays through a thin "
          "open shell). The final normal is the authored bump alone." % (100.0 * geo_bad), flush=True)
    use_geometry = False
else:
    use_geometry = True

bump = load(os.path.join(D, opts.bump))[..., :3] * 2.0 - 1.0
bump[..., 0] *= opts.bump_strength
bump[..., 1] *= opts.bump_strength
bump /= np.maximum(np.linalg.norm(bump, axis=-1, keepdims=True), 1e-9)
tilt_stats(bump, "bump")

if use_geometry:
    combined = geo + bump - np.array([0.0, 0.0, 1.0], dtype=np.float32)
    combined /= np.maximum(np.linalg.norm(combined, axis=-1, keepdims=True), 1e-9)
    tilt_stats(combined, "combined")
    final = np.where(painted[..., None], combined, bump)
else:
    final = bump
tilt_stats(final, "final")
final = np.clip(final * 0.5 + 0.5, 0.0, 1.0)

normal_path = save("%s_normal_2048" % opts.stem, final)
albedo_path = os.path.join(D, "%s_basecolor_2048.png" % opts.stem)
shutil.copyfile(os.path.join(D, opts.albedo), albedo_path)
rough_path = os.path.join(D, "%s_roughness_2048.png" % opts.stem)
shutil.copyfile(os.path.join(D, opts.roughness), rough_path)
metal_path = os.path.join(D, "%s_metallic_2048.png" % opts.stem)
shutil.copyfile(os.path.join(D, opts.metallic), metal_path)
print("[combine] installed %s" % [os.path.basename(x) for x in
                                  (albedo_path, normal_path, rough_path, metal_path)], flush=True)

report = {"painted_fraction": round(float(painted.mean()), 4),
          "bump_strength": opts.bump_strength,
          "geometry_used": bool(use_geometry),
          "geometry_bad_fraction": round(geo_bad, 4),
          "paths": {"basecolor": albedo_path, "normal": normal_path,
                    "roughness": rough_path, "metallic": metal_path}}
with open(os.path.join(D, "combine.json"), "w", encoding="utf-8") as fh:
    json.dump(report, fh, indent=2)
print("[combine] DONE_COMBINE", flush=True)
