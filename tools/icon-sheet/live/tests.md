# v3 HUD skin — test impact

Only the five `Assets/Tests/Editor/WorldSessionLoad/Hud*Tests.cs` files read the HUD prefab. Every
assertion that the v3 skin makes false is listed below with the staged patch that updates it. Nothing else
in the test suite touches `WorldHUDCanvas.prefab`.

## Broken assertions

### `HudTopBarLayoutTests.cs`

| test | assertion that breaks | why | patch treatment |
|---|---|---|---|
| `Bar_TwoRegionsFitCanvasReferenceWidth` | `AssertUniformWidths(tabsGroup)` | v3 tab widths are 143–160 design px, not one width | replaced with `AssertWidthsMatchV3` + the eight v3 widths |
| `Bar_TwoRegionsFitCanvasReferenceWidth` | `AssertUniformWidths(timeGroup)` | v3 speed widths are 109–131 design px | replaced with `AssertWidthsMatchV3` + the four v3 widths |
| `EveryButton_CarriesItsOwnArt_AndNoLabel` | `Assert.AreEqual(name, image.sprite.name)` | node names are `Tab_Squad`, sprite names are `TopBtn_Tab_F1_Squad` | expected sprite names table |
| `EveryButton_CarriesItsOwnArt_AndNoLabel` | `Assert.AreEqual(TabSheetPath/SpeedSheetPath, GetAssetPath(image.sprite))` | art moved to `…/HudPreview/Sprites` | expected v3 folder + sprite name |
| `EveryButton_HasALitOverlay` | `Assert.AreEqual(name + "_Selected", image.sprite.name)` | overlays now carry `TopBtn_*_Selected` / `TopBtn_Speed_*_Selected` | expected sprite names table |
| `EveryButton_HasALitOverlay` | `Assert.AreEqual(TabSheetPath/SpeedSheetPath, GetAssetPath(image.sprite))` | art moved | expected v3 folder + sprite name |
| `BothBars_WearTheirSurfaceAtNativeSize` | both bars `GetAssetPath == Topbar.png`, `sprite.name == "Topbar"` | `TopBar` is `Bar_TopFrame`; `BottomBar` is the flat `#1F1617` panel with no sprite | TopBar asserts `Bar_TopFrame`; BottomBar asserts no sprite and `#1F1617` |

### `HudBottomBarControlsTests.cs`

| test | assertion that breaks | why | patch treatment |
|---|---|---|---|
| `AddSquadButton_IsAuthoredInTheRowWearingThePlusPlate` | `image.sprite == AddSquadTab.png` | v3 uses `IconBtn_Add_Red` | expected v3 sprite |
| `AddSquadButton_IsAuthoredInTheRowWearingThePlusPlate` | `highlightedSprite == AddSquadTab_Selected.png` | v3 has one Add sprite; both states use `IconBtn_Add_Red` | expected v3 sprite |
| `AddSquadButton_IsAuthoredInTheRowWearingThePlusPlate` | `preferredWidth == height * plateAspect` | v3 fits the button to a 45×34 design rect, not the PNG's 157×151 aspect | expected v3 width `51.67` |
| `BarToggle_IsBoundToTheControllerAndOwnsTheCollapse` | `down.name == "Bar_Collapse"` / `up.name == "Bar_Expand"` | both plates are v3 `Arrow_Left` | expected `Arrow_Left` |
| `BarToggle_IsBoundToTheControllerAndOwnsTheCollapse` | `GetAssetPath(down/up) == Dropdownarrow.png` | art moved | expected v3 folder + `Arrow_Left.png` |

### `HudSquadTabArtTests.cs`

| test | assertion that breaks | why | patch treatment |
|---|---|---|---|
| `SquadTabs_AreBoundAndSizedFromTheirPlate` | `GetComponentInChildren<SquadPortraitStrip>` is the ROSTER strip | the test was reading the roster strip, not the bottom strip the v3 patch edits | resolved by `BottomBar/PortraitStrip` |
| `SquadTabs_AreBoundAndSizedFromTheirPlate` | plate paths `SquadTab.png` / `SquadTab_Selected.png` | the tabs carry live labels, so the shared pair is blank: `TopBtn_Plate_A` / `TopBtn_Plate_A_Selected` | expected blank plate pair |
| `SquadTabs_AreBoundAndSizedFromTheirPlate` | `width == height * plateAspect` | v3 fits tab 1 to 116×37 design px | expected `133.21` |
| `AuthoredSquadTabs_WearThePlateAtTheTabSize` | strip resolved by `GetComponentInChildren` | wrong strip again | resolved by `BottomBar/PortraitStrip` |
| `AuthoredSquadTabs_WearThePlateAtTheTabSize` | every tab wears the same `plate` and `width` | all four tabs now wear the blank `TopBtn_Plate_A`; the runtime swaps in `TopBtn_Plate_A_Selected`; the widths stay per-tab v3 | expected `TopBtn_Plate_A` + per-tab widths |

### `HudDayNightArtTests.cs`

| test | assertion that breaks | why | patch treatment |
|---|---|---|---|
| `Clock_HasItsPlateBehindIt_AndTextInset` | `GetAssetPath(image.sprite) == DayNighticons.png` | the live text is runtime, so the plate is the derived `Clock_Plate_Blank` | expected `Clock_Plate_Blank` |

### `HudFormationArtTests.cs`

| test | assertion that breaks | why | patch treatment |
|---|---|---|---|
| `FormationRow_IsAuthoredAndWearsItsRestingPlates` | `image.sprite == Formation_<LABEL>.png` | v3 uses `IconBtn_Shield` … `IconBtn_Grid` | expected resting-sprite table |
| `FormationRow_IsAuthoredAndWearsItsRestingPlates` | `element.minWidth == quickFormationButtonWidth` (one value) | v3 has five different widths (36–43 design px) | per-preset v3 widths |
| `StripBindings_RoundTripEveryPresetWithBothPlates` | `GetAssetPath(resting) == Formation_<LABEL>.png` | art moved | expected `IconBtn_*` |
| `StripBindings_RoundTripEveryPresetWithBothPlates` | `GetAssetPath(selected) == Formation_<LABEL>_Selected.png` | v3 selected state is `IconBtn_*_Red` | expected `IconBtn_*_Red` |

## Card authoring: no test changes

No test asserts how many `SquadPortraitSlot` components are authored. `HudPortraitStripDefaultsTests`
checks `slotsPerSquadTab == 9` and reads the first slot through `GetComponentInChildren`, both of which
hold with nine authored cards. The nine-card contract is proved by the tool's own saved-prefab
verification (`WorldHudV3Skin.Verify.ExpectCards`): nine `Portrait_*` children, each slot's six
references inside its own card, and the `Interior`/`Silhouette` draw order.

## Assertions that still hold

- `HudPortraitStripDefaultsTests` — both tests pass: `HPFill`/`StaminaFill` still wear project art (now
  `Slider_BarS_Red/Yellow`), `hpLow`/`hpFull` are white, and `slotsPerSquadTab` is still 9.
- `HudTopBarLayoutTests.Bar_TwoRegionsFitCanvasReferenceWidth` — the two regions still meet at one anchor
  and both rows still fit the 1920 canvas.
- `HudTopBarLayoutTests.Backdrop_ExistsOnce_AsFirstCanvasChild` — the Backdrop is untouched.
- `HudTopBarLayoutTests.EveryButton_CarriesItsOwnArt_AndNoLabel` — the “no TMP label” half still holds.
- `HudBottomBarControlsTests.AddSquadButton...` — the node is still authored, still sits after the last
  squad tab, still uses `SpriteSwap`, and still has a highlighted sprite.
- `HudBottomBarControlsTests.BarToggle...` — the button is still bound to `bottomBarToggleButton`, both
  plates are non-null, and `enableBottomSquadsDropTab` is still false.
- `HudDayNightArtTests.Sheet_PublishesAllEightPlates` — the source sheet is untouched.
- `HudSquadTabArtTests.BothPlates_ExistAsNativeSprites` and `HudFormationArtTests.AllTenPlates_ExistAsNativeSprites`
  — the old source plates still exist; the tests now check assets the skin no longer uses. They are left
  alone rather than deleted, so they still pass; a later cleanup can retire them.
- `HudFormationArtTests.FormationRow...` — sibling order, separator, white tint and the five bindings still
  hold.

## Patch checks

`git apply --check` was run from `A:\Zombera` for every patch; all five exited 0. The modified test files
were compiled offline against the Unity assemblies (`_build/tests.rsp`): zero errors, zero warnings.

| patch | check |
|---|---|
| `HudTopBarLayoutTests.patch` | exit 0 |
| `HudBottomBarControlsTests.patch` | exit 0 |
| `HudSquadTabArtTests.patch` | exit 0 |
| `HudDayNightArtTests.patch` | exit 0 |
| `HudFormationArtTests.patch` | exit 0 |
