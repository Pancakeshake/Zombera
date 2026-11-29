#!/usr/bin/env python3
"""
StageModularFaceAndHairTextures.py
----------------------------------
Copies and composites realistic Face, Eyes, InnerMouth, Hair (BuzzCut / Strands),
and 3 Male Beard textures from the archived UMA Content folder into
Assets/02_Shared/Models/ModularCharacters/Textures/.

Runs headlessly under Blender 5.1 (uses bpy.data.images + numpy, where y=0 is
bottom-left — identical to Unity/UMA UV space, eliminating Y-flip bugs).

Usage:
  blender --factory-startup --background --python scripts/blender/StageModularFaceAndHairTextures.py
"""

from __future__ import annotations

import os
import shutil
import sys
import numpy as np
import bpy


UMA_ROOT = r"A:\ZomberaTemp\UMA_Backup_PreRemoval\UMA\Content"
OUT_TEX_DIR = r"A:\Zombera\Assets\02_Shared\Models\ModularCharacters\Textures"
DEBUG_PREVIEW_DIR = r"C:\Users\codyc\.gemini\antigravity\brain\1550355e-6cee-41ea-b48f-46c1afd86eda\scratch"


def load_rgba(path: str) -> np.ndarray:
    """Loads a PNG via Blender as float32 (H, W, 4) with row 0 = bottom (Unity UV v=0)."""
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size[0], img.size[1]
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return buf.reshape((h, w, 4))


def save_rgba(arr: np.ndarray, out_path: str, is_non_color: bool = False) -> None:
    """Saves float32 (H, W, 4) bottom-up array as RGBA PNG."""
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    h, w, _ = arr.shape
    img = bpy.data.images.new(name=os.path.basename(out_path), width=w, height=h, alpha=True)
    if is_non_color:
        img.colorspace_settings.name = "Non-Color"
    clipped = np.clip(arr, 0.0, 1.0).astype(np.float32)
    img.pixels.foreach_set(clipped.ravel())
    img.filepath_raw = os.path.abspath(out_path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def resize_bilinear(src: np.ndarray, dst_h: int, dst_w: int) -> np.ndarray:
    """Pure-numpy bilinear resize of (H, W, 4) float32 array."""
    sh, sw, c = src.shape
    if sh == dst_h and sw == dst_w:
        return src.copy()
    ys = np.linspace(0.0, sh - 1.0, dst_h, dtype=np.float32)
    xs = np.linspace(0.0, sw - 1.0, dst_w, dtype=np.float32)
    y0 = np.floor(ys).astype(np.int32)
    x0 = np.floor(xs).astype(np.int32)
    y1 = np.minimum(y0 + 1, sh - 1)
    x1 = np.minimum(x0 + 1, sw - 1)
    wy = (ys - y0)[:, None, None]
    wx = (xs - x0)[None, :, None]

    top = src[y0][:, x0] * (1.0 - wx) + src[y0][:, x1] * wx
    bot = src[y1][:, x0] * (1.0 - wx) + src[y1][:, x1] * wx
    return top * (1.0 - wy) + bot * wy


def alpha_over(dst: np.ndarray, overlay: np.ndarray, x0: int, y0: int, tint: tuple[float, float, float] | None = None) -> np.ndarray:
    """Alpha-composites overlay onto dst at bottom-left pixel offset (x0, y0)."""
    out = dst.copy()
    oh, ow, _ = overlay.shape
    dh, dw, _ = dst.shape
    x1 = min(dw, x0 + ow)
    y1 = min(dh, y0 + oh)
    if x1 <= x0 or y1 <= y0:
        return out

    patch = overlay[: y1 - y0, : x1 - x0].copy()
    if tint is not None:
        patch[..., 0] *= tint[0]
        patch[..., 1] *= tint[1]
        patch[..., 2] *= tint[2]

    a = patch[..., 3:4]
    out[y0:y1, x0:x1, :3] = out[y0:y1, x0:x1, :3] * (1.0 - a) + patch[..., :3] * a
    out[y0:y1, x0:x1, 3:4] = np.maximum(out[y0:y1, x0:x1, 3:4], a)
    return out


def copy_asset(rel_src: str, dst_name: str) -> str:
    src = os.path.join(UMA_ROOT, rel_src)
    dst = os.path.join(OUT_TEX_DIR, dst_name)
    if not os.path.exists(src):
        raise FileNotFoundError(f"Missing archived texture: {src}")
    os.makedirs(OUT_TEX_DIR, exist_ok=True)
    shutil.copy2(src, dst)
    print(f"[stage] copied -> {dst_name}")
    return dst


def build_female_face_with_brows() -> None:
    """Composites UMA's FemaleEyebrow01 onto F_H_face_Albedo02 at UMA's exact rect (768,512,512,128)."""
    face = load_rgba(os.path.join(UMA_ROOT, r"Core\HumanFemale\Textures\Face\F_H_face_Albedo02.png"))
    brow = load_rgba(os.path.join(UMA_ROOT, r"Example\HumanFemale\Textures\Hair\FemaleEyebrow01_Albedo.png"))
    # Exact UMA FemaleEyebrow01.asset rect on 2048x1024 Female head texture: (768, 512, 512, 128)
    brow_resized = resize_bilinear(brow, 128, 512)
    # Soft natural dark-brown brow tint so it looks natural across skin tones
    composited = alpha_over(face, brow_resized, x0=768, y0=512, tint=(0.24, 0.16, 0.12))
    composited[..., 3] = 1.0
    out_path = os.path.join(OUT_TEX_DIR, "Female_Face_Albedo.png")
    save_rgba(composited, out_path)
    print(f"[stage] composited Female_Face_Albedo.png ({composited.shape[1]}x{composited.shape[0]})")


def build_beard_textures() -> None:
    """
    Composites UMA's 3 MaleBeard overlays onto 1024x1024 transparent canvases
    at their exact normalized UMA UV rects (so the lower-face shell mesh reuses
    exact Face UV0 with zero UV remapping).
    Also writes debug face+beard preview composites to scratch/ for visual verification.
    """
    male_face = load_rgba(os.path.join(UMA_ROOT, r"Core\HumanMale\Textures\Body\M_H_face_New_Albedo.png"))
    male_face_1k = resize_bilinear(male_face, 1024, 1024)

    beards = [
        ("Beard_Goatee", r"Example\HumanMale\Textures\Hair\MaleBeard01_Albedo.png", (0.25, 0.000, 0.50, 0.500)),
        ("Beard_Trimmed", r"Example\HumanMale\Textures\Hair\MaleBeard02_Albedo.png", (0.25, 0.191, 0.50, 0.250)),
        ("Beard_Full", r"Example\HumanMale\Textures\Hair\MaleBeard03_Albedo.png", (0.25, 0.164, 0.50, 0.266)),
    ]

    canvas_size = 1024
    for beard_id, rel_src, (u0, v0, uw, vh) in beards:
        src = load_rgba(os.path.join(UMA_ROOT, rel_src))
        # Inspect alpha stats for cutoff tuning
        nz = src[..., 3][src[..., 3] > 0.01]
        p25, p50, p75 = np.percentile(nz, [25, 50, 75]) if nz.size else (0, 0, 0)
        print(f"[stage] {beard_id} src={src.shape[1]}x{src.shape[0]} alpha_nz={nz.size} p25={p25:.3f} p50={p50:.3f} p75={p75:.3f}")

        pw = max(1, int(round(uw * canvas_size)))
        ph = max(1, int(round(vh * canvas_size)))
        px = int(round(u0 * canvas_size))
        py = int(round(v0 * canvas_size))

        resized = resize_bilinear(src, ph, pw)
        # Boost faint stubble alpha gently so alpha-cutout preserves rich facial hair silhouette
        # while keeping background 0.0 crisp
        alpha = resized[..., 3]
        boosted_a = np.where(alpha > 0.03, np.clip(np.power(alpha, 0.65) * 1.15, 0.0, 1.0), 0.0)
        resized[..., 3] = boosted_a

        canvas = np.zeros((canvas_size, canvas_size, 4), dtype=np.float32)
        canvas[py : py + ph, px : px + pw] = resized
        out_path = os.path.join(OUT_TEX_DIR, f"{beard_id}_Albedo.png")
        save_rgba(canvas, out_path)

        # Save debug composite on male face so we can visually inspect exact mouth/chin/jaw alignment!
        dbg = alpha_over(male_face_1k, canvas, 0, 0, tint=(0.22, 0.15, 0.10))
        dbg[..., 3] = 1.0
        save_rgba(dbg, os.path.join(DEBUG_PREVIEW_DIR, f"debug_{beard_id}_on_face.png"))


def build_buzzcut_texture() -> None:
    """Stages Cap_Hair.png with boosted alpha for crisp alpha-clip buzzcut scalp shell."""
    src = load_rgba(os.path.join(UMA_ROOT, r"Contrib\Textures\Cap_Hair.png"))
    nz = src[..., 3][src[..., 3] > 0.01]
    p25, p50, p75 = np.percentile(nz, [25, 50, 75]) if nz.size else (0, 0, 0)
    print(f"[stage] Hair_BuzzCut src={src.shape[1]}x{src.shape[0]} alpha_nz={nz.size} p25={p25:.3f} p50={p50:.3f} p75={p75:.3f}")

    # Resize to 1024x512 (keeps exact 2:1 UMA Head UV aspect while staying lightweight)
    resized = resize_bilinear(src, 512, 1024)
    a = resized[..., 3]
    resized[..., 3] = np.where(a > 0.04, np.clip(np.power(a, 0.6) * 1.2, 0.0, 1.0), 0.0)
    save_rgba(resized, os.path.join(OUT_TEX_DIR, "Hair_BuzzCut_Albedo.png"))


def main() -> None:
    copy_asset(r"Core\HumanMale\Textures\Body\M_H_face_New_Albedo.png", "Male_Face_Albedo.png")
    copy_asset(r"Core\HumanMale\Textures\Face\SwappedHead\MaleFace01_Normal.png", "Male_Face_Normal.png")
    copy_asset(r"Core\HumanFemale\Textures\Face\F_H_face_N.png", "Female_Face_Normal.png")
    copy_asset(r"Core\HumanShared\Textures\Face\Eye\Eye_Albedo.png", "Eyes_Albedo.png")
    copy_asset(r"Core\HumanShared\Textures\Face\Eye\Eye_Normal.png", "Eyes_Normal.png")
    copy_asset(r"Core\HumanShared\Textures\Face\InnerMouth_Albedo.png", "InnerMouth_Albedo.png")
    copy_asset(r"Core\HumanShared\Textures\Face\InnerMouth_Normal.png", "InnerMouth_Normal.png")
    copy_asset(r"Contrib\Textures\HairStrands_Combined.png", "Hair_CrewCut_Albedo.png")
    copy_asset(r"Contrib\Textures\HairStrands_Normal.png", "Hair_CrewCut_Normal.png")

    build_female_face_with_brows()
    build_buzzcut_texture()
    build_beard_textures()
    print("[stage] ALL face/eye/mouth/hair/beard textures staged cleanly!")


if __name__ == "__main__":
    main()

