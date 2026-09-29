# UI Work — Session Handoff

State of the settings page and character-creator work, written so a fresh session does not have to
rediscover it. **Everything below was verified in-session unless marked otherwise.**

---

## 1. Where things are

### Settings page — built and working

| Thing | Path |
|---|---|
| Page prefab (the one that runs) | `Assets/01_Game/08_UI/Prefabs/SettingsPanel_Modern.prefab` |
| Shared templates (toggles/dropdown/slider/segmented/row) | `Assets/01_Game/08_UI/Prefabs/SettingsPage_StyleA.prefab` → `Templates/` |
| Layout + geometry builder | `Assets/Editor/SettingsUI/SettingsUiLayoutBuilder.cs` |
| Template builder | `Assets/Editor/SettingsUI/SettingsUiTemplateBuilder.cs` |
| Generated sprites + fonts + grunge | `Assets/02_Shared/Art/UI/Settings/` |
| Controller scripts | `Assets/01_Game/08_UI/Scripts/Menus/SettingsV2/` |
| Reference art (clean, no instructions) | `Assets/02_Shared/Art/settingsref.png` |
| Reference with instructions (kept out of `Assets/`) | `docs/reference/settings-ui/settingsref.png` |

**The two builders are the source of truth.** They are idempotent. `SettingsUiLayoutBuilder.Apply()`
re-creates the templates' wiring *and* clears stale prefab overrides. Hand-editing the prefab is
fragile; change the builder and re-run.

Re-run:
```csharp
Zombera.Editor.SettingsUI.SettingsUiTemplateBuilder.Rebuild();
Zombera.Editor.SettingsUI.SettingsUiLayoutBuilder.Apply();
```

### Measured geometry (design units, canvas is 1920×1080)

| Element | Value |
|---|---|
| Settings frame | x **52 → 1110** (width 1058), bottom inset 126, top inset 72 |
| Nav rail | 275 wide |
| Content column | 770 wide |
| Row pitch | **46** |
| Control column | 400 wide |
| Dropdown / toggle | 270×46 / 76×37 (toggle sized to its art's aspect) |
| Buttons | 50 tall — RESET 258, BACK 172, APPLY 166 |
| Palette | gold `#D6A651`, content `#0A0D10`, rail `#060709` |

`MainFrame` is **anchored with a fixed width from the left and stretched vertically**. That is what
makes it correct at 16:9, 16:10, 21:9 and 32:9 (verified). Anchoring both horizontal edges with a
right-hand inset only produced the right layout at exactly 1920 wide.

---

## 2. Things that will bite you

**Read this section before debugging anything.**

### Prefab chain is four levels deep — overrides mask edits

```
MainMenu.unity → MainMenu.prefab → SettingsPanel_Modern.prefab
```

A stale override at *any* level wins over the source. Symptom: you edit the prefab, the prefab reads
back correctly, and the running game ignores it. This cost real time three separate times (CentrePanel
width, ResetButton position, row-factory template refs).

`SettingsUiLayoutBuilder.Apply()` clears overrides in `MainMenu.prefab` **and in the loaded scene** —
but the scene pass only runs if the scene is *open*. If refs come back `NULL` at runtime, open
`MainMenu.unity` and re-run `Apply()`.

### Never trust `PrefabUtility` during Play mode

`PrefabUtility.IsPartOfPrefabInstance()` returns **False** for runtime copies, and
`GetCorrespondingObjectFromSource()` returns null. This produced a confidently wrong diagnosis once.
Check prefab lineage in edit mode only.

### Game View screenshots go stale

`ProjectSettings` has `runInBackground: 0`, so with the editor unfocused the player loop **stalls**
(measured at `frame=2`) and `screenshot-game-view` returns a byte-identical stale image.

- Use **`screenshot-scene-view`** for anything static (fonts, colours, layout, chrome) — it renders
  fresh and renders Screen Space Overlay canvases.
- Only enter Play mode when you need the **runtime-built row list**, toggle/slider live state, or
  hover behaviour.
- To unstick the Game View: focus the Unity window (WScript.Shell `AppActivate` on the window title).

### Other

- **Play-mode transitions** block the MCP bridge → `Failed to invoke ... after 10 retries`. Wait
  ~15–25s rather than retrying.
- **Domain reload lag**: after editing an *editor* script, `script-execute` may run against the
  pre-edit assembly. Refresh and, if in doubt, request recompilation and wait before testing.
- **PowerShell 5.1 only** on this machine — `pwsh` does not exist. See AGENTS.md §9.
- `MainMenu.unity` is saved **binary** while `.gitattributes` declares `*.unity text eol=lf`. Git will
  line-normalise a binary file. **Convert to Force Text** before it corrupts. Not done.

---

## 3. Known open items

### A. `SettingsUiLayoutBuilder.Ft()` cannot load TMP fonts — highest value fix

`AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(...)` returns **null** from inside the editor assembly
for an asset that loads fine by the same path from a runtime-compiled script. `is TMP_FontAsset` also
fails there — the signature of the type having **two identities** (duplicate TextMeshPro assemblies).
The consequence was silent: every `ApplyFont` call kept the old face, so the entire typography pass
was a no-op that reported success. Everything shipped as LiberationSans and nobody could tell.

**Current state:** the Montserrat faces were applied **out-of-band** via `script-execute`. They are
in the prefab and correct, but **a builder re-run will not restore them if they are lost.**
`EnsureWornHeadingMaterial` is now safe (it returns the existing `.mat` early and never reaches the
broken lookup), and `ApplyFont` goes through `SerializedObject` on `m_fontAsset`.

**Proper fix:** find the duplicate TMP assembly (check `Assets/TextMesh Pro/` vs the `com.unity.ugui`
package) and remove one.

### B. Main-menu hover flash reads as bright rim + darker face

`ButtonHoverFlash` pulses a white overlay (`FlashOverlay` child) on top of the Button's `ColorTint` on
the plate. Because the plate art has a lighter bevel than its face, the wash brightens the rim more
than the interior. The user has **not ruled** on whether that's acceptable.

If "the whole button should flash evenly" → the flash should use a **flat rounded-rect sprite**
instead of the plate art, matching the plate's corner radius.

### C. Other `Outline` components on the settings chrome

Gold page border **removed** (user asked). Still present, all *blue-grey*, believed intentional:

`LeftNavPanel`, `CenterPanel`, `RightInfoPanel` at `(0.169, 0.227, 0.290, 0.70)`; `ResetButton` is
**gold**; `ApplyButton` dark. If an outline is still visible, ask which one before stripping.

### D. Character creator — not started

See §5.

---

## 4. Bugs found and fixed this session (for pattern recognition)

1. **`MainMenuButtonRounded` imported at `maxTextureSize: 128`** — a `DefaultTexturePlatform` override
   crushing a 1774×887 plate to 128×64. Fixed to 2048. **72 textures project-wide carry the same 128
   ceiling**; 71 are third-party and were deliberately left alone.
2. **`MainMenuButtonRounded` had an opaque white background** (alpha 1.0 everywhere, unlike the toggle
   sheet which had real alpha). Keyed out from the borders and cropped to the plate → 1710×518. This
   was the cause of a hard-edged dark band across hovered buttons.
3. **Duplicate `ContinueButton`** in `MainMenu.prefab` — a second, unwired button that was never
   hidden and had no click handler.
4. **`SettingsPanel` had `localScale = 0.62`** — silently shrinking everything by 38%.
5. **Sliders were never given `minValue`/`maxValue`** — Unity defaults to 0..1, so FOV stored `1`
   instead of `90`.
6. **`SettingsNavigationButton` and the toggle visual only listened to `onValueChanged`**, but rows and
   tabs are populated with `SetIsOnWithoutNotify`, which raises no event. Both now compare state.
7. **Row divider could not be a row child** — the row root has a `HorizontalLayoutGroup`, so an extra
   child becomes a third *column*. It rendered every row blank.
8. **`SwitchCategory` leaked a frame** — `Destroy` is deferred, so stale rows coexisted with new ones.
   Fixed by deactivating before destroying.

---

## 5. Character creator — target spec

Reference: `Assets/02_Shared/Art/CharacterCreator.png` (prototype).

### Existing skeleton

`CharacterCreatorPanel` (2008×1016) already contains:

```
TopBar     NameInput (1064×47) · RandomNameButton (783×47) · GenderMetaRow (1887×44)
Content    PreviewRegion (904×716) · ControlsRegion (984×716)
BottomBar  ConfirmButton (462×61) · CloseButton (361×61)
```

Components on the root: `CharacterCreatorController`, `CharacterCreatorCustomizationController`,
`CharacterCreatorRefs`, `CharacterCreatorValidator`.

### What is missing: a third column

The prototype is **three columns** — card rail · live 3D preview · controls. The current panel is two,
so there is no room for the rail.

Measured from the prototype (preview ×1.801 → design):

| Element | Position | Size |
|---|---|---|
| Name field | (54, 45) | 838×54 |
| RANDOM | (1558, 27) | 315×63 |
| Gender toggle ♂/♀ | (54, 112) | 207×65 |
| Left cards ×4 | (54, 198), pitch 126 | 243×126 |
| Right panel | (1098, 158) | 783×706 |
| Tab bar (4) | panel top | 196 each, 72 tall |
| Slider rows ×9 | from y 261 | pitch **65** |
| BACK / CONFIRM | y 945 | 328×72 |

### Free reuse — no new art needed

- **Gender ♂/♀** is a two-option `SettingsSegmentedControl` (already built and working).
- **Slider rows** reuse the settings slider template (track/fill/handle/value readout); the prototype
  adds a per-row **reset icon**.
- **Tab bar** is the settings nav rail pattern rotated; reuse `SettingsNavigationButton`'s state tinting.
- **RANDOM / BACK / CONFIRM** reuse `StyleActionButton`; CONFIRM is already gold.
- **Name field**: `TMP_InputField` styled with `UI_Field`.
- **Typography**: Montserrat Regular/SemiBold (the prototype's face is lighter than the headings).

### Icons — generatable procedurally, do NOT spend generations on these

17 glyphs: `body · hair · skin · preset` (tabs) · `height · upper muscle · lower muscle · belly ·
hand · arm · forearm · leg separation · feet` (rows) · `♂ ♀` · dice (RANDOM) · circular-arrow (reset).

### What must be generated

1. **The 4 category card thumbnails** — illustrative, not iconic: muscular torso, hair/head, skin
   close-up, group of faces. 243×126 display → generate ~4× (1024×530) or square, crop later.
2. **HAIR / SKIN / PRESET option grid thumbnails**, if those tabs show preview grids. BODY is all
   sliders and needs none.

### Character shader — the real gap

Four separable causes behind the prototype's cinematic character:

- **Skin** — warm bounce and slight translucency. URP Lit has **no subsurface scattering**; needs a
  SSS/translucency shader (Shader Graph Translucency node, or a purchased skin shader).
- **Hair** — anisotropic highlight; needs a hair shader, not Lit.
- **Cloth** — normal-map detail on the pants.
- **Lighting rig** — **already exists.** `MainMenu.unity` has a `CharacterPreviewRoom` with
  `Preview_Camera` plus **Key / Fill / Rim** lights. The prototype's look is largely a strong warm rim
  from behind against the sunset.

**Recommended order:** layout + reuse first (free, and most of the at-a-glance difference), then tune
the existing three-point rig against the prototype with current URP Lit materials, *then* judge whether
a skin shader is needed. A lot of what looks like a shader gap may be lighting.

---

## 6. Suggested next steps

1. Open `MainMenu.unity`, re-run both builders — confirms the settings page is still intact and that
   the scene-override pass runs.
2. Fix **§3A** (duplicate TMP assemblies) so the builders are self-sufficient again.
3. Character creator: three-column restructure + tab bar + gender segmented + slider rows with reset,
   then generate the 17 icons.
4. Only then take on generated thumbnails and any shader work.
