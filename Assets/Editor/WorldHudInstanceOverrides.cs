using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Clears stale prefab-instance overrides on the world HUD's Squad panel so the prefab is the single
    ///     source of truth for its layout again.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. <c>WorldHUDCanvas.prefab</c> owns the HUD's layout, but scene instances accumulated
    ///     their own RectTransform overrides — dragged positions, and sizes applied with <c>localScale</c>.
    ///     An instance override always beats the prefab, so a corrected prefab silently has no effect in the
    ///     scene. Measured examples: <c>SkillsCard</c> sat 220 px below the panel from a stale
    ///     <c>m_AnchoredPosition</c>, and <c>SkillInfoModal</c> was scaled (1.95, 1.26, 1) — which smears the
    ///     glyphs rather than making the text larger.
    ///     <para>
    ///         WHY IT IS A QUEUED JOB AND NOT AN INLINE SCRIPT. Applying overrides fires
    ///         <c>OnValidate</c> on <c>WorldHUDController</c> once per property, and any inline loop is also
    ///         bounded by the MCP call timeout — which the client answers by RE-RUNNING the whole call about
    ///         ten times. Two measured consequences: a loop over a few hundred RectTransforms took the editor
    ///         down twice, and even a correct version failed to invoke at all. Queued jobs run on
    ///         <c>EditorApplication.update</c> with no MCP request in flight. See AGENTS.md section 9.
    ///     </para>
    ///     <para>
    ///         THIS DOES NOT SAVE THE SCENE. Clearing an override only changes it in memory; save the scene or
    ///         the next domain reload restores it. Saving is deliberately left to the user.
    ///     </para>
    /// </remarks>
    public static class WorldHudInstanceOverrides
    {
        private const string SquadPanelPath = "Panels/SquadPanel";
        private const string CraftingPanelPath = "Panels/CraftingPanel";

        /// <summary>The lit-state overlay child that <c>TopBarController.SetSelected</c> toggles.</summary>
        private const string SelectedOverlayName = "Selected";

        private const string ActiveStateProperty = "m_IsActive";

        /// <summary>
        ///     Image's serialized colour and sprite. A tint is exactly as capable of pinning a panel to a
        ///     stale look as a position is, and it is the harder one to notice: the prefab can be corrected
        ///     and the scene will keep rendering the old shade with no layout symptom at all.
        /// </summary>
        private static readonly string[] ImageProperties = { "m_Color", "m_Sprite", "m_Type" };

        /// <summary>Nodes worth reporting a world span for, per panel.</summary>
        private static readonly string[] SquadFocusPaths =
        {
            "Body", "Body/DetailsArea", "Body/DetailsArea/SkillsCard",
            "Body/DetailsArea/SkillsCard/StatsGrid", "Body/DetailsArea/SkillsCard/SkillInfoModal"
        };

        private static readonly string[] CraftingFocusPaths =
        {
            "CraftingTab", "CraftingTab/Sidebar", "CraftingTab/MainList",
            "CraftingTab/DetailsPanel", "CraftingTab/DetailsPanel/Controls"
        };

        /// <summary>
        ///     RectTransform's serialized transform fields. The accessor is chosen from the property's own
        ///     type at runtime, never from this list — <c>m_AnchorMin</c>, <c>m_AnchorMax</c> and
        ///     <c>m_Pivot</c> are Vector2 while <c>m_LocalScale</c> is Vector3, and reading one with the other's
        ///     accessor logs "Mismatched types in GetValue - return value is junk" once per property.
        /// </summary>
        private static readonly string[] TransformProperties =
        {
            "m_LocalScale", "m_LocalPosition", "m_AnchoredPosition", "m_SizeDelta",
            "m_AnchorMin", "m_AnchorMax", "m_Pivot"
        };

        [MenuItem("Tools/World/HUD — Clear Squad Panel Instance Overrides", priority = -497)]
        public static void ClearSquadFromMenu()
        {
            Report(Clear(SquadPanelPath, SquadFocusPaths));
        }

        [MenuItem("Tools/World/HUD — Clear Crafting Panel Instance Overrides", priority = -496)]
        public static void ClearCraftingFromMenu()
        {
            Report(Clear(CraftingPanelPath, CraftingFocusPaths));
        }

        private static void Report(StringBuilder report)
        {
            Debug.Log(report.Length == 0
                ? "[WorldHudInstanceOverrides] No overrides to clear; the scene already matches the prefab."
                : "[WorldHudInstanceOverrides] Cleared overrides. SAVE THE SCENE or they will come back.\n" + report);
        }

        /// <summary>MCP entry point. Queued, bounded, and safe to re-run.</summary>
        public static string QueueClearSquadPanelOverrides()
        {
            return Queue("hud-instance-overrides-clear-squad", SquadPanelPath, SquadFocusPaths);
        }

        /// <summary>MCP entry point for the crafting page. Queued, bounded, and safe to re-run.</summary>
        public static string QueueClearCraftingPanelOverrides()
        {
            return Queue("hud-instance-overrides-clear-crafting", CraftingPanelPath, CraftingFocusPaths);
        }

        private static string Queue(string jobName, string panelPath, string[] focusPaths)
        {
            return EditorJobQueue.TryBegin(
                jobName,
                () =>
                {
                    var report = Clear(panelPath, focusPaths);

                    // A report is success here, not failure: the job's outcome is "the scene now matches the
                    // prefab", and the report is what changed to get there.
                    return EditorJobResult.Success(
                        report.Length == 0
                            ? "no overrides were present; scene already matched the prefab"
                            : "cleared the following (SCENE IS NOT SAVED):\n" + report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static StringBuilder Clear(string panelPath, string[] focusPaths)
        {
            var report = new StringBuilder();

            var hud = Object.FindFirstObjectByType<WorldHUDController>(FindObjectsInactive.Include);
            if (hud == null)
            {
                report.Append("no WorldHUDController in the open scene");
                return report;
            }

            var panel = hud.transform.Find(panelPath);
            if (panel == null)
            {
                report.Append(panelPath).Append(" not found under the HUD");
                return report;
            }

            var reverted = 0;
            var visited = 0;
            var rects = panel.GetComponentsInChildren<RectTransform>(true);

            for (var i = 0; i < rects.Length; i++)
            {
                visited++;
                RevertTransformOverrides(rects[i], report, ref reverted);
            }

            var images = panel.GetComponentsInChildren<Image>(true);
            for (var i = 0; i < images.Length; i++)
                RevertImageOverrides(images[i], report, ref reverted);

            ClearStaleOverlayStates(hud.transform, report, ref reverted);

            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)hud.transform);
            Canvas.ForceUpdateCanvases();

            report.Append("reverted ").Append(reverted)
                .Append(" override(s) across ").Append(visited).Append(" RectTransforms");
            report.Append('\n').Append(Describe(panel, focusPaths));

            return report;
        }

        /// <summary>
        ///     Clears an Image's baked tint, sprite or draw type back to the prefab's.
        /// </summary>
        /// <remarks>
        ///     A tint override is how a panel keeps rendering a colour the prefab no longer has, and it
        ///     leaves no layout trace: the rect is correct and the shade is stale. Measured — a diagnostic
        ///     that forced three crafting surfaces to white left overrides behind that would have masked
        ///     every later prefab tint change.
        /// </remarks>
        private static void RevertImageOverrides(Image image, StringBuilder report, ref int reverted)
        {
            var so = new SerializedObject(image);
            var wroteHeader = false;

            for (var i = 0; i < ImageProperties.Length; i++)
            {
                var property = so.FindProperty(ImageProperties[i]);
                if (property == null || !property.prefabOverride) continue;

                if (!TryDescribe(property, out var shown)) continue;

                if (!wroteHeader)
                {
                    report.Append("\n  ").Append(image.transform.parent != null ? image.transform.parent.name : "<root>")
                        .Append('/').Append(image.name);
                    wroteHeader = true;
                }

                report.Append("\n      ").Append(property.name).Append(" was ").Append(shown);

                PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
                so.ApplyModifiedPropertiesWithoutUndo();
                reverted++;
            }
        }

        /// <summary>
        ///     Clears baked-active overrides on the top bar's "Selected" overlays.
        /// </summary>
        /// <remarks>
        ///     A separate pass because this is an <c>m_IsActive</c> override, not a RectTransform one, and it is
        ///     not under the squad panel. It matters for the same reason as the transform overrides: the instance
        ///     wins over the prefab. Measured — <c>Tab_Squad/Selected</c> was active in the scene and inactive in
        ///     the prefab, so the bar showed SQUAD as the open tab on a fresh join when no panel was open at all.
        ///     <c>SetActiveTabHighlight</c> only runs when a tab CHANGES, so nothing corrected it; it is now also
        ///     called once on start with the real <c>ActiveTab</c>, and this keeps the two in step before that.
        /// </remarks>
        private static void ClearStaleOverlayStates(Transform hud, StringBuilder report, ref int reverted)
        {
            var all = hud.GetComponentsInChildren<Transform>(true);

            for (var i = 0; i < all.Length; i++)
            {
                if (all[i].name != SelectedOverlayName) continue;

                var so = new SerializedObject(all[i].gameObject);
                var property = so.FindProperty(ActiveStateProperty);
                if (property == null || !property.prefabOverride) continue;

                report.Append("\n  ").Append(all[i].parent != null ? all[i].parent.name : "<root>")
                    .Append('/').Append(SelectedOverlayName)
                    .Append(' ').Append(ActiveStateProperty)
                    .Append(" was ").Append(property.boolValue);

                PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
                so.ApplyModifiedPropertiesWithoutUndo();
                reverted++;
            }
        }

        private static void RevertTransformOverrides(RectTransform rt, StringBuilder report, ref int reverted)
        {
            var so = new SerializedObject(rt);
            var wroteHeader = false;

            for (var i = 0; i < TransformProperties.Length; i++)
            {
                var property = so.FindProperty(TransformProperties[i]);
                if (property == null || !property.prefabOverride) continue;

                if (!TryDescribe(property, out var shown)) continue;

                if (!wroteHeader)
                {
                    report.Append("\n  ").Append(rt.parent != null ? rt.parent.name : "<root>")
                        .Append('/').Append(rt.name);
                    wroteHeader = true;
                }

                report.Append("\n      ").Append(property.name)
                    .Append(" (").Append(property.propertyType).Append(") was ").Append(shown);

                PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
                so.ApplyModifiedPropertiesWithoutUndo();
                reverted++;
            }
        }

        /// <summary>
        ///     Reads a property only through the accessor that matches its own serialized type.
        /// </summary>
        /// <remarks>
        ///     Returns false for anything unrecognised, so an unexpected type is SKIPPED rather than read
        ///     with a guessed accessor. That guess is what logged "Mismatched types in GetValue" per property
        ///     per retry and killed the editor.
        ///     <para>
        ///         Every type an Image override can actually be must be handled here, because a false return
        ///         skips the revert as well as the description - an unhandled type would be reported as
        ///         "nothing to clear" and left in place.
        ///     </para>
        /// </remarks>
        private static bool TryDescribe(SerializedProperty property, out string shown)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Vector2:
                    shown = property.vector2Value.ToString("0.##");
                    return true;
                case SerializedPropertyType.Vector3:
                    shown = property.vector3Value.ToString("0.##");
                    return true;
                case SerializedPropertyType.Color:
                    shown = property.colorValue.ToString("0.###");
                    return true;
                case SerializedPropertyType.ObjectReference:
                    shown = property.objectReferenceValue != null ? property.objectReferenceValue.name : "none";
                    return true;
                case SerializedPropertyType.Enum:
                    var names = property.enumDisplayNames;
                    shown = property.enumValueIndex >= 0 && property.enumValueIndex < names.Length
                        ? names[property.enumValueIndex]
                        : property.enumValueIndex.ToString();
                    return true;
                default:
                    shown = null;
                    return false;
            }
        }

        /// <summary>Reports the panel's vertical span so an escaping child is obvious in the job output.</summary>
        private static string Describe(Transform panelTransform, string[] focusPaths)
        {
            if (panelTransform is not RectTransform panel) return string.Empty;

            var panelCorners = new Vector3[4];
            panel.GetWorldCorners(panelCorners);

            var report = new StringBuilder();
            report.Append("panel worldY=").Append(panelCorners[0].y.ToString("0.#"))
                .Append("..").Append(panelCorners[2].y.ToString("0.#"));

            for (var i = 0; i < focusPaths.Length; i++)
            {
                if (panelTransform.Find(focusPaths[i]) is not RectTransform rt) continue;

                var corners = new Vector3[4];
                rt.GetWorldCorners(corners);

                var below = panelCorners[0].y - corners[0].y;
                var above = corners[2].y - panelCorners[2].y;

                report.Append("\n  ").Append(rt.name.PadRight(14))
                    .Append(" scale=").Append(rt.localScale.x.ToString("0.##"))
                    .Append(" worldY=").Append(corners[0].y.ToString("0.#").PadLeft(7))
                    .Append("..").Append(corners[2].y.ToString("0.#").PadLeft(7))
                    .Append(below > 0.5f || above > 0.5f
                        ? "   ESCAPES PANEL (below " + below.ToString("0.#") + ")"
                        : "   inside");
            }

            return report.ToString();
        }
    }
}
