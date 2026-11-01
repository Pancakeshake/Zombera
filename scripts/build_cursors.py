"""
Rebuild the Zombera cursor art at the size Windows actually requests.

Why 64: Windows on this machine reports CursorBaseSize=64 (HKCU\\Control Panel\\Cursors)
and CursorSize=3 (HKCU\\Software\\Microsoft\\Accessibility). A cursor texture is a
SCREEN-SPACE asset -- one texture pixel is one physical screen pixel. Shipping a 32px
texture against a 64px request makes Windows upscale it:

  * the upscale is filtered  -> the cursor looks blurry
  * the hotspot is scaled too -> the tip no longer lands on the click point

Both symptoms, one cause. Deliver the requested size and both go away.

Downsampling uses an alpha-weighted box filter. Naive RGBA averaging over the large
transparent margins drags alpha below the opaque threshold and thin art disappears
entirely (a 140x140 sword crop with 16,447 non-zero-alpha pixels reduced to
maxAlpha=0). Premultiplying by alpha and dividing by accumulated weight is correct.

Reads pristine art from artifacts/cursor-art-original/, never from the live files,
so it is idempotent. Never touches the .png.meta files -- they carry the GUIDs that
DefaultCursorProfile.asset binds to.
"""

from __future__ import annotations

import argparse
import os
import re
import sys

try:
    from PIL import Image
except ImportError:  # pragma: no cover
    sys.exit("Pillow is required:  python -m pip install Pillow")

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ORIG_DIR = os.path.join(REPO, "artifacts", "cursor-art-original")
LIVE_DIR = os.path.join(REPO, "Assets", "02_Shared", "Art", "Cursors")

# Windows on this machine requests CursorBaseSize=64 (HKCU\Control Panel\Cursors with
# CursorSize=3 in HKCU\Software\Microsoft\Accessibility). But this display runs at 150%
# scaling (Screen.dpi == 144 on a 1920x1080 screen), and Windows appears to multiply the
# cursor texture by that factor on the way to the screen. So a texture of 64 renders as
# ~96 physical px and reads as far too large.
#
# The compensating texture size is the requested size divided by the DPI scale:
#     64 / 1.5 ~= 43
# This is the number to tune if the cursor is still the wrong size. Overshoot downward in
# small steps (43 -> 36 -> 32) and stop when it matches the desktop pointer. Point filtering
# is set on both textures, so a modest mismatch stays crisp rather than blurring.
DEFAULT_FINAL_SIZE = 43

ALPHA_THRESHOLD = 51  # 0.2 * 255 -- matches CursorProfile.autoDetectAlphaThreshold

ICONS = [
    {
        "file": "cursor_default.png",
        "label": "default / move pointer",
        "anchor": "topleft",
        "crop": 0,          # whole arrow fits at 64px
    },
    {
        "file": "cursor_sword.png",
        "label": "attack pointer (sword)",
        "anchor": "topright",
        # The sword art is 588x494 with a long thin blade. Fitting all of it into 64px
        # puts the blade under a pixel thick and it vanishes. A cursor shows a blade,
        # not a full-length sword, so take a window at the tip. Keep it ~4-5x the final
        # size: averaging a thin bright band over a huge mostly-empty box drags alpha
        # below threshold.
        "crop": 280,
    },
]


def alpha_bbox(img: Image.Image, threshold: int = ALPHA_THRESHOLD):
    """Bounds of pixels with alpha >= threshold, in PIXEL coordinates (y from top)."""
    alpha = img.getchannel("A")
    mask = alpha.point(lambda v: 255 if v >= threshold else 0)
    return mask.getbbox()  # (left, upper, right, lower), exclusive lower/right


def find_tip(img: Image.Image, anchor: str, threshold: int = ALPHA_THRESHOLD):
    """
    Extreme opaque pixel: topmost then leftmost for 'topleft', topmost then
    rightmost for 'topright'. Returns (x, y) with y measured from the TOP.
    """
    bbox = alpha_bbox(img, threshold)
    if bbox is None:
        raise ValueError("image has no opaque pixels at threshold %d" % threshold)

    left, upper, right, lower = bbox
    alpha = img.getchannel("A")
    px = alpha.load()

    for y in range(upper, lower):
        if anchor == "topright":
            for x in range(right - 1, left - 1, -1):
                if px[x, y] >= threshold:
                    return (x, y)
        else:
            for x in range(left, right):
                if px[x, y] >= threshold:
                    return (x, y)

    raise ValueError("no tip found")


def alpha_weighted_resize(
    src: Image.Image,
    src_box,
    dest_box,
    canvas: int,
) -> Image.Image:
    """
    Downscale src[src_box] into dest_box on a transparent canvas x canvas image using an
    alpha-weighted box filter.

    Colour is averaged premultiplied by alpha and divided by accumulated weight; alpha is
    the mean coverage of the source box. This cannot invent or erase whole regions the way
    straight RGBA averaging (or GDI+ DrawImage) can.
    """
    sx0, sy0, sx1, sy1 = src_box
    dx, dy, dw, dh = dest_box

    src_px = src.load()
    out = Image.new("RGBA", (canvas, canvas), (0, 0, 0, 0))
    out_px = out.load()

    for oy in range(dh):
        ya = sy0 + (oy * (sy1 - sy0)) // dh
        yb = sy0 + ((oy + 1) * (sy1 - sy0)) // dh
        if yb <= ya:
            yb = ya + 1

        for ox in range(dw):
            xa = sx0 + (ox * (sx1 - sx0)) // dw
            xb = sx0 + ((ox + 1) * (sx1 - sx0)) // dw
            if xb <= xa:
                xb = xa + 1

            sum_w = 0.0
            sum_r = sum_g = sum_b = 0.0
            count = 0

            for yy in range(ya, yb):
                for xx in range(xa, xb):
                    r, g, b, a = src_px[xx, yy]
                    af = a / 255.0
                    sum_w += af
                    sum_r += r * af
                    sum_g += g * af
                    sum_b += b * af
                    count += 1

            if count == 0 or sum_w <= 0.0:
                continue

            out_px[dx + ox, dy + oy] = (
                int(round(sum_b / sum_w)),
                int(round(sum_g / sum_w)),
                int(round(sum_r / sum_w)),
                max(0, min(255, int(round(255.0 * sum_w / count)))),
            )

    return out


PROFILE_PATH = os.path.join(
    REPO, "Assets", "01_Game", "01_Core", "Cursor", "Resources", "DefaultCursorProfile.asset"
)


def write_profile(results, zero_offsets: bool = False) -> None:
    """
    Rewrite icons[].Hotspot in DefaultCursorProfile.asset from the measured tips.

    Hand-transcribing these values is exactly the step that produced the wrong hotspots
    earlier, so the script can do it.

    OFFSETS ARE PRESERVED by default. They are the in-game eye-calibrated correction
    (CursorRuntimeCalibrationInput, arrow keys) and they only live in memory during play --
    overwriting them throws away the one measurement that is known to look right, and it
    cannot be recovered after play mode ends. Pass zero_offsets=True only when the hotspot is
    believed correct on its own and a stale offset would double-count.
    """

    if not os.path.exists(PROFILE_PATH):
        print("  ! profile not found, skipping: %s" % PROFILE_PATH)
        return

    with open(PROFILE_PATH, "r", encoding="utf-8", newline="") as fh:
        text = fh.read()

    before = {}
    for key in ("defaultHotspotOffsetX", "defaultHotspotOffsetY",
                "attackHotspotOffsetX", "attackHotspotOffsetY"):
        m = re.search(r"%s: (-?\d+)" % key, text)
        before[key] = int(m.group(1)) if m else 0

    idx = {"n": 0}
    order = list(results)

    def sub_hotspot(match):
        i = idx["n"]
        idx["n"] += 1
        if i >= len(order):
            return match.group(0)
        hx, hy = order[i]["hotspot"]
        return "Hotspot: {x: %d, y: %d}" % (hx, hy)

    text, n = re.subn(r"Hotspot: \{x: -?\d+, y: -?\d+\}", sub_hotspot, text)

    if zero_offsets:
        for key in before:
            text = re.sub(r"(%s: )-?\d+" % key, r"\g<1>0", text)

    with open(PROFILE_PATH, "w", encoding="utf-8", newline="") as fh:
        fh.write(text)

    print()
    if zero_offsets:
        print("  wrote %d hotspot(s); offsets zeroed on request in %s"
              % (n, os.path.basename(PROFILE_PATH)))
    else:
        print("  wrote %d hotspot(s); offsets PRESERVED: default=(%d, %d) attack=(%d, %d)"
              % (n,
                 before["defaultHotspotOffsetX"], before["defaultHotspotOffsetY"],
                 before["attackHotspotOffsetX"], before["attackHotspotOffsetY"]))
        print("  (these are the eye-calibrated corrections -- they only exist here, so keep them)" if any(before.values()) else "")


def ascii_preview(img: Image.Image) -> str:
    px = img.load()
    w, h = img.size
    lines = []
    for y in range(h):
        row = []
        for x in range(w):
            a = px[x, y][3]
            if a >= 200:
                row.append("#")
            elif a >= 100:
                row.append("+")
            elif a >= ALPHA_THRESHOLD:
                row.append(".")
            else:
                row.append(" ")
        lines.append("    " + "".join(row))
    return "\n".join(lines)


def build(icon, final_size: int, out_dir: str = None, art_size: int = 0) -> dict:
    """
    final_size : canvas edge in px. This is what decides which cursor path the OS takes --
                 above the hardware limit Unity draws a software cursor 1:1 (crisp), at or below
                 it Windows rescales the bitmap to whatever the accessibility slider asks for
                 (blurry, and it rescales the hotspot too).
    art_size   : optional edge for the ARTWORK drawn inside that canvas. Lets a large canvas --
                 and therefore the crisp software path -- carry a small cursor.
    """
    src_path = os.path.join(ORIG_DIR, icon["file"])
    dst_path = os.path.join(out_dir or LIVE_DIR, icon["file"])

    if not os.path.exists(src_path):
        raise SystemExit("missing pristine original: %s" % src_path)

    src = Image.open(src_path).convert("RGBA")
    tip_x, tip_y = find_tip(src, icon["anchor"])
    bbox = alpha_bbox(src)

    sx0, sy0, sx1, sy1 = bbox
    art_w, art_h = sx1 - sx0, sy1 - sy0

    if icon["crop"]:
        n = icon["crop"]
        # Window anchored on the tip, extending toward the art's mass.
        if icon["anchor"] == "topright":
            sx0 = max(sx0, tip_x - n + 1)
            sx1 = min(src.width, sx0 + n)
            sx0 = max(0, sx1 - n)
        else:
            sx0 = max(0, min(sx0, src.width - 1))
            sx1 = min(src.width, sx0 + n)
        sy0 = max(0, min(sy0, src.height - 1))
        sy1 = min(src.height, sy0 + n)
        art_w, art_h = sx1 - sx0, sy1 - sy0

    # Fit into a padded canvas, centred. The hotspot is measured off the result, so the
    # tip does not need to sit at a fixed canvas point.
    #
    # `art_size` decouples the ARTWORK scale from the CANVAS size. A big canvas keeps the OS on
    # the crisp software-cursor path; a small art_size then makes the cursor itself small. Those
    # were never the same knob, which is why shrinking the whole texture only ever traded
    # "too big" against "too blurry".
    fit_size = art_size if art_size > 0 else final_size
    pad = max(2, round(fit_size * 0.05))
    inner = fit_size - 2 * pad
    scale = min(inner / art_w, inner / art_h)
    draw_w = max(1, round(art_w * scale))
    draw_h = max(1, round(art_h * scale))
    dest_x = (final_size - draw_w) // 2
    dest_y = (final_size - draw_h) // 2

    final = alpha_weighted_resize(
        src, (sx0, sy0, sx1, sy1), (dest_x, dest_y, draw_w, draw_h), final_size
    )
    final.save(dst_path, "PNG")

    # Measure the tip in the FINISHED image: resampling can move it a pixel or two.
    fx, fy = find_tip(final, icon["anchor"])
    fbbox = alpha_bbox(final)
    if fbbox is None:
        raise SystemExit("%s produced NO opaque pixels -- art was crushed" % icon["file"])

    fpx = final.load()
    opaque = sum(
        1
        for y in range(final_size)
        for x in range(final_size)
        if fpx[x, y][3] >= ALPHA_THRESHOLD
    )

    return {
        "icon": icon,
        "src_box": (sx0, sy0, sx1, sy1),
        "art_w": art_w,
        "art_h": art_h,
        "draw": (draw_w, draw_h),
        "tip_png": (fx, fy),
        # Cursor.SetCursor measures the hotspot from the texture's TOP-LEFT, and the PNG is
        # stored top-down, so the measured PNG y is already the hotspot y. Do not mirror it.
        "hotspot": (fx, fy),
        "bbox": fbbox,
        "opaque": opaque,
        "preview": ascii_preview(final),
    }


PROFILE_BASE = os.path.join(
    REPO, "Assets", "01_Game", "01_Core", "Cursor", "Resources", "DefaultCursorProfile.asset"
)

# The CursorProfile SCRIPT's guid, which m_Script must reference. Do NOT take this from
# DefaultCursorProfile.asset.meta -- that guid identifies the *asset*, not the class, and using
# it makes Unity silently fail to load the generated profile (LoadAssetAtPath returns null).
PROFILE_SCRIPT_PATH = os.path.join(
    REPO, "Assets", "01_Game", "01_Core", "Cursor", "CursorProfile.cs"
)

# A ScriptableObject asset needs its .meta to point at the root object, or Unity imports the
# file but exposes no main asset -- which is exactly how the first generated profiles failed.
SCRIPTABLE_OBJECT_FILE_ID = 11400000

# Where --series writes its size variants. Each size is 2 textures + 1 profile, all under
# Resources so CursorManager can swap them at runtime with no scene wiring.
SERIES_ROOT = os.path.join(REPO, "Assets", "01_Game", "01_Core", "Cursor", "Resources", "CursorSizes")

PROFILE_TEMPLATE = """%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_GameObject: {{fileID: 0}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {script_guid}, type: 3}}
  m_Name: {name}
  m_EditorClassIdentifier: Zombera.Runtime::Zombera.Systems.CursorProfile
  enableRuntimeHotspotCalibration: {calibration}
  runtimeCalibrationStepPixels: 1
  runtimeCalibrationFastStepPixels: 5
  defaultHotspotOffsetX: 0
  defaultHotspotOffsetY: 0
  attackHotspotOffsetX: 0
  attackHotspotOffsetY: 0
  autoDetectAlphaThreshold: 0.2
  icons:
  - Intent: 0
    Texture: {{fileID: 2800000, guid: {default_guid}, type: 3}}
    Hotspot: {{x: {default_x}, y: {default_y}}}
    AutoCenterWhenUnset: 0
    AutoDetectWhenUnset: 1
    AutoAnchor: 0
  - Intent: 1
    Texture: {{fileID: 2800000, guid: {attack_guid}, type: 3}}
    Hotspot: {{x: {attack_x}, y: {attack_y}}}
    AutoCenterWhenUnset: 0
    AutoDetectWhenUnset: 1
    AutoAnchor: 1
"""

def patch_texture_meta(asset_path: str) -> None:
    """
    Force two cursor-critical import settings on a generated PNG.

    * `npotScale: 0` (None). Unity's default rounds NPOT textures up to a power of two, so a
      43px cursor silently imports as 64px and the size sweep stops being the sizes requested.
    * `filterMode: 0` (Point). Bilinear cannot help a 1:1 cursor and guarantees blur the moment
      anything scales it, which is half of what made the original pointers look wrong.
    """
    meta = asset_path + ".meta"
    if not os.path.exists(meta):
        return

    with open(meta, "r", encoding="utf-8", newline="") as fh:
        text = fh.read()
    newline = "\r\n" if "\r\n" in text else "\n"
    lines = text.splitlines()

    out = []
    for line in lines:
        s = line.strip()
        indent = line[:len(line) - len(line.lstrip())]
        if s.startswith("npotScale:"):
            line = indent + "npotScale: 0"
        elif s.startswith("filterMode:"):
            line = indent + "filterMode: 0"
        out.append(line)

    with open(meta, "w", encoding="utf-8", newline="") as fh:
        fh.write(newline.join(out) + newline)


def read_guid(asset_path: str) -> str:
    """GUID from the sibling .meta, which is what the profile binds to."""
    with open(asset_path + ".meta", "r", encoding="utf-8") as fh:
        for line in fh:
            if line.startswith("guid:"):
                return line.split(":", 1)[1].strip()
    raise SystemExit("no guid in %s.meta" % asset_path)


def read_profile_script_guid() -> str:
    """
    GUID of the CursorProfile class, for m_Script in generated profiles.

    The lab tree has no .cs.meta files, so fall back to the m_Script guid already stored in an
    existing profile. That is the class guid those assets bind to; inventing a new one would
    break every profile.
    """
    if os.path.exists(PROFILE_SCRIPT_PATH + ".meta"):
        return read_guid(PROFILE_SCRIPT_PATH)

    candidates = [PROFILE_PATH]
    if os.path.isdir(SERIES_ROOT):
        for root, _dirs, files in os.walk(SERIES_ROOT):
            for name in files:
                if name.endswith(".asset"):
                    candidates.append(os.path.join(root, name))

    for candidate in candidates:
        if not os.path.exists(candidate):
            continue
        with open(candidate, "r", encoding="utf-8") as fh:
            match = re.search(r"m_Script: \{fileID: 11500000, guid: ([0-9a-f]+)", fh.read())
        if match:
            return match.group(1)

    raise SystemExit("no CursorProfile.cs.meta and no profile asset carrying the class guid")


def patch_meta_main_object(asset_path: str) -> None:
    """
    Point the asset's .meta at its root object.

    Unity auto-generates `mainObjectFileID: 0` for a .asset file it did not itself create, and
    with 0 the file imports but exposes NO main asset: AssetDatabase.LoadAssetAtPath returns
    null and Resources.Load finds nothing, with no error anywhere. Force the ScriptableObject
    root id instead.
    """
    meta = asset_path + ".meta"
    if not os.path.exists(meta):
        return

    with open(meta, "r", encoding="utf-8", newline="") as fh:
        text = fh.read()
    newline = "\r\n" if "\r\n" in text else "\n"

    if "mainObjectFileID: %d" % SCRIPTABLE_OBJECT_FILE_ID in text:
        return

    if "mainObjectFileID:" in text:
        lines = []
        for line in text.splitlines():
            if line.strip().startswith("mainObjectFileID:"):
                line = "  mainObjectFileID: %d" % SCRIPTABLE_OBJECT_FILE_ID
            lines.append(line)
        text = newline.join(lines) + newline
    else:
        text = text.replace("NativeFormatImporter:",
                            "NativeFormatImporter:" + newline
                            + "  mainObjectFileID: %d" % SCRIPTABLE_OBJECT_FILE_ID)

    with open(meta, "w", encoding="utf-8", newline="") as fh:
        fh.write(text)


def write_size_profile(profile_path, name, hotspots, size, calibration=True):
    """Emit a CursorProfile asset bound to the size-N textures."""
    script_guid = read_profile_script_guid()
    default_guid = read_guid(os.path.join(os.path.dirname(profile_path), "cursor_default.png"))
    attack_guid = read_guid(os.path.join(os.path.dirname(profile_path), "cursor_sword.png"))

    newline = "\n"
    if os.path.exists(profile_path):
        with open(profile_path, "r", encoding="utf-8", newline="") as fh:
            newline = "\r\n" if "\r\n" in fh.read() else "\n"

    text = PROFILE_TEMPLATE.format(
        script_guid=script_guid,
        name=name,
        calibration="1" if calibration else "0",
        default_guid=default_guid,
        attack_guid=attack_guid,
        default_x=hotspots["default"][0], default_y=hotspots["default"][1],
        attack_x=hotspots["attack"][0], attack_y=hotspots["attack"][1],
    )
    if newline != "\n":
        text = text.replace("\n", newline)

    with open(profile_path, "w", encoding="utf-8", newline="") as fh:
        fh.write(text)

    patch_meta_main_object(profile_path)


def build_series(sizes) -> int:
    """
    Emit one folder per size under Resources/CursorSizes, each with both textures and a
    CursorProfile bound to them. CursorManager cycles these at runtime with - / = so the
    correct size can be found by eye instead of by guessing at DPI maths.

    Hotspots are measured per size off that size's own art, so alignment holds at every size.
    """
    print("=" * 72)
    print("cursor size series")
    print("=" * 72)

    manifest = []
    for size in sizes:
        if size < 8 or size > 256:
            raise SystemExit("size %d out of range 8..256" % size)

        out_dir = os.path.join(SERIES_ROOT, "%d" % size)
        os.makedirs(out_dir, exist_ok=True)

        hotspots = {}
        for icon in ICONS:
            r = build(icon, size, out_dir=out_dir)
            key = "attack" if icon["anchor"] == "topright" else "default"
            hotspots[key] = r["hotspot"]
            pct = 100.0 * r["opaque"] / (size * size)
            print("  %3dpx %-14s hotspot=(%2d,%2d)  %dx%d art  %.1f%% ink"
                  % (size, key, r["hotspot"][0], r["hotspot"][1],
                     r["bbox"][2] - r["bbox"][0], r["bbox"][3] - r["bbox"][1], pct))

        # Load-bearing: a .meta only exists after Unity imports the PNG, and the profile
        # binds by GUID. So on the first run the profiles cannot be written yet.
        if not os.path.exists(os.path.join(out_dir, "cursor_default.png.meta")):
            print("      -> textures written; .meta not imported yet, profile deferred")
            manifest.append((size, None, None))
            continue

        # Must run before the profile is written: the profile stores hotspots in the texture's
        # pixel space, and npotScale can still change that if it is not pinned first.
        patch_texture_meta(os.path.join(out_dir, "cursor_default.png"))
        patch_texture_meta(os.path.join(out_dir, "cursor_sword.png"))

        write_size_profile(
            os.path.join(out_dir, "CursorProfile%d.asset" % size),
            "CursorProfile%d" % size, hotspots, size)
        manifest.append((size, hotspots["default"], hotspots["attack"]))
        print("      -> CursorProfile%d.asset written" % size)

    print()
    blocked = [s for s, d, _ in manifest if d is None]
    if blocked:
        print("Run again after Unity imports (or call assets-refresh) to write the profiles for: %s"
              % ", ".join(str(s) for s in blocked))
    else:
        print("All profile assets written. Now re-run with no arguments (or --size N) to make <N>px")
        print("the default, and use - / = in play mode to cycle.")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--size", type=int, default=DEFAULT_FINAL_SIZE,
                        help="cursor texture edge in px (default %d)" % DEFAULT_FINAL_SIZE)
    parser.add_argument("--no-preview", action="store_true", help="skip the ASCII previews")
    parser.add_argument("--write-profile", action="store_true",
                        help="also rewrite Hotspot values in DefaultCursorProfile.asset "
                             "(offsets are preserved; they are the eye-calibrated correction)")
    parser.add_argument("--zero-offsets", action="store_true",
                        help="with --write-profile, also zero the four hotspot offsets")
    parser.add_argument("--art-size", type=int, default=0,
                        help="edge for the ARTWORK inside the canvas (defaults to --size). Use a big "
                             "--size with a small --art-size to stay on the crisp software-cursor "
                             "path while keeping the cursor small.")
    parser.add_argument("--series", type=str, default="",
                        help="emit a size series, e.g. 16,24,32,43,48,64,96, into Resources/CursorSizes")
    args = parser.parse_args()

    if args.series:
        return build_series([int(s) for s in args.series.split(",") if s.strip()])

    final_size = args.size
    if final_size < 8 or final_size > 2048:
        raise SystemExit("--size (canvas) must be between 8 and 2048")
    if args.art_size and (args.art_size < 8 or args.art_size > args.size):
        raise SystemExit("--art-size must be between 8 and --size")

    results = []
    for icon in ICONS:
        results.append(build(icon, final_size, art_size=args.art_size))

    print("=" * 72)
    print("cursor texture size: %dx%d" % (final_size, final_size))
    print("=" * 72)
    for r in results:
        pct = 100.0 * r["opaque"] / (final_size * final_size)
        print("%s  [%s]" % (r["icon"]["file"], r["icon"]["label"]))
        print("    source window %s  (%dx%d)  -> drawn %dx%d on %dx%d"
              % (r["src_box"], r["art_w"], r["art_h"], r["draw"][0], r["draw"][1],
                 final_size, final_size))
        print("    tip in PNG coords (%d,%d) from TOP" % r["tip_png"])
        print("    result alpha bbox %s   opaque=%d (%.1f%% ink)"
              % (r["bbox"], r["opaque"], pct))
        print("    HOTSPOT (Unity top-left origin) = x:%d y:%d"
              % (r["hotspot"][0], r["hotspot"][1]))
        print("=" * 72)

    print()
    print("Set these in Assets/01_Game/01_Core/Cursor/Resources/DefaultCursorProfile.asset")
    print("(icons[] Hotspot, and keep every defaultHotspotOffset*/attackHotspotOffset* at 0):")
    for r in results:
        print("  %-28s Hotspot {x: %d, y: %d}"
              % (r["icon"]["label"], r["hotspot"][0], r["hotspot"][1]))

    if args.write_profile:
        write_profile(results, zero_offsets=args.zero_offsets)

    if not args.no_preview:
        print()
        for r in results:
            print("%s -- %dx%d" % (r["icon"]["label"], final_size, final_size))
            print(r["preview"])
            print("    (#=alpha>=200  +=>=100  .=>=51)")
            print()

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
