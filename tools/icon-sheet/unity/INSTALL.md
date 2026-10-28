# HUD preview — install and run

Everything here is staged outside `Assets/`. Copy it in by hand during the booked slot: the editor is
shared, and a new `.cs` under `Assets/` triggers a recompile for every other session.

## Files and destinations

| Staged file | Copy to | Notes |
|---|---|---|
| `Assets/Editor/HudPreview/HudPreviewSpriteCutter.cs` | `Assets/Editor/HudPreview/HudPreviewSpriteCutter.cs` | primary; new folder |
| `Assets/Editor/HudPreview/HudPreviewSpriteCutter.Publish.cs` | `Assets/Editor/HudPreview/HudPreviewSpriteCutter.Publish.cs` | partial; rects, sprites, naming, verification |
| `Assets/Editor/HudPreview/HudPreviewSpriteCutter.Import.cs` | `Assets/Editor/HudPreview/HudPreviewSpriteCutter.Import.cs` | partial; backdrop and the two import batches |
| `Assets/Editor/HudPreview/HudPreviewSheets.cs` | `Assets/Editor/HudPreview/HudPreviewSheets.cs` | manifest reader and `sheets.json` wrappers |
| `Assets/Editor/HudPreview/HudPreviewBuilder.cs` | `Assets/Editor/HudPreview/HudPreviewBuilder.cs` | primary; lifecycle, groups, layout files, canvas |
| `Assets/Editor/HudPreview/HudPreviewBuilder.Anchors.cs` | `Assets/Editor/HudPreview/HudPreviewBuilder.Anchors.cs` | partial; anchor table and RectTransform placement |
| `Assets/Editor/HudPreview/HudPreviewBuilder.Elements.cs` | `Assets/Editor/HudPreview/HudPreviewBuilder.Elements.cs` | partial; element kinds, images, grouping |
| `Assets/Editor/HudPreview/HudPreviewBuilder.Gap.cs` | `Assets/Editor/HudPreview/HudPreviewBuilder.Gap.cs` | partial; magenta 2 px gap marker and label |
| `Assets/Editor/HudPreview/HudPreviewBuilder.Layout.cs` | `Assets/Editor/HudPreview/HudPreviewBuilder.Layout.cs` | partial; the JsonUtility spec classes |
| `Assets/Editor/HudPreview/HudPreviewBuilder.Text.cs` | `Assets/Editor/HudPreview/HudPreviewBuilder.Text.cs` | partial; TMP face, size, colour, alignment |
| `Assets/Editor/HudPreview/HudPreviewCapture.cs` | `Assets/Editor/HudPreview/HudPreviewCapture.cs` | resolution parameter, two renders, dialogue render |
| `Assets/Editor/HudPreview/HudPreviewPaths.cs` | `Assets/Editor/HudPreview/HudPreviewPaths.cs` | paths, sizes, layer |
| `AgentScripts/hud-preview/HudPreviewRun.cs` | `AgentScripts/hud-preview/HudPreviewRun.cs` | outside `Assets/`, no recompile |

Destination folder: **`Assets/Editor/HudPreview/`**. It sits under the nearest `Assets/Editor/Zombera.Editor.asmdef`,
which has no nested asmdef, so it compiles into the **`Zombera.Editor`** assembly — the same one that owns
`Assets/Editor/CharacterCreatorUI` (where `CharacterCreatorAtlasSlicer` and `CharacterCreatorIconExtractor` live).

No scene, prefab, `Packages/`, `ProjectSettings/` or existing asset is touched by the copy. The tool writes
only these runtime outputs:

- `artifacts/icon-sheet/sheets/<stem>/unity-rects.json` (one per sheet)
- `Assets/02_Shared/Art/UI/HudPreview/Sprites/*.png` (created, then imported)
- `Assets/02_Shared/Prefabs/Systems/UI/HudPreview/HudPreviewCanvas.prefab` (created; contains both HUD and Dialogue)
- `artifacts/icon-sheet/unity_render.png` (created, 1672x940)
- `artifacts/icon-sheet/unity_render_1920x1080.png` (created, 1920x1080)
- `artifacts/icon-sheet/unity_dialogue.png` (created, 1672x940, Dialogue group active)

## Before running

1. `tools/icon-sheet/sheets.json` must list all six sheets, each with `path`, `stem`, `prefix`, and either its
   inline `names` map or a `namesFile`; `Icon_Sheet` also carries `subrectsFile`.
2. The six source PNGs and the matching offline cuts under `artifacts/icon-sheet/sheets/<stem>/rects.json` must exist.
   `Backdrop_World.png` is read from `artifacts/icon-sheet/named_all/`, falling back to
   `artifacts/icon-sheet/named/`.
3. `tools/icon-sheet/hud_layout.json` must exist. `tools/icon-sheet/dialogue_layout.json` is optional; when it
   exists it uses the same schema and its elements become the `Dialogue` group.
4. Copy the thirteen files above, then let Unity finish the script recompile. `run_script` resolves the types
   from the compiled `Zombera.Editor` assembly, so a half-finished compile reports a missing type.

## Commands, in order

Bare commands, one per line, with no `cd`, `&&` or pipes. The project path is written in Bash form
(`A:/Zombera`); the same lines work unchanged in PowerShell.

```
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.Cut --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.Build --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.Capture --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.CaptureDialogue --project-path A:/Zombera
```

`HudPreviewRun.Build` builds the canvas and saves the prefab; it does not leave the canvas in the open
scene and does not dirty it. `HudPreviewRun.Capture` writes both the 1672x940 and the 1920x1080 PNG;
`HudPreviewRun.CaptureDialogue` writes the dialogue PNG with the group switched on. To cut, build and capture
in one call instead (Cut first, so the sprites exist):

```
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.All --project-path A:/Zombera
```

## What each step does

- **Cut** reads every sheet in `tools/icon-sheet/sheets.json` from disk, runs
  `CharacterCreatorAtlasSlicer.Measure` on each, writes `artifacts/icon-sheet/sheets/<stem>/unity-rects.json`,
  and writes **every tile Measure finds**: a named tile becomes `<prefix><Name>`, an unnamed one becomes
  `<prefix><stem>_###` (three digits, zero padded). `Icon_Sheet`'s subrects are written unprefixed under
  their own names. A duplicate sprite name aborts the run. All ~400 PNGs are imported in one
  `AssetDatabase.StartAssetEditing`/`StopAssetEditing` batch, then configured as single uncompressed
  Sprites (Bilinear, Clamp, mipmaps off, alpha is transparency, no border) in a second batch. After every sheet is cut, each name in the manifest's top-level `derived` list is copied from `artifacts/icon-sheet/named_all/` (falling back to `artifacts/icon-sheet/named/`), overriding a same-named cut sprite; a derived file missing on disk is an error. Each sheet is compared index-by-index against its offline `rects.json`;
  the report gives its tiles, sprites written, and `rects match yes/no` with the first mismatch.
- **Build** reads `tools/icon-sheet/hud_layout.json` (and `dialogue_layout.json` when present) with `JsonUtility`,
  creates `HudPreviewCanvas` (CanvasScaler ScaleWithScreenSize 1672x940, **match 1.0 = match height**,
  GraphicRaycaster), one full-stretch child per group in Backdrop/TopBar/BottomBar/Cards/Dialogue order, and an
  element per spec. The match-height scaler follows the offline resolver's `s = H/940`, so height is exact and
  width absorbs the aspect difference.
- **Anchors** are per element; missing means `TL`. Corner/edge placements keep pivot `(0.5,0.5)` and
  `sizeDelta = (w,h)`, with `anchoredPosition` = element centre minus the anchor point (design px, y flipped):
  - `TL` anchors `(0,1)`/`(0,1)`, anchoredPosition `(x+w/2, -(y+h/2))`
  - `TR` anchors `(1,1)`/`(1,1)`, anchoredPosition `(x+w/2-1672, -(y+h/2))`
  - `BL` anchors `(0,0)`/`(0,0)`, anchoredPosition `(x+w/2, 940-(y+h/2))`
  - `BR` anchors `(1,0)`/`(1,0)`, anchoredPosition `(x+w/2-1672, 940-(y+h/2))`
  - `T` anchors `(0.5,1)`/`(0.5,1)`, anchoredPosition `(x+w/2-836, -(y+h/2))`
  - `B` anchors `(0.5,0)`/`(0.5,0)`, anchoredPosition `(x+w/2-836, 940-(y+h/2))`
  - `TS` anchors `(0,1)`/`(1,1)`, offsetMin `(x, -(y+h))`, offsetMax `(-(1672-(x+w)), -y)`
  - `BS` anchors `(0,0)`/`(1,0)`, offsetMin `(x, 940-(y+h))`, offsetMax `(-(1672-(x+w)), 940-y)`
  - `FILL` anchors `(0,0)`/`(1,1)`, offsetMin `(x, 940-(y+h))`, offsetMax `(-(1672-(x+w)), -y)`
  Rotation still applies on every anchor (`localEulerAngles.z = rot`).
- **Element kinds** are decided in one place. A non-empty `gap` is a **GAP**: no sprite lookup, a magenta
  `#FF00FF` 2 px outline made of four thin Images, and a `TextMeshProUGUI` label carrying the `gap` text in
  magenta at fontSize 12, so missing art is visible in the capture. A non-empty `text` (without `gap`) is a
  TEXT element: `TextMeshProUGUI` on the same rect and rotation, carrying `text`, `fontSize` (design px),
  `color` as the text colour, `align` (`left`/`center`/`right`, always vertically centred) and `bold`; wrapping
  is off, overflow is Overflow and it takes no raycasts. Its face is LiberationSans SDF from
  `Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset`, assigned through `m_fontAsset`
  on a `SerializedObject` so the duplicate TMP type identities cannot make the load silently return null.
  Everything else is an Image, with a Button (transition None) where `button` is true.
- **Dialogue** is read from `tools/icon-sheet/dialogue_layout.json` when present, using the same schema. Its
  elements are added to a fifth `Dialogue` group after Cards and ordered by `order`; the group is saved
  **inactive** so the default prefab shows the HUD alone. `HudPreviewCapture.CaptureDialogue` activates it on
  the instance for one render. The prefab is created in a new empty additive scene, saved to
  `Assets/02_Shared/Prefabs/Systems/UI/HudPreview/HudPreviewCanvas.prefab`, then that scene is closed without
  saving and the previously active scene is restored — the open scene is never modified or dirtied.
- **Capture** opens a new empty scene additively, instantiates the prefab there, renders it with a camera that
  clears to black and draws only the UI layer, writes the PNG, then closes the scene without saving and restores
  the previously active scene. `Capture` with no arguments writes BOTH standard renders; with an explicit path or
  resolution it renders that one image. `CaptureAll` writes 1672x940 to `unity_render.png` and 1920x1080 to
  `unity_render_1920x1080.png` in one call. The RenderTexture size IS the screen: CanvasScaler reads it as the
  display and, with match 1.0, applies `s = H/940`. `CaptureDialogue` renders at 1672x940 to
  `artifacts/icon-sheet/unity_dialogue.png` with the Dialogue group active. No capture ever saves a scene or marks
  the open scene dirty.

A missing sprite, an unreadable colour, an unknown group, an unknown anchor, an unknown `align`, a non-positive
`fontSize`, a missing font asset, or a tile index outside the cut is reported as an error in that step's summary;
it is never skipped silently. A missing sheet, layout, manifest or prefab is a thrown error, so a step cannot
report success without its input. A duplicate sprite name is also a thrown error.
