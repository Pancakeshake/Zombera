using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Restyles the world HUD's Squad panel: removes the four dead action buttons, gives the panel the
    ///     same textured background the top and bottom bars use, clears the stacked container backgrounds so
    ///     the body area reads as one surface, moves the member portraits into the header in place of the
    ///     "SQUAD OVERVIEW" title, re-arts the squad-page buttons and member cards to match the bottom bar,
    ///     and AUTHORS the two-tier stat rows into the prefab.
    /// </summary>
    /// <remarks>
    ///     WHY THE STAT ROWS ARE AUTHORED HERE AND NOT GENERATED AT RUNTIME. They used to be built by
    ///     <c>SquadTabUnitStatsController</c> on <c>OnEnable</c>, cloning an authored row as a template. That
    ///     made the card invisible in the Scene View — generated objects exist only while the game runs — so
    ///     it could not be laid out or inspected without entering play mode, and the template had to be kept
    ///     alive in the prefab for the scheme to work. Building them here makes each row a real, selectable,
    ///     editable prefab node, named <c>Stat_&lt;UnitStatKey&gt;</c>.
    ///     <para>
    ///         WHY A PATCH AND NOT A REBUILD. <c>WorldHUDCanvas.prefab</c> is the source of truth for the
    ///         world HUD and nothing regenerates it; see <see cref="WorldHudPrefabAsset" />. This edits it in
    ///         place and then RE-READS the saved asset to prove the write landed.
    ///     </para>
    ///     <para>
    ///         IDEMPOTENT BY CONSTRUCTION. Every step resolves what is already there by name and returns early
    ///         when it is already in the target state, so re-running cannot duplicate nodes.
    ///     </para>
    ///     <para>
    ///         It QUEUES rather than running inline: loading and re-saving a ~95k-line prefab is exactly the
    ///         work AGENTS.md section 9 keeps off the MCP request thread.
    ///     </para>
    /// </remarks>
    public static class WorldHudPrefabSquadPanelPatch
    {
        private const string SquadPanelPath = "Panels/SquadPanel";
        private const string StatsGridPath = "Body/DetailsArea/SkillsCard/StatsGrid";
        private const string SkillModalPath = "Body/DetailsArea/SkillsCard/SkillInfoModal";
        private const string SkillModalCloseButtonName = "CloseButton";
        private const string PortraitModelPath = "BottomBar/PortraitStrip/Portrait_0";
        private const string SquadTabModelPath = "BottomBar/SquadPageTabs/SquadTab_1";

        private const string StatsStackName = "StatsStack";
        private const string StatRowTemplateName = "StatRowTemplate";
        private const string StatRowPrefix = "Stat_";
        private const string StatRowContainerName = "StatRow";
        private const string SectionRowsName = "SectionRows";
        private const string LegacySectionColumnsName = "SectionColumns";
        private const string StatValueChildName = "Value";
        private const string StatLabelChildName = "Label";
        private const string SectionHeaderName = "SectionHeader";

        /// <summary>Tall enough to hold a member portrait card at the bottom bar's own 140 px size.</summary>
        private const float HeaderHeight = 160f;

        /// <summary>The bottom bar's portrait card size. Matched exactly so the cards are identical.</summary>
        private const float PortraitCardSize = 140f;

        /// <summary>
        ///     Gap between the bottom of the header and the top of the body.
        /// </summary>
        /// <remarks>
        ///     The body's top inset is <c>-(HeaderHeight + BodyTopGap)</c>, derived rather than authored
        ///     independently. An earlier revision grew the header from 84 to 160 without moving the body,
        ///     whose top inset was still -88 (correct for the old 84 px header), so the body sat ~72 px up
        ///     behind the header. Deriving it means the two cannot drift apart again.
        /// </remarks>
        private const float BodyTopGap = 7f;

        /// <summary>Left, right and bottom inset of the body, matching the panel's own margins.</summary>
        private const float BodyMargin = 6f;

        private const float StatRowHeight = 38f;
        private const float StatCellSpacing = 4f;
        private const float StatRowFontSize = 18f;

        /// <summary>
        ///     Section heading height and font size.
        /// </summary>
        /// <remarks>
        ///     Raised from 18/13. At 13 px the headings were smaller than the card's own 32 px "SKILLS" title
        ///     and read as stray labels rather than section titles. These two must move together — the height
        ///     has to hold the font — which is why they are adjacent constants.
        /// </remarks>
        private const float StatSectionHeaderHeight = 36f;

        private const float StatSectionHeaderFontSize = 22f;

        private const float StatSectionSpacing = 6f;
        private const int StatColumnCount = 2;

        /// <summary>Width reserved for a stat's value inside its row, with the label taking the rest.</summary>
        private const float StatValueWidth = 64f;

        // ── Skill modal geometry ─────────────────────────────────────────────────────────────

        /// <summary>
        ///     Width of the unit-summary column, as a fraction of the details area.
        /// </summary>
        /// <remarks>
        ///     Narrowed from 0.34, then widened back to 0.24: at 0.18 the selected unit's name — 32 px text —
        ///     wrapped onto two lines and collided with the Health readout beneath it. 0.24 holds the longest
        ///     name plus its margins on one line.
        /// </remarks>
        private const float SummaryColumnFraction = 0.24f;

        /// <summary>
        ///     Where the stats grid ends and the skill modal begins, as a fraction of their shared card.
        /// </summary>
        /// <remarks>
        ///     The two are siblings inside the skills card and split it evenly, so each gets half the width
        ///     to the right of the summary column instead of the modal covering the grid outright.
        /// </remarks>
        private const float StatsGridWidthFraction = 0.5f;

        /// <summary>
        ///     Authored geometry of the skill modal's content stack: child name to (height, top offset, font
        ///     size), in the modal's own units.
        /// </summary>
        /// <remarks>
        ///     ABSOLUTE VALUES, NOT A MULTIPLIER. The previous revision multiplied each child's height, top
        ///     offset and font size by a scale factor IN PLACE. That is not idempotent, and this patch is
        ///     meant to be re-runnable: every run multiplied the stack again, so after four runs the modal's
        ///     content was 1.3^4 — roughly 2.9x — too large and its blocks overlapped each other. Absolute
        ///     values give the same result on the first run and on the hundredth.
        /// </remarks>
        private static readonly (string Name, float Height, float TopOffset, float FontSize)[] SkillModalLayout =
        {
            ("Title", 48f, 8f, 30f),
            ("Level", 44f, 60f, 23f),
            ("Xp", 44f, 108f, 20f),
            ("HowToHeader", 42f, 156f, 20f),
            ("HowToBody", 110f, 202f, 20f),
            ("EffectsHeader", 40f, 316f, 20f)
        };

        private const string SkillModalEffectsBodyName = "EffectsBody";

        /// <summary>Top inset of the effects body as authored. It fills the modal's remainder.</summary>
        private const float SkillModalEffectsBodyTopInset = 360f;

        private const float SkillModalEffectsBodyBottomInset = 10f;

        private const float SkillModalEffectsBodyFontSize = 20f;

        /// <summary>Vertical rhythm of the summary lines in the details card.</summary>
        private const float SummaryLineSpacing = 52f;

        private const float SummaryFirstLineOffset = -70f;

        // ── Skill modal preview ──────────────────────────────────────────────────────────────

        private const string SkillModalRootField = "skillInfoModalRoot";
        private const string SkillModalTitleField = "skillInfoTitleText";
        private const string SkillModalLevelField = "skillInfoLevelText";
        private const string SkillModalXpField = "skillInfoXpText";
        private const string SkillModalHowToField = "skillInfoHowToLevelText";
        private const string SkillModalEffectsField = "skillInfoEffectsText";

        /// <summary>
        ///     Which stat the modal previews in the editor.
        /// </summary>
        /// <remarks>
        ///     Deliberately NOT its own constant: it reads the controller's
        ///     <see cref="SquadTabUnitStatsController.DefaultSkillInfoStat" />, which is also the stat the panel
        ///     opens on at runtime. Two constants for one decision is how a preview ends up advertising a stat
        ///     the panel never actually opens with.
        /// </remarks>
        private const UnitStatKey PreviewStatKey = SquadTabUnitStatsController.DefaultSkillInfoStat;

        /// <summary>
        ///     Level the preview is computed at.
        /// </summary>
        /// <remarks>
        ///     Mid-range, not 1. At level 1 every effect evaluates to +0%, which is accurate but useless for
        ///     judging the panel: the strings are at their shortest and wrap differently from real play. Level
        ///     50 produces representative copy and realistic line lengths.
        /// </remarks>
        private const int PreviewStatLevel = 50;

        /// <summary>Nodes that carry the bars' background texture. Only the panel and its header now.</summary>
        private static readonly string[] BackgroundTargets = { string.Empty, "PanelHeader" };

        /// <summary>
        ///     Layout containers whose own <c>Image</c> is removed.
        /// </summary>
        /// <remarks>
        ///     Every one of these sat on top of <c>SquadPanel</c> carrying the SAME <c>Topbar</c> sprite, so
        ///     the body area was four stacked copies of one texture and each nested region read as a
        ///     different shade — the visible "seams" between the body, the details area and the cards. They
        ///     are pure layout containers; the panel owns the background. The components are removed rather
        ///     than tinted to alpha 0 so the Inspector does not still show an image on them.
        /// </remarks>
        private static readonly string[] StrippedContainerPaths =
        {
            "Body",
            "Body/RosterBG",
            "Body/DetailsArea",
            "Body/DetailsArea/SummaryCard",
            "Body/DetailsArea/SkillsCard"
        };

        [MenuItem("Tools/World/HUD — Patch Squad Panel (bars, portraits, buttons)", priority = -498)]
        public static void PatchFromMenu()
        {
            Patch();
        }

        /// <summary>MCP entry point. Queued, verified, and safe to re-run.</summary>
        public static string QueuePatchSquadPanel()
        {
            return EditorJobQueue.TryBegin(
                "hud-prefab-patch-squad-panel",
                () =>
                {
                    Patch();

                    var verify = Verify();
                    return verify.Length == 0
                        ? EditorJobResult.Success("squad panel patched and verified")
                        : EditorJobResult.Failure("squad panel verification failed", verify.ToString());
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static void Patch()
        {
            var prefabPath = WorldHudPrefabAsset.Path;
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
            {
                Debug.LogError($"[WorldHudPrefabSquadPanel] Could not load prefab at '{prefabPath}'.");
                return;
            }

            try
            {
                var squad = root.transform.Find(SquadPanelPath);
                var portraitModel = root.transform.Find(PortraitModelPath);
                var squadTabModel = root.transform.Find(SquadTabModelPath);

                if (squad == null)
                {
                    Debug.LogError($"[WorldHudPrefabSquadPanel] '{SquadPanelPath}' is missing from the prefab.");
                    return;
                }

                var barSprite = ResolveBarBackgroundSprite(root);
                if (barSprite == null)
                    Debug.LogWarning("[WorldHudPrefabSquadPanel] No Topbar sprite found; panel backgrounds unchanged.");

                RemoveDeadActionButtons(squad);
                ApplyBarBackground(squad, barSprite);
                StripContainerBackgrounds(squad);

                if (portraitModel == null)
                {
                    Debug.LogWarning(
                        $"[WorldHudPrefabSquadPanel] '{PortraitModelPath}' is missing; member card art unchanged. " +
                        "The bottom bar portraits are the model for this.");
                }
                else
                {
                    RestyleMemberPortraits(squad, portraitModel);
                }

                MovePortraitsIntoHeaderAndDropTitle(squad);
                RemoveRosterCaption(squad);
                RemoveRoleLine(squad);
                RestyleSquadPageButtons(squad, squadTabModel);
                LayoutBody(squad);
                SplitDetailsAreaColumns(squad);
                ResetGridAndModalTransforms(squad);
                BuildStatSections(squad);
                ApplySkillModalPreview(squad);

                WorldHudPrefabAsset.NormalizeHudTextOverflow(root.transform);

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log("[WorldHudPrefabSquadPanel] Patched the Squad panel.", root);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ── Stats card ───────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Authors one <c>Stat_&lt;UnitStatKey&gt;</c> row per trainable stat, grouped under three
        ///     section headers, inside <c>StatsGrid</c>.
        /// </summary>
        /// <remarks>
        ///     The authored eleven <c>Stat_*</c> rows are retired. Their art is not lost: the first one is
        ///     copied to <c>StatRowTemplate</c> and every new row is cloned from that, so the plate image,
        ///     label and value styling and the Button that opens the skill modal all carry over. The template
        ///     is kept — inactive, so layout skips it — because it is what makes a later re-run able to add a
        ///     stat without a hand-authored row.
        /// </remarks>
        private static void BuildStatSections(Transform squad)
        {
            var grid = squad.Find(StatsGridPath);
            if (grid == null)
            {
                Debug.LogWarning($"[WorldHudPrefabSquadPanel] '{StatsGridPath}' is missing; stat rows unchanged.");
                return;
            }

            // Already built: the stack is the marker, so a re-run cannot duplicate the rows.
            if (grid.Find(StatsStackName) is RectTransform existingStack)
            {
                // An older revision laid the rows out as a fixed-cell grid inside "SectionColumns". Those
                // cells cannot fill the card, so they are REBUILT as flexible rows rather than restyled —
                // there is no styling that turns a fixed cell size into a flexible one.
                if (existingStack.Find(LegacySectionColumnsName) == null)
                {
                    ApplySectionHeaderStyle(existingStack);
                    ApplyRowStyle(existingStack);
                    return;
                }

                Object.DestroyImmediate(existingStack.gameObject);
            }

            var template = ResolveOrCaptureRowTemplate(grid);
            if (template == null)
            {
                Debug.LogWarning(
                    "[WorldHudPrefabSquadPanel] No Stat_* row and no StatRowTemplate found to clone from; " +
                    "stat rows unchanged.");
                return;
            }

            RetireAuthoredStatRows(grid, template);

            var gridLayout = grid.GetComponent<GridLayoutGroup>();
            if (gridLayout != null) Object.DestroyImmediate(gridLayout);

            var stack = NewRect(StatsStackName, grid);
            StretchToParent(stack);
            var stackLayout = stack.gameObject.AddComponent<VerticalLayoutGroup>();
            stackLayout.spacing = StatSectionSpacing;
            stackLayout.padding = new RectOffset(0, 0, 0, 0);
            stackLayout.childControlWidth = true;
            stackLayout.childControlHeight = true;
            stackLayout.childForceExpandWidth = true;
            stackLayout.childForceExpandHeight = false;
            stackLayout.childAlignment = TextAnchor.UpperLeft;

            var font = ResolveRowFont(template);
            BuildSection(stack, "ATTRIBUTES", new Color(0.95f, 0.83f, 0.55f, 1f), font, template,
                ToKeys(UnitStatCatalog.AllAttributeTypes));
            BuildSection(stack, "SKILLS", new Color(0.95f, 0.83f, 0.55f, 1f), font, template,
                ToKeys(UnitStatCatalog.AllSkillTypes));
            BuildSection(stack, "DERIVED (FROM CONSTITUTION)", new Color(0.62f, 0.76f, 0.90f, 1f), font, template,
                new[] { UnitStatKey.Toughness });

            ApplySectionHeaderStyle(stack);
        }

        /// <summary>
        ///     Re-applies the section heading size to every heading already under the stack.
        /// </summary>
        /// <remarks>
        ///     Exists so a heading size change does not require tearing the rows down and rebuilding them: the
        ///     patch treats an existing <c>StatsStack</c> as "already built" to stay idempotent, and without
        ///     this the styling change would silently not apply on a re-run.
        /// </remarks>
        private static void ApplySectionHeaderStyle(RectTransform stack)
        {
            var all = stack.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i].name != SectionHeaderName) continue;

                var layout = all[i].GetComponent<LayoutElement>();
                if (layout != null)
                {
                    layout.preferredHeight = StatSectionHeaderHeight;
                    layout.minHeight = StatSectionHeaderHeight;
                }

                var text = all[i].GetComponentInChildren<TMP_Text>(true);
                if (text != null) text.fontSize = StatSectionHeaderFontSize;
            }
        }

        /// <summary>
        ///     Re-applies the row sizing to rows that are already built, without rebuilding them.
        /// </summary>
        /// <remarks>
        ///     Exists for the same reason as <see cref="ApplySectionHeaderStyle" />: the stack being present
        ///     means "already built", so a row-height or font change would otherwise silently not apply.
        /// </remarks>
        private static void ApplyRowStyle(RectTransform stack)
        {
            var all = stack.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
            {
                var t = all[i];

                if (t.name == StatRowContainerName)
                {
                    var rowElement = t.GetComponent<LayoutElement>();
                    if (rowElement != null)
                    {
                        rowElement.preferredHeight = StatRowHeight;
                        rowElement.minHeight = StatRowHeight;
                    }

                    continue;
                }

                if (t.name != SectionRowsName) continue;

                var element = t.GetComponent<LayoutElement>();
                if (element == null) continue;

                // childCount IS the row count. SectionRows' children are the row containers, each of which
                // holds up to StatColumnCount cells — dividing by the column count here divides twice, and
                // that is what made every section too short: ATTRIBUTES was given 80px for 3 rows needing
                // 122, so its last row spilled into the SKILLS heading below it.
                element.preferredHeight = SectionRowsHeight(t.childCount);
                element.minHeight = element.preferredHeight;

                // Rows themselves are visited by the loop above; nothing else to do here.
            }

            for (var i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (!t.name.StartsWith(StatRowPrefix, System.StringComparison.Ordinal)) continue;
                if (t.name.Contains("Template")) continue;
                if (!System.Enum.TryParse<UnitStatKey>(t.name.Substring(StatRowPrefix.Length), false, out var key)) continue;

                StyleRowText(t, key, null);
            }
        }

        private static UnitStatKey[] ToKeys(UnitAttributeType[] attributes)
        {
            var keys = new UnitStatKey[attributes.Length];
            for (var i = 0; i < attributes.Length; i++) keys[i] = attributes[i].ToStatKey();
            return keys;
        }

        private static UnitStatKey[] ToKeys(UnitSkillType[] skills)
        {
            var keys = new UnitStatKey[skills.Length];
            for (var i = 0; i < skills.Length; i++) keys[i] = skills[i].ToStatKey();
            return keys;
        }

        /// <summary>
        ///     Returns the row to clone from: the existing template if there is one, otherwise a copy of the
        ///     first authored row.
        /// </summary>
        private static Transform ResolveOrCaptureRowTemplate(Transform grid)
        {
            var existingTemplate = grid.Find(StatRowTemplateName);
            if (existingTemplate != null) return existingTemplate;

            Transform source = null;
            for (var i = 0; i < grid.childCount; i++)
            {
                var child = grid.GetChild(i);
                if (!child.name.StartsWith(StatRowPrefix, System.StringComparison.Ordinal)) continue;

                source = child;
                break;
            }

            if (source == null) return null;

            var clone = Object.Instantiate(source.gameObject, grid);
            clone.name = StatRowTemplateName;
            clone.SetActive(false);
            return clone.transform;
        }

        /// <summary>
        ///     Hides and destroys the eleven authored rows, keeping <paramref name="keep" />.
        /// </summary>
        /// <remarks>
        ///     Deactivated before destruction: <c>DestroyImmediate</c> is immediate here, but deactivating
        ///     first means the layout never sees both the old rows and the new sections in one pass.
        /// </remarks>
        private static void RetireAuthoredStatRows(Transform grid, Transform keep)
        {
            for (var i = grid.childCount - 1; i >= 0; i--)
            {
                var child = grid.GetChild(i);
                if (child == keep) continue;
                if (!child.name.StartsWith(StatRowPrefix, System.StringComparison.Ordinal)) continue;

                child.gameObject.SetActive(false);
                Object.DestroyImmediate(child.gameObject);
            }
        }

        private static TMP_FontAsset ResolveRowFont(Transform template)
        {
            var label = template.Find(StatLabelChildName);
            var text = label != null ? label.GetComponent<TMP_Text>() : null;
            return text != null ? text.font : null;
        }

        /// <summary>
        ///     Builds one section: a heading, then rows of two flexible cells.
        /// </summary>
        /// <remarks>
        ///     ROWS OF FLEXIBLE CELLS, NOT A FIXED-CELL GRID. The previous revision used a
        ///     <c>GridLayoutGroup</c> with a fixed 252 px cell, so two columns occupied 504 px of a 1239 px
        ///     card and left roughly 700 px empty. Resizing that with <c>localScale</c> is what stretched the
        ///     glyphs; flexible cells fill the width properly at every resolution instead.
        /// </remarks>
        private static void BuildSection(
            RectTransform parent,
            string header,
            Color headerColor,
            TMP_FontAsset font,
            Transform template,
            UnitStatKey[] keys)
        {
            BuildSectionHeader(parent, header, headerColor, font);

            var rows = Mathf.CeilToInt(keys.Length / (float)StatColumnCount);
            var rowsRoot = NewRect("SectionRows", parent);
            var rowsLayout = rowsRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            rowsLayout.spacing = StatCellSpacing;
            rowsLayout.padding = new RectOffset(0, 0, 0, 0);
            rowsLayout.childControlWidth = true;
            rowsLayout.childControlHeight = true;
            rowsLayout.childForceExpandWidth = true;
            rowsLayout.childForceExpandHeight = false;

            var rowsElement = rowsRoot.gameObject.AddComponent<LayoutElement>();
            rowsElement.preferredHeight = SectionRowsHeight(rows);
            rowsElement.minHeight = rowsElement.preferredHeight;
            rowsElement.flexibleHeight = 0f;

            for (var r = 0; r < rows; r++)
            {
                var rowRect = NewRect(StatRowContainerName, rowsRoot);
                var rowLayout = rowRect.gameObject.AddComponent<HorizontalLayoutGroup>();
                rowLayout.spacing = StatCellSpacing;
                rowLayout.childControlWidth = true;
                rowLayout.childControlHeight = true;
                rowLayout.childForceExpandWidth = true;
                rowLayout.childForceExpandHeight = true;

                var rowElement = rowRect.gameObject.AddComponent<LayoutElement>();
                rowElement.preferredHeight = StatRowHeight;
                rowElement.minHeight = StatRowHeight;
                rowElement.flexibleHeight = 0f;

                for (var c = 0; c < StatColumnCount; c++)
                {
                    var index = r * StatColumnCount + c;
                    if (index >= keys.Length)
                    {
                        // Spacer keeps the grid square. Without it a lone final cell stretches across the
                        // whole width and reads as a different kind of row.
                        var spacer = NewRect("CellSpacer", rowRect);
                        var spacerElement = spacer.gameObject.AddComponent<LayoutElement>();
                        spacerElement.flexibleWidth = 1f;
                        continue;
                    }

                    BuildStatRow(rowRect, keys[index], font, template);
                }
            }
        }

        private static float SectionRowsHeight(int rows)
        {
            return rows * StatRowHeight + Mathf.Max(0, rows - 1) * StatCellSpacing;
        }

        private static void BuildSectionHeader(RectTransform parent, string header, Color color, TMP_FontAsset font)
        {
            var rect = NewRect("SectionHeader", parent);
            var layout = rect.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = StatSectionHeaderHeight;
            layout.minHeight = StatSectionHeaderHeight;
            layout.flexibleHeight = 0f;

            var text = NewText(rect, header, StatSectionHeaderFontSize, color, font,
                TextAlignmentOptions.MidlineLeft);
            StretchToParent(text.rectTransform);
        }

        private static void BuildStatRow(RectTransform parent, UnitStatKey key, TMP_FontAsset font, Transform template)
        {
            if (template == null) return;

            var row = Object.Instantiate(template.gameObject, parent);
            row.name = StatRowPrefix + key;
            row.SetActive(true);

            var cellElement = row.GetComponent<LayoutElement>();
            if (cellElement == null) cellElement = row.AddComponent<LayoutElement>();
            cellElement.flexibleWidth = 1f;
            cellElement.preferredHeight = StatRowHeight;
            cellElement.minHeight = StatRowHeight;

            StyleRowText(row.transform, key, font);
        }

        /// <summary>
        ///     Names the label, writes the value placeholder, and sizes both to the row.
        /// </summary>
        /// <remarks>
        ///     The label is given the slack so the value lands at the row's right edge. Without that the pair
        ///     stays bunched at the left of a now much wider cell, which is what an empty 700 px gutter looked
        ///     like before.
        /// </remarks>
        private static void StyleRowText(Transform row, UnitStatKey key, TMP_FontAsset font)
        {
            var label = row.Find(StatLabelChildName);
            var labelText = label != null ? label.GetComponent<TMP_Text>() : null;
            if (labelText != null)
            {
                labelText.text = UnitStatCatalog.GetDisplayName(key);
                labelText.fontSize = StatRowFontSize;
                if (font != null) labelText.font = font;
            }

            if (label != null)
            {
                var labelElement = label.GetComponent<LayoutElement>();
                if (labelElement == null) labelElement = label.gameObject.AddComponent<LayoutElement>();
                labelElement.flexibleWidth = 1f;
            }

            var value = row.Find(StatValueChildName);
            var valueText = value != null ? value.GetComponent<TMP_Text>() : null;
            if (valueText != null)
            {
                valueText.text = "-";
                valueText.fontSize = StatRowFontSize;
                valueText.alignment = TextAlignmentOptions.MidlineRight;
                if (font != null) valueText.font = font;
            }

            if (value == null) return;

            var valueElement = value.GetComponent<LayoutElement>();
            if (valueElement == null) valueElement = value.gameObject.AddComponent<LayoutElement>();
            valueElement.preferredWidth = StatValueWidth;
            valueElement.minWidth = StatValueWidth;
            valueElement.flexibleWidth = 0f;
        }

        /// <summary>
        ///     Seeds the skill modal with a real worked example and makes it VISIBLE, so it can be laid out in
        ///     the Scene View.
        /// </summary>
        /// <remarks>
        ///     Clicking a stat row opens this modal at runtime, which means in the editor it never appears —
        ///     the whole panel was invisible and unlayoutable without entering play mode.
        ///     <para>
        ///         LEAVING IT ACTIVE IN THE PREFAB IS SAFE. <c>SquadTabUnitStatsController.OnEnable</c> calls
        ///         <c>HideSkillInfoModal()</c>, so entering play mode hides it immediately; the visible state
        ///         exists only in the editor.
        ///     </para>
        ///     <para>
        ///         THE TEXT IS REAL, NOT PLACEHOLDER. It comes from the same
        ///         <c>GetHowToLevelText</c> / <c>GetEffectsText</c> builders the runtime uses, fed a throwaway
        ///         level-50 <see cref="UnitStats" />. Duplicating the strings here would let the preview drift
        ///         from what a player actually sees, which is the one thing a layout preview must not do.
        ///     </para>
        /// </remarks>
        private static void ApplySkillModalPreview(Transform squad)
        {
            var controller = squad.GetComponent<SquadTabUnitStatsController>();
            if (controller == null)
            {
                Debug.LogWarning(
                    "[WorldHudPrefabSquadPanel] SquadPanel has no SquadTabUnitStatsController; " +
                    "skill modal preview skipped.");
                return;
            }

            var so = new SerializedObject(controller);

            var rootProp = so.FindProperty(SkillModalRootField);
            var modalRoot = rootProp != null ? rootProp.objectReferenceValue as GameObject : null;
            if (modalRoot == null)
            {
                Debug.LogWarning(
                    $"[WorldHudPrefabSquadPanel] '{SkillModalRootField}' is not wired on " +
                    "SquadTabUnitStatsController; skill modal preview skipped.");
                return;
            }

            modalRoot.SetActive(true);

            var probe = new GameObject("StatPreviewProbe");
            try
            {
                var stats = probe.AddComponent<UnitStats>();
                var keys = UnitStatCatalog.TrainableStatKeys;
                for (var i = 0; i < keys.Length; i++) stats.SetStat(keys[i], PreviewStatLevel);

                var level = stats.GetStatLevel(PreviewStatKey);
                var required = stats.GetStatExperienceRequiredForNextLevel(PreviewStatKey);

                SetPreviewText(so, SkillModalTitleField,
                    UnitStatCatalog.GetDisplayName(PreviewStatKey).ToUpperInvariant());
                SetPreviewText(so, SkillModalLevelField, $"Level: {level} / {UnitStats.MaxSkillLevel}");
                SetPreviewText(so, SkillModalXpField, $"XP: 0 / {required:0.#}   Total XP: 0");
                SetPreviewText(so, SkillModalHowToField,
                    SquadTabUnitStatsController.GetHowToLevelText(PreviewStatKey));
                SetPreviewText(so, SkillModalEffectsField,
                    SquadTabUnitStatsController.GetEffectsText(PreviewStatKey, stats, null));
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }
        }

        private static void SetPreviewText(SerializedObject so, string fieldName, string value)
        {
            var prop = so.FindProperty(fieldName);
            var text = prop != null ? prop.objectReferenceValue as TMP_Text : null;
            if (text != null) text.text = value;
        }

        // ── Skill modal geometry ─────────────────────────────────────────────────────────────

        /// <summary>
        ///     Puts the stats grid back to real size, and the modal to real size with no background.
        /// </summary>
        /// <remarks>
        ///     BOTH NODES HAD BEEN RESIZED WITH <c>localScale</c> — the grid at (1.48, 1, 1) and the modal at
        ///     (1.95, 1.26, 1). A scaled transform multiplies the glyphs as well as the box, which is why the
        ///     text read as stretched. Both are returned to (1, 1, 1) here and their footprints set through
        ///     anchors instead, so the area is genuinely larger and the text can be sized to match rather than
        ///     smeared.
        /// </remarks>
        private static void ResetGridAndModalTransforms(Transform squad)
        {
            if (squad.Find(StatsGridPath) is RectTransform grid)
            {
                grid.localScale = Vector3.one;
                grid.anchorMin = new Vector2(0f, 0f);
                grid.anchorMax = new Vector2(StatsGridWidthFraction, 1f);
                grid.offsetMin = new Vector2(8f, 8f);
                grid.offsetMax = new Vector2(-8f, -52f);
            }

            if (squad.Find(SkillModalPath) is not RectTransform modal)
            {
                Debug.LogWarning($"[WorldHudPrefabSquadPanel] '{SkillModalPath}' is missing.");
                return;
            }

            // No background: the modal is a readout over the card, and an opaque plate hides the rows it
            // describes. The component is removed rather than tinted so the Inspector matches the result.
            var background = modal.GetComponent<Image>();
            if (background != null) Object.DestroyImmediate(background);

            var closeButton = modal.Find(SkillModalCloseButtonName);
            if (closeButton != null) Object.DestroyImmediate(closeButton.gameObject);

            modal.localScale = Vector3.one;
            modal.anchorMin = new Vector2(StatsGridWidthFraction, 0.03f);
            modal.anchorMax = new Vector2(1f, 0.97f);
            modal.offsetMin = new Vector2(8f, 0f);
            modal.offsetMax = new Vector2(-8f, 0f);

            ApplyModalContentLayout(modal);
        }

        /// <summary>
        ///     Applies the modal's authored content layout. Idempotent: absolute values, so re-running the
        ///     patch cannot compound them.
        /// </summary>
        private static void ApplyModalContentLayout(RectTransform modal)
        {
            for (var i = 0; i < SkillModalLayout.Length; i++)
            {
                var entry = SkillModalLayout[i];
                if (modal.Find(entry.Name) is not RectTransform child) continue;

                child.localScale = Vector3.one;
                child.sizeDelta = new Vector2(child.sizeDelta.x, entry.Height);
                child.anchoredPosition = new Vector2(child.anchoredPosition.x, -entry.TopOffset);
                SetFontSize(child, entry.FontSize);
            }

            if (modal.Find(SkillModalEffectsBodyName) is RectTransform body)
            {
                // The one child that fills the remainder rather than having a fixed height, so it is set by
                // insets: its top is part of the stack's rhythm, its bottom is a margin.
                body.localScale = Vector3.one;
                body.offsetMin = new Vector2(body.offsetMin.x, SkillModalEffectsBodyBottomInset);
                body.offsetMax = new Vector2(body.offsetMax.x, -SkillModalEffectsBodyTopInset);
                SetFontSize(body, SkillModalEffectsBodyFontSize);
            }

            // The title used to stop short of the close button; with the button gone it can use the width.
            if (modal.Find("Title") is RectTransform title)
                title.sizeDelta = new Vector2(-20f, title.sizeDelta.y);
        }

        private static void SetFontSize(Transform target, float size)
        {
            var texts = target.GetComponentsInChildren<TMP_Text>(true);
            for (var i = 0; i < texts.Length; i++) texts[i].fontSize = size;
        }

        // ── Backgrounds ──────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     The bars' own background sprite, read off <c>BottomBar</c> rather than looked up by name, so
        ///     the panel cannot end up with a different texture than the bars it is meant to match.
        /// </summary>
        /// <remarks>
        ///     Shared with the crafting panel's patch through <see cref="WorldHudBarSurface" />, which is
        ///     the declared owner of the bars' surface. Two private copies of this would let the two panels
        ///     disagree about what "the bars' texture" means.
        /// </remarks>
        private static Sprite ResolveBarBackgroundSprite(GameObject root)
        {
            return WorldHudBarSurface.ResolveFromHud(root);
        }

        /// <summary>
        ///     The four squad actions were never wired to anything and are removed outright, container and
        ///     all, so the panel's layout stops reserving the row they occupied.
        /// </summary>
        private static void RemoveDeadActionButtons(Transform squad)
        {
            var bottomActions = squad.Find("Body/BottomActions");
            if (bottomActions == null) return;

            Object.DestroyImmediate(bottomActions.gameObject);
        }

        private static void ApplyBarBackground(Transform squad, Sprite sprite)
        {
            if (sprite == null) return;

            // A sprite with no border cannot be sliced; Simple is what the bars themselves use.
            var type = sprite.border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;

            foreach (var relativePath in BackgroundTargets)
            {
                var target = relativePath.Length == 0 ? squad : squad.Find(relativePath);
                if (target == null) continue;

                var image = target.GetComponent<Image>();
                if (image == null) continue;

                image.sprite = sprite;

                // White, so the texture reads exactly as it does on the bars.
                image.color = Color.white;

                if (type == Image.Type.Sliced) image.type = Image.Type.Sliced;
            }
        }

        /// <summary>Removes the redundant background graphics from the layout containers.</summary>
        private static void StripContainerBackgrounds(Transform squad)
        {
            foreach (var path in StrippedContainerPaths)
            {
                var target = squad.Find(path);
                if (target == null) continue;

                var image = target.GetComponent<Image>();
                if (image != null) Object.DestroyImmediate(image);
            }
        }

        // ── Portraits and buttons ────────────────────────────────────────────────────────────

        /// <summary>Copies the health and stamina bar art off a bottom-bar portrait onto every roster card.</summary>
        private static void RestyleMemberPortraits(Transform squad, Transform model)
        {
            var strip = squad.Find("Body/RosterBG/RosterStrip") ?? squad.Find("PanelHeader/RosterStrip");
            if (strip == null) return;

            AlignStripToModel(strip, model);

            var modelBorder = model.Find("Border");
            var modelHpTrack = model.Find("HPBarBG");
            var modelHpFill = modelHpTrack != null ? modelHpTrack.Find("HPFill") : null;
            var modelStaminaTrack = model.Find("StaminaBarBG");
            var modelStaminaFill = modelStaminaTrack != null ? modelStaminaTrack.Find("StaminaFill") : null;

            for (var i = 0; i < strip.childCount; i++)
            {
                var card = strip.GetChild(i);
                if (!card.name.StartsWith("MemberPort")) continue;

                EnsureCardSize(card);
                EnsureBorderChild(card, modelBorder);
                CopySprite(modelHpTrack, card.Find("HPBarBG"));
                CopySprite(modelStaminaTrack, card.Find("StaminaBarBG"));

                var hpBar = card.Find("HPBarBG");
                CopySprite(modelHpFill, hpBar != null ? hpBar.Find("HPFill") : null);
                var staminaBar = card.Find("StaminaBarBG");
                CopySprite(modelStaminaFill, staminaBar != null ? staminaBar.Find("StaminaFill") : null);

                CopyFillGeometry(modelHpFill, hpBar != null ? hpBar.Find("HPFill") : null);
                CopyFillGeometry(modelStaminaFill, staminaBar != null ? staminaBar.Find("StaminaFill") : null);
            }
        }

        /// <summary>
        ///     Matches the roster strip's spacing and alignment to the bottom bar's strip.
        /// </summary>
        /// <remarks>
        ///     IT DELIBERATELY DOES <b>NOT</b> COPY <c>childControlWidth</c> / <c>childControlHeight</c>,
        ///     even though the model runs both <c>false</c>. Measured: with child control off, every member
        ///     card collapses to zero size in the scene instances.
        ///     <para>
        ///         The cause is stale overrides, not the prefab. The saved instances carry baked,
        ///         layout-driven RectTransform values for these cards (anchors <c>(0,1)</c>,
        ///         <c>sizeDelta (0,0)</c>) that override the prefab's authored <c>140x140</c>. A layout group
        ///         with child control ON rewrites the child rect every layout pass and so wins over them;
        ///         with it OFF, the group stops writing sizes and the stale zeros show through.
        ///     </para>
        /// </remarks>
        private static void AlignStripToModel(Transform strip, Transform model)
        {
            var stripLayout = strip.GetComponent<HorizontalLayoutGroup>();
            var modelLayout = model.parent != null ? model.parent.GetComponent<HorizontalLayoutGroup>() : null;
            if (stripLayout == null || modelLayout == null) return;

            stripLayout.spacing = modelLayout.spacing;
            stripLayout.padding = modelLayout.padding;
            stripLayout.childAlignment = modelLayout.childAlignment;

            // Authoritative on purpose — see the remarks above.
            stripLayout.childControlWidth = true;
            stripLayout.childControlHeight = true;
            stripLayout.childForceExpandWidth = false;
            stripLayout.childForceExpandHeight = false;
        }

        private static void EnsureCardSize(Transform card)
        {
            var rect = card as RectTransform;
            if (rect != null)
            {
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(0f, 0f);
                rect.sizeDelta = new Vector2(PortraitCardSize, PortraitCardSize);
            }

            var layout = card.GetComponent<LayoutElement>();
            if (layout == null) layout = card.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = PortraitCardSize;
            layout.preferredHeight = PortraitCardSize;
            layout.minWidth = PortraitCardSize;
            layout.minHeight = PortraitCardSize;
        }

        /// <summary>Adds the frame plate as the card's FIRST child so it draws behind the bars and name.</summary>
        private static void EnsureBorderChild(Transform card, Transform modelBorder)
        {
            var border = card.Find("Border");
            if (border == null)
            {
                if (modelBorder == null) return;

                var clone = Object.Instantiate(modelBorder.gameObject, card);
                clone.name = "Border";
                clone.transform.SetAsFirstSibling();
                border = clone.transform;
            }

            CopySprite(modelBorder, border);
        }

        private static void CopySprite(Transform source, Transform target)
        {
            if (source == null || target == null) return;

            var sourceImage = source.GetComponent<Image>();
            var targetImage = target.GetComponent<Image>();
            if (sourceImage == null || targetImage == null || sourceImage.sprite == null) return;

            targetImage.sprite = sourceImage.sprite;
            targetImage.type = sourceImage.type;
            targetImage.fillMethod = sourceImage.fillMethod;
            targetImage.fillOrigin = sourceImage.fillOrigin;
        }

        private static void CopyFillGeometry(Transform source, Transform target)
        {
            if (source == null || target == null) return;

            if (source is not RectTransform sourceRect || target is not RectTransform targetRect) return;

            targetRect.anchorMin = sourceRect.anchorMin;
            targetRect.anchorMax = sourceRect.anchorMax;
            targetRect.offsetMin = sourceRect.offsetMin;
            targetRect.offsetMax = sourceRect.offsetMax;
        }

        // ── Header / body layout ─────────────────────────────────────────────────────────────

        /// <summary>
        ///     Deletes the "SQUAD OVERVIEW" caption and promotes the member strip into the header row it
        ///     occupied. The roster container below is then resized to just its button row, and the details
        ///     area is re-anchored to start beneath it.
        /// </summary>
        private static void MovePortraitsIntoHeaderAndDropTitle(Transform squad)
        {
            var header = squad.Find("PanelHeader") as RectTransform;
            var rosterBg = squad.Find("Body/RosterBG") as RectTransform;
            if (header == null || rosterBg == null) return;

            var title = header.Find("Title");
            if (title != null) Object.DestroyImmediate(title.gameObject);

            var strip = rosterBg.Find("RosterStrip") ?? header.Find("RosterStrip");
            if (strip != null && strip.parent != header)
                strip.SetParent(header, false);

            header.sizeDelta = new Vector2(header.sizeDelta.x, HeaderHeight);

            if (strip is RectTransform stripRect)
            {
                stripRect.anchorMin = Vector2.zero;
                stripRect.anchorMax = Vector2.one;
                stripRect.offsetMin = new Vector2(10f, 10f);
                stripRect.offsetMax = new Vector2(-10f, -10f);
            }

            rosterBg.sizeDelta = new Vector2(rosterBg.sizeDelta.x, 52f);

            if (squad.Find("Body/DetailsArea") is RectTransform details)
            {
                details.anchorMin = Vector2.zero;
                details.anchorMax = Vector2.one;
                details.offsetMin = Vector2.zero;
                details.offsetMax = new Vector2(0f, -52f);
            }
        }

        private static void RemoveRosterCaption(Transform squad)
        {
            var label = squad.Find("Body/RosterBG/RosterHeader/RosterLabel");
            if (label != null) Object.DestroyImmediate(label.gameObject);
        }

        /// <summary>
        ///     Removes the "Role:" line from the details card and closes the gap it leaves.
        /// </summary>
        /// <remarks>
        ///     The two remaining lines are re-anchored rather than left where they were: without that, removing
        ///     Role leaves an empty slot the height of a line between the name and Health, which reads as a
        ///     layout bug rather than a deliberate omission. The rhythm (52 px per line) is preserved.
        /// </remarks>
        private static void RemoveRoleLine(Transform squad)
        {
            var summary = squad.Find("Body/DetailsArea/SummaryCard");
            if (summary == null) return;

            var role = summary.Find("RoleText");
            if (role != null) Object.DestroyImmediate(role.gameObject);

            RepositionSummaryLine(summary.Find("HealthText") as RectTransform, SummaryFirstLineOffset);
            RepositionSummaryLine(summary.Find("StaminaText") as RectTransform, SummaryFirstLineOffset - SummaryLineSpacing);
        }

        private static void RepositionSummaryLine(RectTransform line, float topOffset)
        {
            if (line == null) return;

            line.anchorMin = new Vector2(0f, 1f);
            line.anchorMax = new Vector2(1f, 1f);
            line.sizeDelta = new Vector2(-16f, 48f);
            line.anchoredPosition = new Vector2(0f, topOffset);
        }

        /// <summary>
        ///     Anchors the body directly beneath the header and stretches it to the panel's bottom inset.
        /// </summary>
        private static void LayoutBody(Transform squad)
        {
            if (squad.Find("Body") is not RectTransform body) return;

            body.anchorMin = Vector2.zero;
            body.anchorMax = Vector2.one;
            body.offsetMin = new Vector2(BodyMargin, BodyMargin);
            body.offsetMax = new Vector2(-BodyMargin, -(HeaderHeight + BodyTopGap));

            // The body is a pure layout container; StripContainerBackgrounds has already removed its
            // Image, so there is nothing to tint here.
        }

        /// <summary>
        ///     Splits the details area into a narrow summary column and the card that holds the stats grid and
        ///     the skill modal side by side.
        /// </summary>
        /// <remarks>
        ///     Three columns rather than two, because the alternative was worse: sizing the grid and the modal
        ///     at half the panel each is only possible if they span the full width, and that puts them straight
        ///     over the unit summary. Narrowing the summary instead buys the same result and keeps it readable.
        /// </remarks>
        private static void SplitDetailsAreaColumns(Transform squad)
        {
            if (squad.Find("Body/DetailsArea/SummaryCard") is RectTransform summary)
            {
                summary.anchorMin = new Vector2(0f, 0f);
                summary.anchorMax = new Vector2(SummaryColumnFraction, 1f);
                summary.offsetMin = Vector2.zero;
                summary.offsetMax = new Vector2(-4f, 0f);
            }

            if (squad.Find("Body/DetailsArea/SkillsCard") is not RectTransform card) return;

            card.anchorMin = new Vector2(SummaryColumnFraction, 0f);
            card.anchorMax = new Vector2(1f, 1f);
            card.offsetMin = new Vector2(4f, 0f);
            card.offsetMax = Vector2.zero;
        }

        /// <summary>
        ///     Re-arts the squad-page buttons as the bottom bar's own plate, keeping the existing Labels so
        ///     the numbering still comes from the same text objects.
        /// </summary>
        private static void RestyleSquadPageButtons(Transform squad, Transform model)
        {
            var row = squad.Find("Body/RosterBG/RosterHeader/SquadPageTabs");
            if (row == null) return;

            var modelImage = model != null ? model.GetComponent<Image>() : null;
            var modelSize = ResolvePreferredSize(model, modelImage);

            for (var i = 0; i < row.childCount; i++)
            {
                var button = row.GetChild(i);
                var image = button.GetComponent<Image>();
                if (image == null) continue;

                if (modelImage != null && modelImage.sprite != null)
                {
                    image.sprite = modelImage.sprite;
                    image.type = modelImage.type;
                    image.color = Color.white;
                }

                if (modelSize == Vector2.zero) continue;

                var layout = button.GetComponent<LayoutElement>();
                if (layout == null) layout = button.gameObject.AddComponent<LayoutElement>();
                layout.preferredWidth = modelSize.x;
                layout.preferredHeight = modelSize.y;
                layout.minWidth = modelSize.x;
                layout.minHeight = modelSize.y;
            }
        }

        /// <summary>
        ///     The model tab's size, preferring its LayoutElement (what the bottom bar's own layout group
        ///     obeys) and falling back to its rect before any layout pass has run.
        /// </summary>
        private static Vector2 ResolvePreferredSize(Transform model, Image modelImage)
        {
            if (model == null) return Vector2.zero;

            var layout = model.GetComponent<LayoutElement>();
            if (layout != null && layout.preferredWidth > 0f && layout.preferredHeight > 0f)
                return new Vector2(layout.preferredWidth, layout.preferredHeight);

            if (model is RectTransform rect && rect.rect.width > 0f && rect.rect.height > 0f)
                return rect.rect.size;

            if (modelImage != null && modelImage.sprite != null)
                return modelImage.sprite.rect.size;

            return Vector2.zero;
        }

        // ── Small helpers ────────────────────────────────────────────────────────────────────

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        private static TMP_Text NewText(
            RectTransform parent,
            string text,
            float size,
            Color color,
            TMP_FontAsset font,
            TextAlignmentOptions alignment)
        {
            var rect = NewRect("Text", parent);
            var tmp = rect.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            if (font != null) tmp.font = font;
            return tmp;
        }

        private static void StretchToParent(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        // ── Verification ─────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Re-reads the SAVED asset and returns a report of anything still wrong. An empty result means
        ///     the patch landed; the caller reports it rather than trusting the write.
        /// </summary>
        /// <remarks>
        ///     Informational lines must NOT go into the returned report. An earlier revision appended a
        ///     member-card count unconditionally, which made the report non-empty on every run and so
        ///     reported failure even when every real check had passed — a verification that always fails is
        ///     worse than none, because it trains you to ignore it.
        /// </remarks>
        private static StringBuilder Verify()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            if (prefab == null) return new StringBuilder("prefab not found after patch\n");

            var squad = prefab.transform.Find(SquadPanelPath);
            if (squad == null) return new StringBuilder("SquadPanel missing after patch\n");

            var report = new StringBuilder();
            var header = squad.Find("PanelHeader");

            if (squad.Find("Body/BottomActions") != null)
                report.AppendLine("BottomActions still present");

            if (header != null && header.Find("Title") != null)
                report.AppendLine("PanelHeader/Title still present");

            if (squad.Find("Body/RosterBG/RosterHeader/RosterLabel") != null)
                report.AppendLine("RosterLabel still present");

            if (squad.Find("Body/DetailsArea/SummaryCard/RoleText") != null)
                report.AppendLine("SummaryCard/RoleText still present");

            if (header == null || header.Find("RosterStrip") == null)
                report.AppendLine("RosterStrip is not in PanelHeader");

            var squadImage = squad.GetComponent<Image>();
            if (squadImage == null || squadImage.sprite == null)
                report.AppendLine("SquadPanel has no background sprite");

            // The body area must be a single surface: no backgrounds on the containers.
            foreach (var path in StrippedContainerPaths)
            {
                var target = squad.Find(path);
                if (target == null) { report.AppendLine(path + " is missing"); continue; }
                if (target.GetComponent<Image>() != null)
                    report.AppendLine(path + " still has an Image component");
            }

            if (squad.Find("Body") is RectTransform body)
            {
                var expectedTop = -(HeaderHeight + BodyTopGap);
                if (Mathf.Abs(body.offsetMax.y - expectedTop) > 0.5f)
                    report.AppendLine($"Body top inset is {body.offsetMax.y:0.#}, expected {expectedTop:0.#}");
                if (Mathf.Abs(body.offsetMin.y - BodyMargin) > 0.5f)
                    report.AppendLine($"Body bottom inset is {body.offsetMin.y:0.#}, expected {BodyMargin:0.#} " +
                                      "(a negative value hangs the body below the panel)");
            }
            else
            {
                report.AppendLine("Body is missing");
            }

            // Stat rows: one per trainable stat, plus the three section headers.
            var grid = squad.Find(StatsGridPath);
            if (grid == null)
            {
                report.AppendLine("StatsGrid is missing");
            }
            else
            {
                var stack = grid.Find(StatsStackName);
                if (stack == null)
                {
                    report.AppendLine("StatsGrid has no " + StatsStackName + " (stat rows were not built)");
                }
                else
                {
                    var found = 0;
                    foreach (var key in UnitStatCatalog.TrainableStatKeys)
                        if (stack.Find(StatRowPrefix + key) != null ||
                            FindDeep(stack, StatRowPrefix + key) != null)
                            found++;

                    if (found != UnitStatCatalog.TrainableStatKeys.Length)
                        report.AppendLine(
                            $"stat rows: found {found} of {UnitStatCatalog.TrainableStatKeys.Length}");

                    var headers = 0;
                    var all = stack.GetComponentsInChildren<Transform>(true);
                    for (var i = 0; i < all.Length; i++)
                        if (all[i].name == "SectionHeader") headers++;

                    if (headers != 3) report.AppendLine($"section headers: {headers}, expected 3");
                }
            }

            var portraits = header != null ? header.Find("RosterStrip") : null;
            if (portraits != null)
            {
                var missing = 0;
                for (var i = 0; i < portraits.childCount; i++)
                {
                    var card = portraits.GetChild(i);
                    if (!card.name.StartsWith("MemberPort")) continue;
                    if (card.Find("Border") == null) missing++;
                }

                if (missing > 0) report.AppendLine(missing + " member card(s) have no Border plate");
            }

            // Skill modal: must be visible WITH copy, or it cannot be laid out in the Scene View — which is
            // the entire point of previewing it.
            var controller = squad.GetComponent<SquadTabUnitStatsController>();
            if (controller == null)
            {
                report.AppendLine("SquadPanel has no SquadTabUnitStatsController");
            }
            else
            {
                var modalSo = new SerializedObject(controller);

                var modalRootProp = modalSo.FindProperty(SkillModalRootField);
                var modalRoot = modalRootProp != null ? modalRootProp.objectReferenceValue as GameObject : null;
                if (modalRoot == null)
                    report.AppendLine("skill modal root is not wired");
                else if (!modalRoot.activeSelf)
                    report.AppendLine("skill modal is inactive, so it will not show in the Scene View");

                var titleProp = modalSo.FindProperty(SkillModalTitleField);
                var title = titleProp != null ? titleProp.objectReferenceValue as TMP_Text : null;
                if (title == null || string.IsNullOrWhiteSpace(title.text))
                    report.AppendLine("skill modal title has no preview text");
            }

            return report;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
                if (all[i].name == name) return all[i];

            return null;
        }
    }
}
