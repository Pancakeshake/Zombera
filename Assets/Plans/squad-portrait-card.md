# Squad Portrait Card — rebuild from art

Status: **half done.** Frame and both bars are live on all five slots. Crown, power badge and the
selected twins remain.

---

# The formation strip — handoff, all five steps done

This is the headline item. The five quick-formation buttons (DEF/SPR/WDG/CIR/SPW) used to exist **only at
runtime**, which is why they appeared in play mode and were invisible in the Scene View. They are now
authored in the prefab and wearing cut plates.

| # | Step | State |
|---|---|---|
| 1 | `enableQuickFormationStrip` back to true | **done** — 1 value changed, on `RosterStrip` |
| 2 | Cut the ten plates from `formationcontrols.png` | **done** — own rect table, 10 PNG assets |
| 3 | Build the five buttons in the prefab | **done** — under `BottomBar/SquadPageTabs` |
| 4 | Point `_quickFormationButtonByType` at the prefab nodes | **done** — via `quickFormationBindings` |
| 5 | Remove the tint at `QuickFormations.cs:359` | **done** — sprite swap, no colour multiply |

Steps 1–3 make it **visible**; 4 and 5 make it **work**.

## The flag correction

`enableQuickFormationStrip` is `true` in code (`SquadPortraitStrip.QuickFormations.cs:23`) and was
cleared on exactly one of the prefab's four strips. Two things were wrong with the tool that cleared it,
`WorldHudFormationStripOff`, and both are worth keeping:

- **The premise was a misreading.** It was switched off because *"this game has no formations"*. The game
  does: `FormationController`, `FormationPresetCatalog` and the Formations tab are all live, and the quick
  strip is a second one-click route to the same `FormationController`. Removing it removed a control, not
  an unused feature.
- **It edited the wrong strip.** It resolved its target with
  `GetComponentInChildren<SquadPortraitStrip>(true)` — the FIRST strip in hierarchy order, which is
  `Panels/SquadPanel/Body/RosterBG/RosterStrip`. The strip the HUD controller actually drives is
  `BottomBar/PortraitStrip` (`WorldHUDController.portraitStrip`), and only that one can build the row,
  because `IsQuickFormationStripEligible` requires the name `PortraitStrip`. So the flag was cleared on a
  strip that never builds the formation row and the one that does kept building it — the tool reported
  success while DEF/SPR/WDG/CIR/SPW went on appearing in play mode.

Measured state before the fix, and it is worth reading twice: **`BottomBar/PortraitStrip` was already
`true`.** The only value that changed was `RosterStrip`'s. So the strip was never actually disabled, and
step 1 restores the authored value rather than switching a feature back on.

`WorldHudFormationStripOff` is **deleted** and replaced by `WorldHudFormationStripOn`, which sets the flag
on every strip and names them in its report instead of picking one.

**The same wrong-strip lookup left the squad tab plates unbound.** `WorldHudSquadTabArt.Bind` resolves
its strip the same way, so `squadTabPlate` / `squadTabPlateSelected` landed on `RosterStrip` and
`BottomBar/PortraitStrip` kept both fields **null** — and `ApplySquadTabPlate` writes
`squadTabPlate` straight into `Image.sprite` with no fallback, so the authored tabs rendered as white
rectangles in play mode while looking perfect in the prefab. The formation binder now binds those two
fields on the bottom strip as well, because it is already there and already resolving the right component.

## Step 2 — the ten plates

`formationcontrols.png` (1166×1349, **32bpp real alpha** — nothing needs keying) is **five variants down
and two states across**: rows DEF/SPR/WDG/CIR/SPW, columns gold (resting) and green (selected).

Cut by `Tools ▸ World ▸ HUD — Extract Formation Plates` → `Assets/Editor/WorldHudFormationArt.cs`, writing
ten sprite assets to `Assets/02_Shared/Art/UI/HUD/Formation_<LABEL>[_Selected].png`.

**Why its own rect table and not `UiSheetSlicer`.** That slicer models a sheet as N *columns* of two rows:
a column is a thing and the two rows are its resting and lit states, so it names per column. This sheet is
the transpose — it would need five names where the sheet has two lanes. And the rects are **written out
rather than measured** because the sheet is not a grid: the top plate is 242 px tall where the middle three
are 249–250, and the bottom runs to 257, because the glows of neighbouring plates meet in the gutters and
each plate's band ends where its neighbour's begins. A computed cell would crop one plate's rim and pull
another's glow in.

| | resting | selected |
|---|---|---|
| DEF | (294, 10) 288×242 | (591, 10) 286×241 |
| SPR | (291, 253) 291×250 | (591, 253) 290×249 |
| WDG | (291, 506) 291×250 | (591, 506) 289×248 |
| CIR | (292, 759) 290×249 | (591, 759) 289×248 |
| SPW | (292, 1010) 290×257 | (591, 1010) 289×257 |

Coordinates are **image space** — origin top-left, as the sheet reads in a viewer. The single conversion to
Unity's bottom-up pixel array happens once, in `TryWritePlate`; getting it backwards mirrors the sheet while
every plate still looks like a plate.

## Steps 3 + 4 — authored in the prefab and bound

`Tools ▸ World ▸ HUD — Bind Formation Plates` → `Assets/Editor/WorldHudFormationArt.Bind.cs` authors
`BottomBar/SquadPageTabs/QuickFormationStrip` (HorizontalLayoutGroup + LayoutElement + ContentSizeFitter), a
`Separator` at sibling 0, and the five buttons `QuickFormation_{DEF,SPR,WDG,CIR,SPW}` in catalog order,
each wearing its resting plate at **45.2×38** — the width *derived* from the plate's 1.19 aspect at the
row's 38 px height, not chosen.

The row's components and layout settings are copied from the runtime's own builder, because the strip
**reuses** a node it finds rather than replacing it: an authored button that differed would stay different.
The one deliberate difference is the **absent `Label`** — the plate carries the pictogram, and a 13 pt
`DEF` across the middle of a 44×38 icon would cover the art this whole exercise is about. The strip
null-checks the label everywhere it looks for one.

Binding is a new serialized array on the strip, keyed by `FormationType`:

```csharp
[Serializable] public struct QuickFormationBinding
{ public FormationType type; public Button button; public Sprite resting; public Sprite selected; }
```

Keyed by type, not by array position, so reordering `FormationPresetCatalog.QuickStripPresets` cannot
silently re-label the buttons. The runtime puts these in first and only falls back to find-or-create for a
type the array does not cover, so **the prefab is the authority** and a name mismatch can no longer produce
a second, dead set of buttons.

## Step 5 — the tint

`RefreshQuickFormationVisuals` used to write `squadTabActiveColor` / `squadTabInactiveColor` into
`Image.color`. That was right while the buttons were flat fills and wrong the moment the plates arrived: a
tint **multiplies** the plate, so the gold art renders as dark olive and the selected green as
near-black. It now swaps `resting` ↔ `selected` and forces `Color.white`. A type with no art is left alone
rather than blanked, so unbound art cannot masquerade as a rendering fault.

**This is the fourth time this HUD has had the same bug** — the top bar's tabs, the squad tabs and the
health fill were the first three.

## Verified

- Extraction job: 10 plates, both states 95%+ opaque, sizes and state-agreement asserted from the files.
- Binding job: 5 authored buttons, order and size asserted, plus the two squad tab plates.
- **Scene View**: the five gold plates render in a row after the four squad tabs, unrestricted by tint.
- **Runtime**: calling `RefreshQuickFormationState()` on the live scene instance left the row at 6 children
  (nothing rebuilt), mapped all five `FormationType`s to the authored nodes, and put DEF on
  `Formation_DEF_Selected` with the other four resting — all at `Color.white`.
- `Assets/Tests/Editor/WorldSessionLoad/HudFormationArtTests.cs` — 3 tests, passing. `HudSquadTabArtTests`
  still passes.

---

# The same row, round two — three fixes

| # | Fix | State |
|---|---|---|
| 1 | Remove the `Squads` drop-tab; its function goes to the **down arrow** | **done** — arrow toggles the bar and swaps plate |
| 2 | Squad tab green must **swap with the tab you click** | **done** — green follows the viewed tab |
| 3 | Cut `plus_icon.png` onto the `+`, visible in the Scene View | **done** — authored at `AddSquadTab` |

## 1 — the drop-tab, and the dead button it was duplicating

`SquadsToggle` was **built at runtime** by `EnsureBottomSquadsDropTabVisual` — a 148 px "Squads ▼" button
whose one action was `ToggleBottomSquadsExpandedState`. It has been folded away behind its own flag
(`enableBottomSquadsDropTab`, now **off**) rather than deleted, so it can come back.

**The arrow beside it was a DEAD BUTTON, and that is the real story.** `BarToggle` sits at sibling 0 of the
tab row wearing `Bar_Collapse`, correctly sized and dressed by `Tools ▸ World ▸ HUD — Bar Toggle` — and
**nothing in the entire project ever listened to it**. `WorldHudBarToggleArt`'s own remarks describe the
intent: *"IT USED TO BE THE SQUADS DROPDOWN. The group selector is being folded away and its one useful
action - collapsing the bar - moves onto this button."* The art was made for that; the wiring never
happened. The second control was not a duplicate of a working button, it was a workaround for a
disconnected one.

So the work is: bind it. `WorldHUDController` now holds `bottomBarToggleButton` plus
`bottomBarCollapsePlate` / `bottomBarExpandPlate` (`Bar_Collapse` / `Bar_Expand`, cut from
`Dropdownarrow.png`), `EnsureBottomBarToggle` wires the click, and `ApplyBottomBarTogglePlate` swaps the
sprite — **down while the bar is open, up while it is collapsed**, which is the ▲/▼ the drop-tab's label
used to spell out in text.

Two things had to change in `InitializeBottomSquadsDropTab` to make the flag honest:

- **The early return also skipped `startWithBottomBarExpanded`.** It used to bail on
  `!enableBottomSquadsDropTab`, which meant turning the drop-tab off silently ignored a serialized setting
  and left the bar on a field initialiser. The bar's state now settles unconditionally; only the node is
  optional.
- **A runtime-built node has to be taken away, not just not-built.** Play mode here runs with the scene
  reload disabled, so children added at runtime survive leaving play mode — a scene played before this
  change carries a `SquadsToggle` no code would ever remove, and the flag reads as broken.
  `RemoveBottomSquadsDropTabVisual` destroys it.

## 2 — the green tab now moves when you click

`UpdateSquadTabVisuals` highlighted the squad that **held the selection**, and only fell back to the viewed
tab when *nothing* was selected anywhere:

```csharp
var useActiveStyle = hasSelectedMembers || (_squadTabIndicesWithSelection.Count == 0 && isViewingTab);
```

With a unit selected that expression pins the green to that unit's squad forever, so clicking another tab
moved nothing — the row looked broken while behaving exactly as written. It now reads the way the
quick-formation row beside it already does: **the tab you are looking at is the green one.**

**The selection is still reported, just not by the plate.** One plate carries one bit, and that bit is now
spent on "where you are", so "where your units are" moved to the **label colour** — an active-coloured label
for the viewed tab *or* a tab holding selected members. If that second signal is not wanted, delete the
`hasSelectedMembers` half of that line and the plate behaviour is unaffected.

## 3 — the plus, cut and authored

`plus_icon.png` (1774×887, **32bpp real alpha**) is two plates side by side — dark at rest, lit — the same
shape of sheet as `formationcontrols.png` and the opposite of `Squadbar.png`. Cut into `AddSquadTab.png`
(159, 126, 669×622) and `AddSquadTab_Selected.png` (938, 126, 674×622), again from a **written-out rect
table** rather than a measured grid.

The button is now **authored at `BottomBar/SquadPageTabs/AddSquadTab`**, at 40.9×38 — derived from the
plate's aspect, not chosen — so it shows in the Scene View instead of appearing only in play mode as a
24 pt text `+`. Its old `Label` child is **gone**: the plate draws the plus, and a glyph on top of it was
the same mistake as lettering the formation plates.

**The lit plate is the pointer state**, wired as a `Selectable` sprite swap rather than driven from code.
The sheet draws two states and neither means "selected" — this button has no selected state — so hover is
what is left, and it costs nothing at runtime.

## Verified — round two

- `hud-add-squad-tab-art-extract` and `hud-add-squad-tab-art-bind`: 2 plates, 96.7% / 97.6% opaque, button
  authored at sibling 6 in the right slot.
- `hud-bar-toggle`: arrow replaced at 45×38, **controller holds the arrow and both plates**, drop-tab off.
- **Runtime**, on the live scene instance: the row is `BarToggle, BuildToggle, SquadTab_1..4, AddSquadTab,
  QuickFormationStrip` with **no `SquadsToggle`**; **pressing the arrow toggles `_bottomBarExpanded`
  `True → False` and swaps `Bar_Collapse → Bar_Expand`**; and stepping the viewed tab `0→3` puts the green
  on exactly one tab each time (`1`, `2`, `3`, `4`). All values restored afterwards.
- **Scene View**: the golden plus plate sits after the last squad tab, and the DEF formation plate is green
  beside it while the rest are gold.
- `HudBottomBarControlsTests` — 3 new tests, passing. `Zombera.Tests.Editor.WorldSessionLoad` as a whole:
  **26 passed, 0 failed**.

---

# Round three — two data corrections

| # | Fix | State |
|---|---|---|
| 1 | Cap the portraits to 9 | **done** — a named ceiling, and the prefab now says 9 |
| 2 | Health dark again in game | **done** — the tint was on the wrong strip, a third time |

## 2 — the health, and the third wrong-strip

`TickBars` writes `slot.hpFill.color = Color.Lerp(hpLow, hpFull, frac)`. Over a **flat** colour block that
lerp *is* the bar — green at full health, red as it falls. Over a fill that **wears a plate** it
*multiplies* the art, so the green endpoint cuts the red channel of the glossy red health plate to about a
fifth and the bar goes dark. "The health looks dark again" is that multiplication.

`WorldHudHealthFillTint` exists to prevent exactly this by making the lerp a no-op — and it wrote white to
**`GetComponentInChildren<SquadPortraitStrip>(true)`**, the first strip in hierarchy order, which is the
squad panel's `RosterStrip`. So it did both halves wrong at once:

- it whitened **three flat-fill strips**, whose bars are the colour — painting those white draws nothing at
  all, so the squad panel's health bars lost their colour; and
- it left **`BottomBar/PortraitStrip`**, the one strip with art, still lerping — so the actual bug survived
  a tool whose whole job was to fix it, and reported success.

The tool now decides **per strip** and says which way it decided:

| strip | fill | tint |
|---|---|---|
| `BottomBar/PortraitStrip` | `Bar_Health_Fill` (art) | **white** — the lerp is a no-op |
| squad panel / inventory selector / roster modal | `UISprite` (built-in, flat) | **red → green** — the colour *is* the bar |

**The first attempt at that test was wrong, and the wrong answer is the useful part.** It asked whether the
fill's sprite had an asset path at all, assuming a built-in sprite has none — so every strip came back as
"art" and the tool re-whitened the three flat ones. A built-in sprite **does** have a path:
`Resources/unity_builtin_extra`. Art lives under `Assets/`; that is the test.

## 1 — nine cards

`EnsureBottomStripSlotCapacityAndLayout` forced `slotsPerSquadTab = Mathf.Max(10, slotsPerSquadTab)` — a
**floor of ten**, so the prefab's authored `5` had never been the number on screen. A floor and a ceiling
read almost the same in a diff and mean opposite things.

It is now a named **ceiling** — `MaxBottomStripPortraitCards = 9` — with `Mathf.Clamp(slotsPerSquadTab, 1,
MaxBottomStripPortraitCards)`, and the prefab set to **9** by
`Tools ▸ World ▸ HUD — Cap Portrait Cards at 9`. The field stays authoritative and the cap only bounds it,
which is why the two numbers have to agree and a test asserts they do.

## Verified — round three

- Final prefab: `BottomBar/PortraitStrip` → white tint, **9 cards**; the other three strips → red/green,
  5 cards each (they are not the bottom strip and were never meant to change).
- `HudPortraitStripDefaultsTests` — 2 new tests, passing. `Zombera.Tests.Editor.WorldSessionLoad` as a
  whole: **28 passed, 0 failed**.

---

## Done

| | |
|---|---|
| `healthstamina.png` → 4 bar sub-sprites | `Bar_Health_Track`, `Bar_Stamina_Track`, `Bar_Health_Fill`, `Bar_Stamina_Fill` |
| `Charactersloticons.png` → keyed texture + 16 sub-sprites | `Assets/02_Shared/Art/UI/HUD/SquadCard.png` |
| Bars bound on all 5 slots | `HPBarBG` ← health track, `HPFill` ← health fill, `StaminaBarBG` ← stamina track, `StaminaFill` ← stamina fill |
| Gold frame on all 5 slots | new `Border` child at sibling 0 |

Tools, all idempotent and re-runnable:

- `Tools ▸ World ▸ HUD — Slice Portrait Bars` then `— Bind Portrait Bars`
- `Tools ▸ World ▸ HUD — Slice Squad Card Art` then `— Apply Squad Card Frame`
- `Tools ▸ World ▸ HUD — Turn On Formation Strip`
- `Tools ▸ World ▸ HUD — Extract Formation Plates` then `— Bind Formation Plates`
- `Tools ▸ World ▸ HUD — Bar Toggle (slice + place)` — also binds the arrow to the controller and retires the
  drop-tab
- `Tools ▸ World ▸ HUD — Extract Add-Squad Plates` then `— Bind Add-Squad Plate`
- `Tools ▸ World ▸ HUD — Untint Health Fill` — per strip: white over art, red/green over a flat fill
- `Tools ▸ World ▸ HUD — Cap Portrait Cards at 9`

## Decisions — settled

- **Health = red/heart, stamina = green/lightning.** The blue/water-drop bar on both sheets is unused.
- **Green `*_Selected` twins = the selected state**, for every element.
- **The FIRST portrait card is the leader and gets the crown.** Index 0 for now; keep the rule in one
  place so a real leader lookup can replace it without touching the card.
- **Power level = the sum of the COMBAT skills only.** Not all eleven.
- **Out of scope: silhouette, helmet and equipment icons** — `Card_Silhouette`, `Card_Helmet`,
  `Card_Pack` are cut and named but must NOT be placed.

## Power level

`UnitStats` (`Assets/01_Game/03_Characters/Stats/UnitStats.cs`) is a partial `MonoBehaviour` holding
eleven `int` skills, all initialised to `MinSkillLevel`. **Nothing in the code marks which are combat**,
so the split is a design decision and is now made:

```
power = strength + shooting + melee + toughness + constitution + agility + endurance
```

Seven skills. **`medical`, `engineering`, `scavenging` and `stealth` are excluded** — including
`scavenging` would make a good looter read as a strong fighter.

## Remaining

1. **Crown on card 1.** `Card_Crown` on `Portrait_0` only. Needs a `Sprite` field on
   `SquadPortraitStrip` (the runtime cannot reference the editor assembly, so the sprite arrives as a
   serialized reference set by a prefab patch) plus a `Crown` child positioned top-left, above the
   `Border` in sibling order so it draws on top of the frame.
2. **Power badge.** `Card_Square` with a TMP number on it, bottom-left as in the reference, fed by the
   sum above. Reaches into the squad/roster model for the slot → unit mapping, which has **not** been
   read yet — start there.
3. **Selected twins.** Swap every element to its `*_Selected` green sprite when the slot is selected,
   the same way the top-bar buttons and squad tabs already swap.

## Landmines already paid for in this HUD

- **A built-in sprite HAS an asset path: `Resources/unity_builtin_extra`.** Testing "does this sprite have a
  path?" to tell art from Unity's default UI sprite classifies every flat fill as art. Art lives under
  `Assets/`; test for that prefix instead.
- **A floor and a ceiling read the same in a diff.** `Mathf.Max(10, x)` and `Mathf.Min(9, x)` are one
  character apart and mean opposite things, and the first of them silently made a serialized field
  decorative on the one strip that mattered. Name the bound.
- **A dressed button with no listener looks finished and does nothing.** `BarToggle` had the right art, the
  right size, sibling 0 and **no subscriber anywhere in the project** — so the collapse action was built a
  second time as a runtime "Squads" button and the row ended up with two controls for one action. Whenever
  a UI node is placed, assert the *binding* too: a reference, a sprite pair, a listener. Art is not
  behaviour, and a prefab screenshot cannot tell them apart.
- **A runtime-created node outlives the flag that stopped creating it.** Play mode runs with the scene
  reload disabled, so children added at runtime survive leaving play mode and sit in the scene afterwards.
  Turning `enableBottomSquadsDropTab` off therefore did *not* remove the `SquadsToggle` already there — the
  switch read as broken while being correctly read. A flag that gates creation must also clean up.
- **`GetComponentInChildren<SquadPortraitStrip>(true)` DOES NOT RETURN THE BOTTOM STRIP.** It returns the
  first strip in hierarchy order — `Panels/SquadPanel/Body/RosterBG/RosterStrip`. The strip the controller
  reads is `BottomBar/PortraitStrip`, and only that one can build the quick-formation row. This single
  lookup is the root cause of three separate bugs in this file: the formation flag cleared on a strip that
  never builds the row, `squadTabPlate` bound to the wrong strip so the authored tabs blanked at runtime,
  and `WorldHudBarToggleArt.ReadTabHeight` reading a height off the wrong strip. **Resolve the strip through
  `WorldHUDController.portraitStrip`, or by the path `BottomBar/PortraitStrip`** — the formation binder, the
  bar-toggle tool and the tests all do.
- **A GameObject hosts exactly ONE `Graphic`.** An `Image` cannot be added to a node that already has a
  `TextMeshProUGUI`. Plates behind labels must be **siblings placed immediately before** them — uGUI
  draws later siblings on top, so one index late and the plate covers the label.
- **Adding a node to a prefab makes the scene instance rebuild its children.** Walking descendants while
  reverting a prefab instance lands on destroyed objects and throws `MissingReferenceException`
  part-way through. Snapshot the instance roots first and read every value before reverting.
- **Never revert a whole prefab instance to sync a scene.** `Quick Play`'s HUD instance was carrying
  **19,950 overrides** — far more than the layout values expected. Reverting them all also discarded
  which panels were switched on, and the Scene View came up showing the pause menu. Revert the specific
  nodes that changed.
- **Re-running a binding tool must be idempotent.** An unconditional `SetSiblingIndex` swapped a plate
  and its label on the *second* run while looking correct on the first. Guard the move.
- **The runtime owns several of these rects** and re-derives them every layout pass. Anything the editor
  tool sets must be written into a serialized field the runtime reads — a value that lives only in the
  tool is undone on the first frame of play. The formation row follows this: the button width is derived
  from the plate aspect once, at bind time, and written into `quickFormationButtonWidth`.
- **Assert the sibling order and the drawn aspect, not just the binding.** A bound sprite with the wrong
  size or the wrong layering looks plausible in the prefab and wrong on screen.
- **A serialized binding that is never re-read by the test proves nothing.** The formation binder writes
  `quickFormationBindings` through `SerializedObject`, so a test reading it back the same way would agree
  with a value that never reached the asset. `HudFormationArtTests` reads the **deserialized C# field**;
  that is the only version of the check that can fail.
- **An unbuilt layout leaves 100×100 placeholder rects.** Reading `GetWorldCorners` on the bottom bar in
  edit mode returns a stale 100×100 square, so framing a Scene View on it points at nothing useful. Call
  `LayoutRebuilder.ForceRebuildLayoutImmediate` on the canvas root first, then read the corners of the
  node you actually want.
- **`console-clear-logs` fails while another process holds `Temp/mcp-server/ai-editor-logs.txt`**, and then
  `console-get-logs` mixes in errors from earlier sessions. `%LOCALAPPDATA%\Unity\Editor\Editor.log` is the
  live alternative, and a stale `error CS` there may already be fixed — confirm by compiling, not by
  reading.
- **`Get-Process Unity` returning nothing in a confined shell is NOT evidence that the editor has exited.**
  It reported no Unity process while the editor was running; `scripts\Restart-Unity.ps1` found three editors
  by WMI once it ran unconfined. Diagnose the *bridge* first (`Repair-UnityMcpBridge.ps1 -Status`), not the
  process list.

## Sheet notes

- `healthstamina.png` — 2172x724, **32bpp real alpha**. Four clean components, nothing keyed.
- `formationcontrols.png` — 1166x1349, **32bpp real alpha**, so nothing is keyed either. Five variants
  DOWN the rows, two states ACROSS the columns, and the plates' glows meet in the gutters — which is why
  its ten rects are written out by hand rather than measured. See the table above.
- `plus_icon.png` — 1774x887, **32bpp real alpha**. Two plates side by side, not a grid: dark plus at
  x 159..827, lit plus at x 938..1611, both y 126..747. Written out by hand for the same reason.
- `Dropdownarrow.png` — 1983x793, real alpha, two sub-sprites cut by `WorldHudBarToggleArt`:
  `Bar_Collapse` (down) then `Bar_Expand` (up).
- `Charactersloticons.png` — 2172x724, **24bpp, checkerboard baked in**. Needs the backdrop key (bright
  AND colourless, flood-filled from the border only), which produces `SquadCard.png`; the tiles are cut
  from that, because a sub-sprite shares its texture and there is no per-tile way to add alpha.
- **The bar fill is anchored to the measured channel, not placed at its sheet coordinates.** The fill
  sits at x=156, only 46 px inside the track's x=110, but the badge runs to about x=250 — placed as-is
  it would paint over the heart. Anchors: 8.2% left, 2.1% right, 18.9% top and bottom.
