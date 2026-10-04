# Cursor Art

The pointer sprites are hardware cursors applied with `Cursor.SetCursor(..., CursorMode.Auto)` from
`Assets/01_Game/01_Core/Cursor/Resources/DefaultCursorProfile.asset`.

**Every aiming system reads the raw mouse position** (`CursorService.TryGetGameplayPointerScreenPosition`
→ `Mouse.current.position`), and so does `MouseClickPulseOverlay`'s green click flash. A cursor hotspot
only moves the *sprite*; it never moves the click point. So the green flash is always at the true click
position, and **a misaligned pointer means the sprite is wrong, not the flash**. That framing is what
eventually located the real bug after several wrong guesses.

Rebuild the art with `scripts/build_cursors.py` (Pillow). It reads only the pristine originals from
`artifacts/cursor-art-original/`, so it is idempotent, and it measures each hotspot off the *finished*
image rather than predicting it. `--write-profile` also rewrites the hotspots and zeroes the offsets in
the profile asset — hand-transcribing those values is the step that produced wrong hotspots here.

```powershell
python scripts\build_cursors.py --size 43 --no-preview --write-profile
powershell -File scripts\Rebuild-CursorArt.ps1 -Status   # inspect only
```

## A cursor texture is a SCREEN-SPACE asset

One texture pixel is one physical screen pixel. Two consequences, both of which cost real time:

- **Size it to what you want on screen, then compensate for DPI.** This display reports
  `Screen.dpi = 144` on a 1920×1080 screen — 150% Windows scaling — and Windows multiplies the cursor
  texture by that factor. Windows asks for `CursorBaseSize=64` (`HKCU\Control Panel\Cursors`, with
  `CursorSize=3` in `HKCU\Software\Microsoft\Accessibility`), so a 64px texture renders at ~96 physical
  px and reads as far too large. **The working value here is 43 ≈ 64 / 1.5.** Tune with `--size`; the
  hotspot follows automatically.
- **Oversized textures silently fall back to a software cursor that ignores the hotspot.** That is why
  the original 1024×1024 art could never be aligned by tuning offsets, and why the `−677` hand-tuned
  `attackHotspotOffsetX` never did anything useful.
- **Set `filterMode: 0` (Point) in the `.png.meta`.** Bilinear cannot help a 1:1 cursor and guarantees
  blur the moment anything scales it. Filter mode lives in the `.meta`, not in the profile.

Sizing history, so it isn't re-litigated: 1024 (original) → 128 ("largest legal texture" — wrong idea,
rendered ~4× normal) → 32 (roughly right size, but Windows upscaled it 2× because it asks for 64, which
is what caused the blur) → **43** (DPI-compensated, matched to the request).

## Two traps, one in the code and one in the tooling

- **`CursorHotspotResolver.TryResolveOpaqueAnchorHotspot` has an inverted Y.** It indexes
  `GetPixels32()` as bottom-up, but this project's array comes back **top-down** — proved by scanning one
  texture both ways: the same search scores **761** under `x+y` and **589** under `x+yImg`, and a
  `TopLeft` anchor *must* win at the top-left. Every auto-detected hotspot is therefore Y-mirrored, which
  put the arrow's anchor on its bottom-left and the sword's on its lower body rather than the tip. The
  profile works around this by carrying **explicit** `Hotspot` values, which `Resolve` returns early; do
  not clear them, and do not trust `AutoDetectWhenUnset` until the flip is fixed.
- **Downscale with an alpha-weighted box filter, never GDI+ `DrawImage`.** Straight RGBA averaging over
  large transparent margins drags alpha below the 51 threshold and thin art disappears completely: a
  140×140 sword crop with 16,447 non-zero-alpha pixels came back from a 32×32 `DrawImage` with
  `maxAlpha=0` — a completely blank cursor. `build_cursors.py` premultiplies by alpha and divides by
  accumulated weight instead.

Two lesser traps also cost a cycle each: `Graphics.DrawImage(Image, Rectangle, Rectangle, GraphicsUnit)`
needs source and destination rects to **differ in size** or it is a 1:1 copy rather than a resample; and
positioning the art from the tip's "room" instead of the art's own edge draws it entirely off-canvas.

## The art is gitignored, except `Cursors/`

`.gitignore` excludes `Assets/02_Shared/Art/` **per child directory** rather than as a whole tree. That
detail is load-bearing: git prunes an excluded directory and never descends into it, so a `!` negation
for a file inside it can never match — the first attempt at this silently did nothing. It matters
because the profile binds to the art by **GUID**, which lives only in the `.meta`; with the whole tree
ignored, a fresh clone gets cursor icons that resolve to nothing.

## Finding the right size: `-` / `=` in play mode

Because Windows rescales a cursor texture to whatever the accessibility slider asks for, the
correct texture size is not derivable from DPI maths — it has to be looked at. So the sizes ship
as a series and are switchable live.

- `scripts/build_cursors.py --series 16,24,32,43,48,64,96` writes, per size, both textures plus a
  `CursorProfile<N>.asset` into `Assets/01_Game/01_Core/Cursor/Resources/CursorSizes/<N>/`.
- In play mode **`-` steps smaller and `=` steps larger**, logging `[CursorSize] <N>px`. Once the
  right one is found, bake it: `python scripts/build_cursors.py --size <N> --write-profile`.
- Each size's hotspots are measured on that size's own art, so alignment holds at every step.

**Three asset-generation traps, all of which fail silently:**

- **`mainObjectFileID` must be `11400000`.** Unity auto-generates `mainObjectFileID: 0` for a
  `.asset` file it did not create itself, and with `0` the file imports but exposes **no main
  asset** — `AssetDatabase.LoadAssetAtPath` returns null, `Resources.Load` finds nothing, and
  `Resources.LoadAll` omits it. No error is logged anywhere. `patch_meta_main_object` fixes it.
- **`m_Script` must reference the `CursorProfile` *class* guid** (`CursorProfile.cs.meta`), not
  the guid from `DefaultCursorProfile.asset.meta` — that one identifies the *asset*, and using it
  produces a profile that loads as a bare MonoBehaviour.
- **`nPOTScale` must be `0` and `filterMode` `0`.** Unity's defaults round NPOT textures up to a
  power of two (a 43px cursor imports as 64px, so a size sweep stops being the sizes requested)
  and filter bilinearly. `scripts/fix_cursor_meta.py` rewrites the metas, preserving GUIDs by
  reading them back out of the profiles — a regenerated meta with a fresh GUID would leave the
  profile pointing at nothing.

## If it is still wrong

Match the DPI-compensated size first. If the pointer is *still* misaligned or blurry after that, the
remaining answer is a **software cursor**: hide the OS cursor and draw the sprite at the mouse position
the way `MouseClickPulseOverlay` already draws its pulse. That is immune to the entire DPI class of
problem by construction, at the cost of one frame of cursor latency.

Two pieces of evidence to gather before choosing that path, because they distinguish a size mismatch
from a hotspot one and neither is visible from the scripts:

1. Is our cursor **bigger or smaller** than the Windows desktop pointer?
2. Is the tip landing **above/below/left/right** of the green flash?

Also worth knowing: `enableRuntimeHotspotCalibration: 1` is set, so the in-game nudge keys can overwrite
the profile's hotspot values at runtime, and `Screen.width/height` reports the **Game View** size rather
than the display (it has been observed as both 1920×1080 and 640×480 in the same session), so it is not
a reliable basis for cursor sizing.
