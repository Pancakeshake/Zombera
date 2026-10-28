# v3 HUD skin — prefab mapping

Target: `Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab` (uGUI, the single source of
truth). The scene instances in `World.unity` and `Quick Play.unity` are **never opened or saved**; a
prefab edit propagates to them. Nothing in this document has been applied.

## Design frame → live canvas

The v3 spec is in the **1672 × 940 art frame**. The live prefab keeps its
`CanvasScaler` at **1920 × 1080, ScaleWithScreenSize, match 0.5** — changing it would rescale the
eight panels, which this skin does not touch. Coordinates are therefore converted, not restated:

| axis | conversion | value |
|---|---|---|
| x / width | `× 1920 / 1672` | `1.148325` |
| y / height | `× 1080 / 940` | `1.148936` |

Anchors come from the spec's `anchor` field. On the fixed 1920 × 1080 canvas every anchor resolves to
the same rect (`left = x·sx`, `top = y·sy`, `w·sx × h·sy`); the anchor only decides how the rect reacts
to a different parent size. Element size is the spec's `w × h`, not the PNG's native aspect
(`Image.preserveAspect = false`).

**State variants are always sprite swaps, never tints.** Every `Image.color` this patch writes is white
except the flat card interior, the bottom-bar panel and the transparent card root.

## How the nine cards are found and authored

`SquadPortraitStrip.EnsureBottomStripSlotCapacityAndLayout` does **not** read a serialized slot array.
It calls `GetComponentsInChildren<SquadPortraitSlot>(true)` and, when fewer slot components exist than
`slotsPerSquadTab` (9), clones the first one (`Portrait_0`). That clone is why cards 5–8 used to show the
leader's portrait, red plus and glow frame.

The patch therefore **authors `Portrait_5` … `Portrait_8`** as real prefab children — a duplicate of
`Portrait_1` placed at sibling index 5…8. `GetComponentsInChildren` returns them in hierarchy order, so
authoring the children in order is the whole contract. Each duplicate's `SquadPortraitSlot` is rewired
to the duplicate's **own** children:

| field | target inside the card |
|---|---|
| `portraitImage` | `PortraitImage` |
| `hpFill` | `HPBarBG/HPFill` |
| `staminaFill` | `StaminaBarBG/StaminaFill` |
| `nameLabel` | `NamePlate/NameLabel` |
| `selectOverlay` | `SelectOverlay` |
| `slotButton` | the card root's `Button` |

The tool verifies all six references point inside the card; a reference left on `Portrait_1` is a
blocking error.

## Mapped / authored elements (79 v3 elements)

`path` is relative to the `WorldHUDCanvas` root. Every card is `BottomBar/PortraitStrip/Portrait_N`.

### Backplates and top bar (unchanged from the approved plan)

| v3 element | existing node | field(s) changed | state variant |
|---|---|---|---|
| `Backplate_Top` | `TopBar` | `Image.sprite = Bar_TopFrame`, height 105→120.64 | none |
| `Backplate_Bottom` | `BottomBar` | no sprite, `#1F1617`, height 183→210.26 | none |
| `Tab_F1..F8` | `TopBar/TabsGroup/Tab_*` | `TopBtn_Tab_F*`, `Selected = …_Selected` | normal / selected overlay |
| `Pause` / `Speed*` | `TopBar/TimeGroup/Btn_*` | `TopBtn_Speed_*`, `Selected = …_Selected` | normal / selected overlay |

`TabsGroup` / `TimeGroup` keep their `HorizontalLayoutGroup`; the split anchor is `0.70694`, tab spacing
`−6.89`, speed spacing `0.77`. `CanvasScaler` is unchanged.

### Bottom bar

| v3 element | existing node | field(s) changed | state variant |
|---|---|---|---|
| `CollapseArrow` | `BottomBar/SquadPageTabs/BarToggle` | `Arrow_Left`, z rotation 90; both controller plates = `Arrow_Left` | controller sprite swap |
| `NextArrow` | **new** `BottomBar/SquadPageTabs/NextArrow` | `Arrow_Right`; `Button` with **no listener**, `interactable = false`; sibling 1 | none (open item) |
| `AddSquad` | `…/AddSquadTab` | `IconBtn_Add_Red`; highlighted = same | hover sprite (same art) |
| `SquadTab1..4` | `…/SquadTab_1..4` | **blank plates**: every tab wears `TopBtn_Plate_A`; the strip's selected plate is `TopBtn_Plate_A_Selected` | runtime `ApplySquadTabPlate` |
| `ActShield` … `ActGrid` | `…/QuickFormationStrip/QuickFormation_*` | `IconBtn_Shield/Target/Group/Warning/Grid` + `_Red` bindings | `quickFormationBindings` |
| `Clock` | `BottomBar/DayTimePlate` + `DayTimeBottomRight` | `Clock_Plate_Blank`; live label over the plate's text region | none (text is runtime) |
| `DecorativePlate` | **new** `BottomBar/DecorativePlate` | `Bar_MeshStrip`, 572×39 design | none |

#### Squad tabs: blank plates, live labels

The tabs carry **live `Label` text**, so baked "Squad N" art would repeat the label. The strip
serializes only one plate pair (`squadTabPlate` / `squadTabPlateSelected`), so the pair is blank:

- resting: `TopBtn_Plate_A`
- selected: `TopBtn_Plate_A_Selected`

`TopBtn_Plate_A` is the closest aspect to the v3 tab rect (2.46 against the 133 × 41 canvas rect's
3.22). `Button_Blank_B` measures 4.12 and `Button_Primary` 4.67, so both are further away. The labels
keep their live text; the runtime's own label style (14 px, bold, centred) already fits the row.

#### Clock: a derived blank plate

`Clock_Plate` bakes `DAY 3 | 11:11`, and the live clock draws that string at runtime, so the baked one
would double it. `Clock_Plate_Blank` is derived in `tools/icon-sheet/derive_card_parts.py`:

- find the plate's inner face (the long dark row/column run) and the sun divider;
- fill everything **right of the divider** and **inside the inner border** with the plate's own inner
  colour (median of its neutral-dark pixels);
- keep the divider line, the sun icon and the bevelled frame.

The result is written to `artifacts/icon-sheet/named_all/Clock_Plate_Blank.png`, listed in the
`derived` array of `tools/icon-sheet/sheets.json`, and copied into `HudPreview/Sprites` by the Unity
cutter. The live `DayTimeBottomRight` label is kept and authored over the plate's text region
(x 89…260, y 13…46 of the 281 × 58 plate). The runtime still re-pins both nodes to one full rect 12 px
from the right — an existing behaviour, listed as an open item.

### Cards (all nine, `Portrait_0` … `Portrait_8`)

| v3 element | node | field(s) changed |
|---|---|---|
| `CardN_Frame` | `Portrait_N/Border` | `Image.sprite = Card_L_Plain_C` for **every** card, including card 0 |
| `CardN_Fill` | `Portrait_N/Interior` | **authored child**, flat `#262831`, inset to the v3 Fill rect, before `Border` |
| `CardN_Silhouette` | `Portrait_N/Silhouette` | **authored child**, `Card_Silhouette`, 72×61 at card-local (57,37), before `PortraitImage` |
| `Card0_Portrait` | `Portrait_0/PortraitImage` | `Card_Portrait_Survivor`, card-local 76×70 |
| `Card1..8_Portrait` | `Portrait_N/PortraitImage` | cleared (`(none)`, transparent): the silhouette shows until the runtime binds a unit |
| — | `Portrait_N/SelectOverlay` | `Card_L_Plain_C_Glow`, white; the runtime lights it on selection |
| — | `Portrait_N/Crown` | `Crown_Red`; leader-only visibility stays runtime-driven |
| `CardN_Chip` | `Portrait_N/Chip` | `Card_Chip`, decorative, non-raycast |
| `CardN_Plus` | `Portrait_N/Plus` | `Card_Plus` on cards 1–8, `Card_PlusRed` on card 0; decorative, non-raycast |
| `Card0_Bar_Red` | `Portrait_0/HPBarBG` + `HPFill` | BG rect 127×11; `HPFill = Slider_BarS_Red`; Filled/Horizontal/fillAmount untouched |
| `Card0_Bar_Yellow` | `Portrait_0/StaminaBarBG` + `StaminaFill` | BG rect 127×12; `StaminaFill = Slider_BarS_Yellow`; fill settings untouched |
| `Card0_Name` | `Portrait_0/NamePlate/NameLabel` | `Survivor`, 19.5 design px, white, `MidlineLeft`, bold |

**Draw order is authored, not accidental.** The `Interior` is inserted **before `Border`** (the frame's
bevel draws over the flat fill), and the `Silhouette` is inserted **before `PortraitImage`**. uGUI
draws earlier siblings first, so a bound unit's runtime portrait paints over the silhouette; the card
root itself is transparent, so the frame's transparent corners do not show a square panel.

The bar sprites are written with a bar-specific helper that leaves `Image.type = Filled`,
`fillMethod = Horizontal`, `fillOrigin` and `fillAmount` exactly as authored; `TickBars` still drives
the amount. `NamePlate`, `NameLabel`, `PowerBadge` and `hpFill`/`staminaFill` bindings are unchanged.

## Open items

1. **NextArrow is present but inert.** Its `Button.onClick` is empty and `interactable = false`; no
   `SquadPortraitStrip` method pages the squad tabs forward, so wiring it would be invented behaviour.
2. **The clock is re-pinned at runtime.** `WorldHUDController.EnsureBottomDayTimeLayout` gives the
   plate and label the same full rect, 12 px from the right, and right-aligns the label; the authored
   text-region rect is what the prefab shows, not what the game shows.
3. **The bottom row is flattened at runtime.** `EnsureBottomSquadTabRowLayout` sets one row height and
   `childForceExpandHeight = true`; the v3 per-button heights (34–39 design) become one height.
4. **`BuildToggle` has no v3 element** and still occupies the tab row.
5. **Crown, PowerBadge, SelectOverlay and NamePlate remain** over the v3 card; the design draws none of
   them, but they carry runtime state (leader marker, power value, selection, live name).
6. **`Backdrop_World` is not applied** — it is the mock's world plate, not HUD chrome.
7. **Scene overrides are not cleared.** `World.unity` and `Quick Play.unity` are never opened; a prefab
   override on a rect or sprite would keep the old value.
8. **`AddSquad` has one art for both states**; v3 publishes no distinct hover plate.

## Rollback

`git checkout` of the prefab is **not** authorised. `Apply` writes the full prefab text to
`artifacts/icon-sheet/live/WorldHUDCanvas.prefab.bak` **before** saving; restore from that file. Always
run `DryRun` first.
