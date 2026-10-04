using System;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Patches the canonical WorldHUDCanvas prefab with (a) the full-screen Backdrop surface shown behind
    ///     all HUD content while a tab is open, and (b) a tab row that fits inside the top bar instead of
    ///     running underneath the speed controls.
    ///
    ///     WHY A PATCH AND NOT A REBUILD. <c>Tools/World/Build World HUD</c> DELETES every WorldHUDController
    ///     root behind a modal dialog, which would wedge a queued job, and it would also throw away the
    ///     components that were authored in the prefab after it was generated. The prefab is the source of
    ///     truth (AGENTS.md section 7); this edits it in place and re-reads it to prove the write landed.
    ///
    ///     WHAT WAS ACTUALLY BROKEN. The tab row was sized by eight independent fixed widths that summed to
    ///     1600 px inside a <c>0.72</c>-anchored region that is only 1382 px at the 1920 reference. The row
    ///     overflowed, <c>TimeGroup</c> is the later sibling so it painted over the overflow, and the pause
    ///     button ended up covering the "F8 FACTIONS" label. Nothing anywhere compared the two sums.
    ///
    ///     AND ONE THING TO GET RIGHT THE FIRST TIME: the Backdrop must be the FIRST child of the canvas root.
    ///     uGUI draws siblings in order, so the first child is the one behind everything else; built last it
    ///     covers the whole interface. The first cut of this patch made it last, and it had to be moved.
    /// </summary>
    public static partial class WorldHudSetupTool
    {
        private const string TabsGroupName = "TabsGroup";
        private const string TimeGroupName = "TimeGroup";

        [MenuItem("Tools/World/Patch World HUD Backdrop + Tab Bar", priority = -500)]
        public static void PatchWorldHudPrefabBackdropAndTabs()
        {
            var report = PatchPrefab(out var ok);
            if (ok) Debug.Log("[WorldHUDSetupTool] " + report);
            else Debug.LogError("[WorldHUDSetupTool] " + report);
        }

        /// <summary>
        ///     MCP entry point. QUEUED, not inline: it loads, edits and re-saves a 2.8 MB prefab, which
        ///     AGENTS.md section 9 keeps off the MCP request thread.
        ///     <para>
        ///     SAFE TO RE-RUN. The Backdrop node is found before it is created, and the tab row is written
        ///     from <see cref="TopTabs" /> every time, so a second run is a no-op rather than a second
        ///     overlay. The job re-loads the saved asset afterwards and FAILS if any invariant is violated,
        ///     rather than trusting that the write worked.
        ///     </para>
        /// </summary>
        public static string QueuePatchBackdropAndTabs()
        {
            return EditorJobQueue.TryBegin(
                "hud-prefab-backdrop-tabs",
                () =>
                {
                    var report = PatchPrefab(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("HUD prefab patch or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        // ── Write ─────────────────────────────────────────────────────────────

        private static string PatchPrefab(out bool ok)
        {
            ok = false;

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudCanvasPrefabPath);
            if (prefabRoot == null)
                return "could not load prefab at " + WorldHudCanvasPrefabPath;

            try
            {
                var hud = prefabRoot.GetComponent<WorldHUDController>();
                if (hud == null)
                    return "prefab root has no WorldHUDController";

                var backdrop = EnsureBackdropNode(prefabRoot);
                if (backdrop == null)
                    return "could not create or find the Backdrop node";

                WireBackdrop(hud, backdrop);
                var tabResult = ApplyTabRowLayout(prefabRoot);

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudCanvasPrefabPath, out var saved);
                if (!saved)
                    return "PrefabUtility.SaveAsPrefabAsset reported failure";

                // Re-read the SAVED asset, not the in-memory tree we just edited: a save that silently
                // discarded a field is exactly the failure mode this check exists to catch.
                var verify = VerifySavedPrefab(out ok);
                return "saved + verified " + WorldHudCanvasPrefabPath + "\n" + tabResult + "\n" + verify;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     FIRST child of the canvas root, so uGUI's sibling-order draw puts it behind every other HUD
        ///     element - panels, bars, alert banner - while still drawing in front of the game camera. Getting
        ///     this backwards is not a subtle bug: as the LAST child the backdrop covers the entire interface.
        ///     Idempotent: an existing node is reused and only re-anchored.
        /// </summary>
        private static GameObject EnsureBackdropNode(GameObject prefabRoot)
        {
            var existing = prefabRoot.transform.Find(BackdropOverlayName);
            var backdrop = existing != null ? existing.gameObject : BuildBackdropOverlay(prefabRoot.transform);

            var rt = backdrop.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;

            var image = backdrop.GetComponent<Image>();
            if (image == null) image = backdrop.AddComponent<Image>();
            image.color = BackdropOverlayColor;
            image.raycastTarget = false;

            // Sibling order IS the layering here, so it is asserted rather than assumed.
            backdrop.transform.SetSiblingIndex(0);
            backdrop.SetActive(false);
            return backdrop;
        }

        private static void WireBackdrop(WorldHUDController hud, GameObject backdrop)
        {
            var so = new SerializedObject(hud);
            var prop = so.FindProperty("backdropOverlay");
            if (prop == null)
            {
                Debug.LogWarning(
                    "[WorldHUDSetupTool] WorldHUDController has no 'backdropOverlay' field - the runtime half of " +
                    "this patch is missing, so the node will never be shown.");
                return;
            }

            prop.objectReferenceValue = backdrop.GetComponent<Image>();
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        ///     Sizes the row from <see cref="TopTabs" /> so the tabs and the speed group cannot disagree.
        ///     Tabs claim slack in proportion to their own minimum, which keeps the gutter between the label
        ///     and the button edge even instead of letting the short labels grow fat.
        /// </summary>
        private static string ApplyTabRowLayout(GameObject prefabRoot)
        {
            var builder = new StringBuilder();
            var applied = 0;

            foreach (var spec in TopTabs)
            {
                var tab = prefabRoot.transform.Find("TopBar/" + TabsGroupName + "/" + spec.Name);
                if (tab == null)
                {
                    builder.AppendLine("MISSING tab node: " + spec.Name);
                    continue;
                }

                var le = tab.GetComponent<LayoutElement>();
                if (le == null) le = tab.gameObject.AddComponent<LayoutElement>();
                le.minWidth = spec.MinWidth;
                le.preferredWidth = spec.MinWidth;
                le.flexibleWidth = spec.MinWidth * TopTabFlexRatio;

                var label = tab.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null)
                {
                    label.text = spec.Label;
                    // Without a floor the label shrinks to nothing on a narrow window; with no ceiling
                    // a long label would grow past the button it lives in.
                    label.enableAutoSizing = true;
                    label.fontSizeMin = 12f;
                    label.fontSizeMax = 20f;
                    label.textWrappingMode = TextWrappingModes.NoWrap;
                    label.overflowMode = TextOverflowModes.Truncate;
                }
                else
                {
                    builder.AppendLine("MISSING label on: " + spec.Name);
                }

                applied++;
            }

            var tabsGroup = prefabRoot.transform.Find("TopBar/" + TabsGroupName) as RectTransform;
            var timeGroup = prefabRoot.transform.Find("TopBar/" + TimeGroupName) as RectTransform;

            if (tabsGroup != null)
            {
                tabsGroup.anchorMin = new Vector2(0f, 0f);
                tabsGroup.anchorMax = new Vector2(TopTabsGroupAnchorMax, 1f);
                tabsGroup.offsetMin = Vector2.zero;
                tabsGroup.offsetMax = Vector2.zero;
            }
            else
            {
                builder.AppendLine("MISSING node: TopBar/" + TabsGroupName);
            }

            if (timeGroup != null)
            {
                timeGroup.anchorMin = new Vector2(TopTabsGroupAnchorMax, 0f);
                timeGroup.anchorMax = Vector2.one;
                timeGroup.offsetMin = Vector2.zero;
                timeGroup.offsetMax = Vector2.zero;
            }
            else
            {
                builder.AppendLine("MISSING node: TopBar/" + TimeGroupName);
            }

            builder.AppendLine("tab row written: " + applied + "/" + TopTabs.Length +
                               "  tabsGroup anchorMax.x=" + TopTabsGroupAnchorMax);
            return builder.ToString().TrimEnd();
        }

        // ── Verify ────────────────────────────────────────────────────────────

        /// <summary>
        ///     Re-reads the saved prefab and asserts the two invariants that were violated before this patch:
        ///     every label fits the tab that holds it, and the tab row plus the speed group fit the
        ///     CanvasScaler's reference resolution. Returns <c>ok = false</c> on any failure.
        /// </summary>
        private static string VerifySavedPrefab(out bool ok)
        {
            ok = false;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudCanvasPrefabPath);
            if (asset == null) return "verify: prefab not found after save";

            var builder = new StringBuilder();
            var minSum = 0f;
            var violations = 0;

            foreach (var spec in TopTabs)
            {
                var tab = asset.transform.Find("TopBar/" + TabsGroupName + "/" + spec.Name);
                if (tab == null)
                {
                    builder.AppendLine("verify FAIL " + spec.Name + ": node missing");
                    violations++;
                    continue;
                }

                var le = tab.GetComponent<LayoutElement>();
                var label = tab.GetComponentInChildren<TextMeshProUGUI>(true);
                var min = le != null ? le.minWidth : 0f;
                var flex = le != null ? le.flexibleWidth : 0f;
                var text = label != null ? label.text : "(no label)";
                minSum += min;

                // ~10.3 px per glyph at fontSize 20 (bold): the ratio the live prefab already satisfies.
                var labelNeed = TextWidthEstimate(text);
                var fits = min >= labelNeed;
                if (!fits || flex <= 0f) violations++;

                builder.AppendLine(string.Format("  {0,-16} min={1,5:0} flex={2,5:0.0} need≈{3,5:0} {4}",
                    spec.Name, min, flex, labelNeed, fits ? "ok" : "LABEL TOO WIDE"));
            }

            var tabsRowWidth = minSum + (TopTabs.Length - 1) * 2f + 6f;
            var scaler = asset.GetComponent<CanvasScaler>();
            var referenceWidth = scaler != null ? scaler.referenceResolution.x : 1920f;
            var total = tabsRowWidth + TopTimeGroupWidth;
            var rowFits = total <= referenceWidth;
            if (!rowFits) violations++;

            builder.AppendLine(string.Format(
                "verify row: tabs {0:0} + time {1:0} = {2:0} vs reference {3:0} -> {4}",
                tabsRowWidth, TopTimeGroupWidth, total, referenceWidth, rowFits ? "FITS" : "OVERFLOWS"));

            var backdrops = 0;
            var firstChildName = string.Empty;
            var firstChildSiblingIndex = -1;
            for (var i = 0; i < asset.transform.childCount; i++)
            {
                var child = asset.transform.GetChild(i);
                if (i == 0)
                {
                    firstChildName = child.name;
                    firstChildSiblingIndex = child.GetSiblingIndex();
                }

                if (child.name == BackdropOverlayName) backdrops++;
            }

            builder.AppendLine("verify backdrop: count=" + backdrops +
                               " firstCanvasChild='" + firstChildName + "' index=" + firstChildSiblingIndex);
            if (backdrops != 1 || firstChildSiblingIndex != 0) violations++;

            builder.AppendLine("verify scene prefab overrides on tabs: " + DescribeSceneTabOverrides());

            ok = violations == 0;
            return builder.ToString().TrimEnd();
        }

        /// <summary>
        ///     A scene instance can override a prefab value, in which case the prefab is right and the SCENE
        ///     still shows the old layout. Reporting the overrides separates "the patch did not land" from
        ///     "something is shadowing it", which otherwise look identical in a screenshot.
        /// </summary>
        private static string DescribeSceneTabOverrides()
        {
            var instances = Object.FindObjectsByType<WorldHUDController>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            if (instances.Length == 0) return "no WorldHUDController in any open scene";

            var builder = new StringBuilder();
            foreach (var hud in instances)
            {
                if (hud == null) continue;

                var status = PrefabUtility.GetPrefabInstanceStatus(hud.gameObject);
                builder.Append(hud.gameObject.scene.name).Append('/').Append(hud.name)
                    .Append(" (").Append(status).Append("):");

                var modifications = PrefabUtility.GetPropertyModifications(hud.gameObject);
                if (modifications == null || modifications.Length == 0)
                {
                    builder.Append(" none\n");
                    continue;
                }

                var tabOverrides = 0;
                foreach (var modification in modifications)
                {
                    var path = modification.target != null && modification.target is Component component
                        ? component.gameObject.name
                        : "(unknown)";

                    if (!path.StartsWith("Tab_", StringComparison.Ordinal)) continue;
                    if (modification.propertyPath == null) continue;
                    // LayoutElement fields serialize as m_MinWidth / m_PreferredWidth; TMP's as fontSize.
                    // IgnoreCase so both spellings are caught rather than only whichever one is current.
                    if (modification.propertyPath.IndexOf("width", StringComparison.OrdinalIgnoreCase) < 0 &&
                        modification.propertyPath.IndexOf("fontSize", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    tabOverrides++;
                    builder.Append("\n    ").Append(path).Append('.').Append(modification.propertyPath)
                        .Append(" -> ").Append(modification.value);
                }

                builder.Append("\n    tab layout overrides: ").Append(tabOverrides).Append('\n');
            }

            return builder.ToString().TrimEnd();
        }
        /// <summary>
        ///     Deliberately a fixed per-glyph estimate rather than a TMP mesh measurement: this runs on the
        ///     editor job thread with no layout pass, and the invariant only has to be accurate to the ~20 px
        ///     of gutter the tab budget already carries.
        /// </summary>
        private static float TextWidthEstimate(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            return text.Length * 10.3f;
        }
    }
}
