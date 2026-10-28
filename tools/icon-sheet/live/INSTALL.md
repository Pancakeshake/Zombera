# v3 HUD skin — install and run

Everything here is **staged**. Nothing has been applied: the prefab, the scenes, `Assets/`, `AgentScripts/`,
`Packages/` and `ProjectSettings/` are untouched. The shared Unity editor is open, so the `.cs` files are
copied in only during the booked slot.

## Files and destinations

| Staged file | Copy to / action | Notes |
|---|---|---|
| `tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.cs` | primary; entry points, report, backup |
| `…/WorldHudV3Skin.Spec.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.Spec.cs` | layout JSON shape + patch context |
| `…/WorldHudV3Skin.Layout.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.Layout.cs` | RectTransform / LayoutElement / HLG writes |
| `…/WorldHudV3Skin.Fields.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.Fields.cs` | Image, TMP, Button, SerializedObject fields |
| `…/WorldHudV3Skin.Nodes.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.Nodes.cs` | find-or-create for the 14 new nodes |
| `…/WorldHudV3Skin.Mapping.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.Mapping.cs` | the v3 element → node table |
| `…/WorldHudV3Skin.Cards.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.Cards.cs` | authors Portrait_5..8, the Interior/Silhouette draw order, chips/pluses |
| `…/WorldHudV3Skin.Verify.cs` | `Assets/Editor/HudPreview/WorldHudV3Skin.Verify.cs` | re-reads the saved prefab |
| `…/WorldHudV3Capture.cs` | `Assets/Editor/HudPreview/WorldHudV3Capture.cs` | **new**: live-HUD capture into a throwaway additive scene |
| `tools/icon-sheet/unity/Assets/Editor/HudPreview/HudPreviewBuilder.Gap.cs` | `Assets/Editor/HudPreview/HudPreviewBuilder.Gap.cs` | **replaces the installed copy**; the gap/slot rebuild |
| `tools/icon-sheet/unity/AgentScripts/hud-preview/HudPreviewRun.cs` | `AgentScripts/hud-preview/HudPreviewRun.cs` | outside `Assets/`; Cut/Build/Capture forwarders |
| `tools/icon-sheet/live/AgentScripts/hud-preview/WorldHudV3Run.cs` | `AgentScripts/hud-preview/WorldHudV3Run.cs` | outside `Assets/`; DryRun/Apply/CaptureLive |
| `tools/icon-sheet/live/patches/HudTopBarLayoutTests.patch` | `git apply` at repo root | test expected values |
| `…/HudBottomBarControlsTests.patch` | `git apply` at repo root | test expected values |
| `…/HudSquadTabArtTests.patch` | `git apply` at repo root | resolves the bottom strip by path |
| `…/HudDayNightArtTests.patch` | `git apply` at repo root | clock plate path |
| `…/HudFormationArtTests.patch` | `git apply` at repo root | formation art + sizes |
| `tools/icon-sheet/live/mapping.md`, `tests.md`, `dryrun_offline.py`, `preview_live.py` | keep in `tools/` | reference only; not copied |

Destination folder: **`Assets/Editor/HudPreview/`**. It sits under `Assets/Editor/Zombera.Editor.asmdef`,
so the files compile into **`Zombera.Editor`** (the same assembly as `WorldHudPrefabAsset` and the other
`WorldHud*Art` tools). The staged types are prefixed `WorldHudV3…` / `PatchContext` so they cannot collide
with `HudPreviewBuilder`'s `HudElement` / `HudDesign`.

The tool writes only:

- `artifacts/icon-sheet/live/dryrun_unity.txt` (DryRun)
- `artifacts/icon-sheet/live/apply.txt` (Apply)
- `artifacts/icon-sheet/live/WorldHUDCanvas.prefab.bak` (Apply, **before** saving)
- `Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab` (Apply only)
- `artifacts/icon-sheet/live/unity_live_1920x1080.png` (CaptureLive)

It never opens or saves `World.unity` or `Quick Play.unity`, and it never runs Unity from a script.

## Before running

1. The preview slot has published `Assets/02_Shared/Art/UI/HudPreview/Sprites/<sprite>.png` and Unity has
   imported them as **Sprites** (single, uncompressed is what the preview tool uses). The tool fails, and
   refuses to save, on any missing sprite — it does not skip one.
2. `Clock_Plate_Blank` is a **derived** sprite: `python tools\icon-sheet\derive_card_parts.py` writes it to
   `artifacts/icon-sheet/named_all/`, `sheets.json` lists it under `derived`, and `HudPreviewRun.Cut` copies
   it into `HudPreview/Sprites`. Run that Python step first if the file is not already there, or Cut fails
   on the missing derived sprite.
3. `tools/icon-sheet/hud_layout.json` is present. Anchors are read from it; the documented fallback applies
   only if a future spec omits `anchor`.
4. Copy the ten `.cs` files and the two run-script forwarders, then let Unity finish the recompile. A
   half-finished compile reports a missing type.

## Commands, in order

Bare commands, one per line, no `cd`, `&&` or pipes. `A:/Zombera` is the project path.

```
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.cs Assets/Editor/HudPreview/WorldHudV3Skin.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.Spec.cs Assets/Editor/HudPreview/WorldHudV3Skin.Spec.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.Layout.cs Assets/Editor/HudPreview/WorldHudV3Skin.Layout.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.Fields.cs Assets/Editor/HudPreview/WorldHudV3Skin.Fields.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.Nodes.cs Assets/Editor/HudPreview/WorldHudV3Skin.Nodes.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.Mapping.cs Assets/Editor/HudPreview/WorldHudV3Skin.Mapping.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.Cards.cs Assets/Editor/HudPreview/WorldHudV3Skin.Cards.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Skin.Verify.cs Assets/Editor/HudPreview/WorldHudV3Skin.Verify.cs -Force
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Capture.cs Assets/Editor/HudPreview/WorldHudV3Capture.cs -Force
Copy-Item tools/icon-sheet/unity/Assets/Editor/HudPreview/HudPreviewBuilder.Gap.cs Assets/Editor/HudPreview/HudPreviewBuilder.Gap.cs -Force
Copy-Item tools/icon-sheet/unity/AgentScripts/hud-preview/HudPreviewRun.cs AgentScripts/hud-preview/HudPreviewRun.cs -Force
Copy-Item tools/icon-sheet/live/AgentScripts/hud-preview/WorldHudV3Run.cs AgentScripts/hud-preview/WorldHudV3Run.cs -Force
unity recompile --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.Cut --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.Build --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.Capture --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudPreviewRun.cs --entry HudPreviewRun.CaptureDialogue --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/WorldHudV3Run.cs --entry WorldHudV3Run.DryRun --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/WorldHudV3Run.cs --entry WorldHudV3Run.Apply --project-path A:/Zombera
git apply tools/icon-sheet/live/patches/HudTopBarLayoutTests.patch
git apply tools/icon-sheet/live/patches/HudBottomBarControlsTests.patch
git apply tools/icon-sheet/live/patches/HudSquadTabArtTests.patch
git apply tools/icon-sheet/live/patches/HudDayNightArtTests.patch
git apply tools/icon-sheet/live/patches/HudFormationArtTests.patch
unity recompile --project-path A:/Zombera
unity command run_tests --project-path A:/Zombera -- --mode editor --filter Hud
unity command run_script --file AgentScripts/hud-preview/WorldHudV3Run.cs --entry WorldHudV3Run.CaptureLive --project-path A:/Zombera
unity command run_script --file AgentScripts/queue/EditorState.cs --entry EditorState.Run --project-path A:/Zombera
```

## Re-capture only

When the prefab is already applied and only the capture changed, copy the capture file, recompile, re-capture
and check the editor state. Bare commands, one per line.

```
Copy-Item tools/icon-sheet/live/Assets/Editor/HudPreview/WorldHudV3Capture.cs Assets/Editor/HudPreview/WorldHudV3Capture.cs -Force
unity recompile --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/WorldHudV3Run.cs --entry WorldHudV3Run.CaptureLive --project-path A:/Zombera
unity command run_script --file AgentScripts/queue/EditorState.cs --entry EditorState.Run --project-path A:/Zombera
```

## What each step does

- **Copy** is a byte copy of the staged files. `HudPreviewBuilder.Gap.cs` comes from the sibling
  `tools/icon-sheet/unity/` slot and **replaces** the installed copy; `HudPreviewRun.cs` is unchanged from
  that slot and is copied only so the Cut/Build/Capture entry points exist.
- **recompile** (first) imports the ten staged files into `Zombera.Editor`. Do this before any `run_script`;
  the entry points resolve `Zombera.Editor.HudPreview.WorldHudV3Skin` / `WorldHudV3Capture` from the
  compiled assembly, and a half-finished compile reports a missing type.
- **Cut** re-cuts every sheet in `tools/icon-sheet/sheets.json` into `HudPreview/Sprites` and copies the
  `derived` list — this is where `Clock_Plate_Blank` and the other derived sprites land. It is re-run even
  though the sprites exist because the derived list changed.
- **Build** rebuilds `HudPreviewCanvas.prefab` from the spec, so **Capture**/**CaptureDialogue** render the
  current preview canvas (1672x940 and 1920x1080, plus the Dialogue group). These keep the preview slots
  green; they are not the live HUD.
- **DryRun** loads `WorldHUDCanvas.prefab` with `PrefabUtility.LoadPrefabContents`, applies the mapping in
  memory (including authoring `Portrait_5..8` and finding/creating their children), writes
  `dryrun_unity.txt`, and calls `UnloadPrefabContents`. It does **not** save. Read the file: every line is
  `path | field | current -> v3`, then counts, blocking errors and open items.
- **Apply** runs the same mapping (including authoring `Portrait_5..8` and the nine card Interiors),
  refuses to save if any sprite or node is missing, writes the prefab text
  to `artifacts/icon-sheet/live/WorldHUDCanvas.prefab.bak`, then `PrefabUtility.SaveAsPrefabAsset`, then
  re-reads the saved asset and writes `apply.txt`. A second Apply reports **zero changes** and does not
  rewrite the prefab.
- **git apply** updates the five HUD test files' expected sprite names, paths, sizes and the bottom-strip
  lookup. It does not weaken an assertion: it updates the expected values to the v3 contract. All five were
  verified with `git apply --check` from `A:\Zombera` (see `_build/patch-checks.txt`).
- **recompile** (second) is required because the patches edit test sources; the test runner must not race a
  pending import.
- **run_tests** is the repo's working test entry point (`unity test` is the documented intent but is not
  proven here). `--filter` is a case-insensitive **partial** name match, so `Hud` selects the six
  `Hud*Tests` classes in `Assets/Tests/Editor/WorldSessionLoad` (`HudBottomBarControlsTests`,
  `HudDayNightArtTests`, `HudFormationArtTests`, `HudPortraitStripDefaultsTests`, `HudSquadTabArtTests`,
  `HudTopBarLayoutTests`). Everything after `--` is the package's own flags; `--project-path` stays before
  it. If the run is refused because an open scene is dirty, clear dirtiness in memory — never save the scene.
- **CaptureLive** instantiates `WorldHUDCanvas.prefab` into a new empty **additive** scene, at 1920x1080,
  clears to flat `#16171C`, renders the canvas through a ScreenSpaceCamera into a RenderTexture and writes
  `artifacts/icon-sheet/live/unity_live_1920x1080.png`, then closes that scene **unsaved** and restores the
  previous active scene. The instance is destroyed with the scene; the prefab asset is never dirtied.
  Two edit-mode side effects were found and are guarded on the instance only: `WorldHUDController.OnValidate`
  queues a `delayCall` that `SetActive`s parts of the HUD, and `CraftingTabController.OnValidate` queues one
  that instantiates preview rows and calls `EditorUtility.SetDirty`. Both are deferred to the next editor
  tick, so they cannot run inside the synchronous capture, but every **project-script** component with an
  `OnValidate` (or an `[ExecuteAlways]`/`[ExecuteInEditMode]` attribute) is disabled on the instance before
  `Canvas.ForceUpdateCanvases` — Unity UI's own components are exempt, because `Graphic`/`Image`/
  `TextMeshProUGUI` and `ContentSizeFitter` implement `OnValidate` too and disabling those would blank the
  HUD — and any pending `EditorApplication.delayCall` whose target lives in that temp scene is unsubscribed,
  so a preview rebuild cannot fire into a scene that is being closed. Nothing is written to the asset and no
  scene is saved. `WorldHUDController.Awake` — which `Destroy`s the canvas outside a World scene — does
  **not** run in edit mode: no partial of the class is `[ExecuteAlways]`/`[ExecuteInEditMode]`, so the class
  self-destruct is play-mode-only and the capture never enters play mode.
- **EditorState.Run** reports the editor's post-slot state: play mode, compile state and every loaded scene
  with its dirty flag, so the slot ends with a check rather than an assumption.

## Rollback

`git checkout` of the prefab is **not** allowed without the user's explicit OK. Roll back from the backup
the tool wrote immediately before saving:

```
Copy-Item artifacts/icon-sheet/live/WorldHUDCanvas.prefab.bak Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab -Force
```

Then `unity recompile` is not needed for an asset-only restore. Re-run **DryRun** first whenever in doubt:
it reports the intended changes without touching the prefab.
