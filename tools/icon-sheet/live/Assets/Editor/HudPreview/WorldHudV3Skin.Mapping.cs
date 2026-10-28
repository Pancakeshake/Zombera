#if UNITY_EDITOR
// WorldHudV3Skin.Mapping.cs
//
// The v3 element -> prefab node table, in code. Every method reads an element from the spec, resolves the
// sprite by NAME from the preview publish folder, and writes only the fields that differ.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor.HudPreview
{
    public static partial class WorldHudV3Skin
    {
        private static readonly string[] TabElements =
        {
            "Tab_F1_Squad", "Tab_F2_Inventory", "Tab_F3_Crafting", "Tab_F4_Map",
            "Tab_F5_Missions", "Tab_F6_Formations", "Tab_F7_Jobs", "Tab_F8_Factions"
        };

        private static readonly string[] TabNodes =
        {
            "Tab_Squad", "Tab_Inventory", "Tab_Crafting", "Tab_Map",
            "Tab_Missions", "Tab_Formations", "Tab_Jobs", "Tab_Factions"
        };

        private static readonly string[] SpeedElements = { "Pause", "Speed1x", "Speed2x", "Speed4x" };
        private static readonly string[] SpeedNodes = { "Btn_Pause", "Btn_1x", "Btn_2x", "Btn_4x" };

        private static readonly string[] ActionElements =
        {
            "ActShield", "ActTarget", "ActGroup", "ActWarning", "ActGrid"
        };

        private static readonly string[] ActionNodes =
        {
            "QuickFormation_DEF", "QuickFormation_SPR", "QuickFormation_WDG",
            "QuickFormation_CIR", "QuickFormation_SPW"
        };

        private static readonly Dictionary<string, string> ActionSelected = new()
        {
            { "IconBtn_Shield", "IconBtn_Shield_Red" },
            { "IconBtn_Target", "IconBtn_Target_Red" },
            { "IconBtn_Group", "IconBtn_Group_Red" },
            { "IconBtn_Warning", "IconBtn_Warning_Red" },
            { "IconBtn_Grid", "IconBtn_Grid_Red" }
        };

        private static void MapAll(PatchContext context)
        {
            MapBackplates(context);
            MapTopTabs(context);
            MapSpeed(context);
            MapBottomChrome(context);
            MapSquadTabs(context);
            MapFormation(context);
            MapClock(context);
            MapDecorativePlate(context);
            MapCards(context);
            NoteOpenItems(context);
        }

        private static float RowHeight(PatchContext context)
        {
            return 36f * context.ScaleY;
        }

        // ── backplates and top bar ──────────────────────────────────────────────

        private static void MapBackplates(PatchContext context)
        {
            var top = context.Element("Backplate_Top");
            if (top != null)
            {
                SetImage(context, "TopBar", context.Sprite(top.sprite), top.sprite, true);
                SetDesignRect(context, "TopBar", top);
            }

            var bottom = context.Element("Backplate_Bottom");
            if (bottom == null) return;
            SetImage(context, "BottomBar", null, "(none)", false);
            SetImageColor(context, "BottomBar", ParseColor(bottom.color));
            SetDesignRect(context, "BottomBar", bottom);
        }

        private static void MapTopTabs(PatchContext context)
        {
            SetGroup(context, "TopBar/TabsGroup", -6f * context.ScaleX, 13, 0, 2, 2, TextAnchor.MiddleLeft);
            SetRegion(context, "TopBar/TabsGroup", new Vector2(0f, 0f), new Vector2(0.70694f, 1f));

            for (var i = 0; i < TabElements.Length; i++)
            {
                var element = context.Element(TabElements[i]);
                if (element == null) continue;

                SplitState(context, element.sprite, out var resting, out var selected);
                var path = "TopBar/TabsGroup/" + TabNodes[i];
                SetImage(context, path, context.Sprite(resting), resting, true);
                SetImage(context, path + "/Selected", context.Sprite(selected), selected, false);
                SetActive(context, path + "/Selected", false);
                EnsureLastChild(context, path + "/Selected");
                SetLayoutElement(context, path, element.w * context.ScaleX, element.h * context.ScaleY);
            }
        }

        private static void MapSpeed(PatchContext context)
        {
            SetGroup(context, "TopBar/TimeGroup", 0.67f * context.ScaleX, 0, 0, 12, 0, TextAnchor.MiddleLeft);
            SetRegion(context, "TopBar/TimeGroup", new Vector2(0.70694f, 0f), new Vector2(1f, 1f));

            for (var i = 0; i < SpeedElements.Length; i++)
            {
                var element = context.Element(SpeedElements[i]);
                if (element == null) continue;

                SplitState(context, element.sprite, out var resting, out var selected);
                var path = "TopBar/TimeGroup/" + SpeedNodes[i];
                SetImage(context, path, context.Sprite(resting), resting, true);
                SetImage(context, path + "/Selected", context.Sprite(selected), selected, false);
                SetActive(context, path + "/Selected", false);
                EnsureLastChild(context, path + "/Selected");
                SetLayoutElement(context, path, element.w * context.ScaleX, element.h * context.ScaleY);
            }
        }

        // ── bottom bar chrome ───────────────────────────────────────────────────

        private static void MapBottomChrome(PatchContext context)
        {
            var row = RowHeight(context);
            MapAddSquad(context, row);
            MapBarToggle(context, row);
            MapNextArrow(context, row);

            // The runtime OWNS the row height: EnsureBottomSquadTabRowLayout overwrites the rect from these
            // fields, so leaving them at 38 would flatten the v3 row after the prefab looked right.
            var hud = context.Root.GetComponent<WorldHUDController>();
            SetFloatField(context, hud, string.Empty, "bottomSquadsTabHeight", row);
            SetFloatField(context, hud, string.Empty, "bottomBarCollapsedHeight", row + 6f);
        }

        private static void MapAddSquad(PatchContext context, float row)
        {
            var add = context.Element("AddSquad");
            if (add == null) return;
            var path = "BottomBar/SquadPageTabs/AddSquadTab";
            var sprite = context.Sprite(add.sprite);
            SetImage(context, path, sprite, add.sprite, true);
            SetButtonSpriteState(context, path, sprite);
            SetLayoutElement(context, path, add.w * context.ScaleX, row);
        }

        private static void MapBarToggle(PatchContext context, float row)
        {
            var arrow = context.Element("CollapseArrow");
            if (arrow == null) return;

            var path = "BottomBar/SquadPageTabs/BarToggle";
            var sprite = context.Sprite(arrow.sprite);
            SetImage(context, path, sprite, arrow.sprite, true);
            SetRotation(context, path, arrow.rot);
            SetLayoutElement(context, path, arrow.w * context.ScaleX, row);

            var hud = context.Root.GetComponent<WorldHUDController>();
            SetSpriteField(context, hud, string.Empty, "bottomBarCollapsePlate", sprite, arrow.sprite);
            SetSpriteField(context, hud, string.Empty, "bottomBarExpandPlate", sprite, arrow.sprite);
        }

        private static void MapNextArrow(PatchContext context, float row)
        {
            var next = context.Element("NextArrow");
            if (next == null) return;

            var parent = "BottomBar/SquadPageTabs";
            var rect = EnsureImage(context, parent, "NextArrow");
            if (rect == null) return;

            var path = parent + "/NextArrow";
            SetImage(context, path, context.Sprite(next.sprite), next.sprite, true);
            SetLayoutElement(context, path, next.w * context.ScaleX, row);
            var button = EnsureButton(context, rect, parent, "NextArrow");
            SetInteractable(context, path, button, false);
            if (rect.GetSiblingIndex() != 1)
            {
                var before = rect.GetSiblingIndex().ToString();
                rect.SetSiblingIndex(1);
                context.Change(path, "siblingIndex", before, "1");
            }
        }

        // ── squad tabs, formations, clock ───────────────────────────────────────

        private static void MapSquadTabs(PatchContext context)
        {
            var row = RowHeight(context);
            var strip = ResolveStrip(context);

            // THE TABS CARRY LIVE LABELS, so the plates must be blank. The baked "Squad N" tiles would
            // repeat the label; one shared plate pair is all the strip can hold, and the runtime repaints
            // every tab from it. TopBtn_Plate_A is the closest aspect to the 133x41 v3 tab rect
            // (2.46 against 3.22, where Button_Blank_B would be 4.12 and Button_Primary 4.67).
            const string resting = "TopBtn_Plate_A";
            const string selected = "TopBtn_Plate_A_Selected";
            for (var index = 1; index <= 4; index++)
            {
                var element = context.Element("SquadTab" + index);
                if (element == null) continue;
                var path = "BottomBar/SquadPageTabs/SquadTab_" + index;
                SetImage(context, path, context.Sprite(resting), resting, true);
                SetLayoutElement(context, path, element.w * context.ScaleX, row);
            }

            var tab1 = context.Element("SquadTab1");
            if (tab1 == null || strip == null) return;
            SetSpriteField(context, strip, "BottomBar/PortraitStrip", "squadTabPlate",
                context.Sprite(resting), resting);
            SetSpriteField(context, strip, "BottomBar/PortraitStrip", "squadTabPlateSelected",
                context.Sprite(selected), selected);
            SetFloatField(context, strip, "BottomBar/PortraitStrip", "squadTabHeight", row);
            SetFloatField(context, strip, "BottomBar/PortraitStrip", "squadTabWidth",
                tab1.w * context.ScaleX);
            SetFloatField(context, strip, "BottomBar/PortraitStrip", "portraitSlotWidth",
                180f * context.ScaleX);
            SetFloatField(context, strip, "BottomBar/PortraitStrip", "portraitSlotHeight",
                128f * context.ScaleY);
            SetIntField(context, strip, "BottomBar/PortraitStrip", "slotsPerSquadTab", 9);
            SetColorField(context, strip, "BottomBar/PortraitStrip", "hpLow", Color.white);
            SetColorField(context, strip, "BottomBar/PortraitStrip", "hpFull", Color.white);
        }

        private static void MapFormation(PatchContext context)
        {
            var row = RowHeight(context);
            var strip = ResolveStrip(context);
            var widest = 0f;

            for (var i = 0; i < ActionElements.Length; i++)
            {
                var element = context.Element(ActionElements[i]);
                if (element == null) continue;
                var path = "BottomBar/SquadPageTabs/QuickFormationStrip/" + ActionNodes[i];
                var sprite = context.Sprite(element.sprite);
                if (sprite == null) continue;

                SetImage(context, path, sprite, element.sprite, true);
                SetLayoutElement(context, path, element.w * context.ScaleX, row);
                widest = Mathf.Max(widest, element.w * context.ScaleX);

                var selectedName = ActionSelected.TryGetValue(element.sprite, out var found)
                    ? found
                    : element.sprite;
                var selected = context.Sprite(selectedName);
                SetBindingSprite(context, strip, path, i, "resting", sprite);
                if (selected != null) SetBindingSprite(context, strip, path, i, "selected", selected);
            }

            if (strip == null) return;
            SetFloatField(context, strip, "BottomBar/PortraitStrip", "quickFormationButtonHeight", row);
            SetFloatField(context, strip, "BottomBar/PortraitStrip", "quickFormationButtonWidth", widest);
        }

        private static void MapClock(PatchContext context)
        {
            var clock = context.Element("Clock");
            if (clock == null) return;

            // THE CLOCK TEXT IS LIVE, so the plate must be blank. Clock_Plate bakes "DAY 3 | 11:11";
            // Clock_Plate_Blank is derived from it with that text erased and is copied in with the other
            // derived sprites (sheets.json 'derived').
            const string blank = "Clock_Plate_Blank";
            SetImage(context, "BottomBar/DayTimePlate", context.Sprite(blank), blank, false);
            SetDesignRect(context, "BottomBar/DayTimePlate", clock);
            SetClockTextRect(context, clock);

            var hud = context.Root.GetComponent<WorldHUDController>();
            SetFloatField(context, hud, string.Empty, "dayTimePlateAspect", clock.w / clock.h);
        }

        /// <summary>
        ///     Puts the live label over the plate's text region, right of the sun divider and inside the
        ///     inner border. The fractions are measured from Clock_Plate_Blank (281x58): x 89..260,
        ///     y 13..46 from the top.
        /// </summary>
        private static void SetClockTextRect(PatchContext context, WorldHudV3Element clock)
        {
            var x0 = (clock.x + clock.w * (89f / 281f)) * context.ScaleX;
            var x1 = (clock.x + clock.w * (260f / 281f)) * context.ScaleX;
            var top = (clock.y + clock.h * (13f / 58f)) * context.ScaleY;
            var bottom = (clock.y + clock.h * (46f / 58f)) * context.ScaleY;
            var canvasWidth = context.Spec.design.width * context.ScaleX;
            var canvasHeight = context.Spec.design.height * context.ScaleY;

            SetCornerRect(context, "BottomBar/DayTimeBottomRight", new Vector2(1f, 0f),
                new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(x1 - canvasWidth, canvasHeight - bottom),
                new Vector2(x1 - x0, bottom - top), 0f);
        }

        private static void MapDecorativePlate(PatchContext context)
        {
            var plate = context.Element("DecorativePlate");
            if (plate == null) return;

            var rect = EnsureImage(context, "BottomBar", "DecorativePlate");
            if (rect == null) return;

            var path = "BottomBar/DecorativePlate";
            SetImage(context, path, context.Sprite(plate.sprite), plate.sprite, false);
            SetDesignRect(context, path, plate);

            // Behind the cards and the clock, which are later siblings in this bar.
            if (rect.GetSiblingIndex() != 0)
            {
                var before = rect.GetSiblingIndex().ToString();
                rect.SetSiblingIndex(0);
                context.Change(path, "siblingIndex", before, "0");
            }
        }

        private static SquadPortraitStrip ResolveStrip(PatchContext context)
        {
            var found = context.Find("BottomBar/PortraitStrip");
            var strip = found != null ? found.GetComponent<SquadPortraitStrip>() : null;
            if (strip == null) context.Error("BottomBar/PortraitStrip has no SquadPortraitStrip");
            return strip;
        }

        // ── limitations worth stating in the report ─────────────────────────────

        private static void NoteOpenItems(PatchContext context)
        {
            context.Note("open item: NextArrow's Button has no onClick listener and interactable=false; no "
                         + "squad-paging method exists to wire it to.");
            context.Note("open item: card Chip/Plus/Badge parts are decorative, non-raycast Images (no Button).");
            context.Note("open item: the squad tabs share one blank plate pair (TopBtn_Plate_A); the four "
                         + "labels carry the squad names, and per-tab art would need a gameplay change.");
            context.Note("authored all nine cards: Portrait_5..Portrait_8 duplicate Portrait_1 with their own "
                         + "SquadPortraitSlot references, so the runtime clone path never runs.");
            context.Note("open item: Backdrop_World is the mock's world plate and is deliberately not applied.");
            context.Note("open item: BuildToggle has no v3 element and still occupies the tab row.");
            context.Note("open item: Crown, PowerBadge, SelectOverlay and NamePlate have no v3 element and remain.");
            context.Note("open item: the runtime re-pins the clock plate and label to one full rect 12 px from "
                         + "the right, overriding the authored text-region rect.");
            context.Note("open item: the runtime flattens the bottom row to one height (childForceExpandHeight).");
        }

        /// <summary>
        ///     Derives the two state names. A spec sprite that is already the selected tile may have no published
        ///     resting counterpart (SquadTab_1 is the one case); then the selected art is used for both states and
        ///     the limitation is recorded as a note, not hidden.
        /// </summary>
        private static void SplitState(PatchContext context, string sprite, out string resting, out string selected)
        {
            const string suffix = "_Selected";
            if (!string.IsNullOrEmpty(sprite) && sprite.EndsWith(suffix, System.StringComparison.Ordinal))
            {
                selected = sprite;
                resting = sprite.Substring(0, sprite.Length - suffix.Length);
                if (context.TrySprite(resting) != null) return;

                context.Note("no resting variant for " + sprite + "; the selected tile is used for both states");
                resting = sprite;
                return;
            }

            resting = sprite;
            selected = string.IsNullOrEmpty(sprite) ? sprite : sprite + suffix;
        }
    }
}
#endif
