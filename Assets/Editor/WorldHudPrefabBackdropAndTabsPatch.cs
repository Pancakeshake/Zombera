using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Patches the canonical WorldHUDCanvas prefab with the full-screen Backdrop shown behind all HUD content
    ///     while a tab is open, and with a top bar whose two button rows are sized from the art they carry.
    /// </summary>
    /// <remarks>
    ///     WHY A PATCH AND NOT A REBUILD. <c>Tools/World/Build World HUD</c> DELETED every WorldHUDController root
    ///     behind a modal dialog, which would wedge a queued job, and it would also throw away the components that
    ///     were authored in the prefab after it was generated. The prefab is the source of truth (AGENTS.md section
    ///     7); this edits it in place and re-reads it to prove the write landed.
    ///
    ///     WHAT WAS ACTUALLY BROKEN. The tab row was sized by eight independent fixed widths that summed to 1600 px
    ///     inside a <c>0.72</c>-anchored region that is only 1382 px at the 1920 reference. The row overflowed,
    ///     <c>TimeGroup</c> is the later sibling so it painted over the overflow, and the pause button ended up
    ///     covering the "F8 FACTIONS" tab. Nothing anywhere compared the two sums.
    ///
    ///     AND ONE THING TO GET RIGHT THE FIRST TIME: the Backdrop must be the FIRST child of the canvas root. uGUI
    ///     draws siblings in order, so the first child is the one behind everything else; built last it covers the
    ///     whole interface. The first cut of this patch made it last, and it had to be moved.
    ///
    ///     NO WIDTH IS WRITTEN DOWN HERE. Both rows are measured from the sprites they wear, by
    ///     <see cref="WorldHudPrefabButtonArtBinder" />, and the only number this file still owns is the SPLIT
    ///     between them - which is computed from those measured widths and checked against the CanvasScaler, rather
    ///     than being a <c>0.77</c> that nothing ever re-derived.
    /// </summary>
    public static partial class WorldHudPrefabBackdropAndTabsPatch
    {
        private const string TabsGroupName = "TabsGroup";
        private const string TimeGroupName = "TimeGroup";
        private const string TopBarName = "TopBar";
        private const string BottomBarName = "BottomBar";

        /// <summary>Room left around the tab row once its buttons are placed, so the split is not knife-edge.</summary>
        private const float BarSlack = 10f;

        /// <summary>How many scene overrides to name before summarising, so one bad scene cannot flood the report.</summary>
        private const int MaxReportedOverrides = 10;

        [MenuItem("Tools/World/HUD — Patch Backdrop, Tab Bar + Art", priority = -500)]
        public static void PatchFromMenu()
        {
            var report = PatchPrefab(out var ok);
            if (ok) Debug.Log("[WorldHudPrefab] " + report);
            else Debug.LogError("[WorldHudPrefab] " + report);
        }

        /// <summary>
        ///     MCP entry point. QUEUED, not inline: it loads, edits and re-saves a 2.8 MB prefab, which AGENTS.md
        ///     section 9 keeps off the MCP request thread.
        ///     <para>
        ///     SAFE TO RE-RUN. The Backdrop node is found before it is created, each button's lit overlay is found
        ///     before it is added, and every size is rewritten from the art, so a second run is a no-op rather than a
        ///     second overlay. The job re-loads the saved asset afterwards and FAILS if any invariant is violated,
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

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null)
                return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var hud = prefabRoot.GetComponent<WorldHUDController>();
                if (hud == null)
                    return "prefab root has no WorldHUDController";

                var backdrop = EnsureBackdropNode(prefabRoot);
                if (backdrop == null)
                    return "could not create or find the Backdrop node";

                WireBackdrop(hud, backdrop);

                // REFUSES RATHER THAN HALF-WRITES. The art is resolved before anything is saved, so a sheet that has
                // not been sliced leaves the prefab exactly as it was - and says so.
                var rowResult = ApplyButtonRows(prefabRoot, out var rowsOk);
                if (!rowsOk) return rowResult;

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved)
                    return "PrefabUtility.SaveAsPrefabAsset reported failure";

                // Re-read the SAVED asset, not the in-memory tree we just edited: a save that silently
                // discarded a field is exactly the failure mode this check exists to catch.
                var verify = VerifySavedPrefab(out ok);
                return "saved + verified " + WorldHudPrefabAsset.Path + "\n" + rowResult + "\n" + verify;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Binds both rows' art, then divides the bar between them from the widths that produced.
        /// </summary>
        /// <remarks>
        ///     ART FIRST, SPLIT SECOND, and that order is the whole design. The anchors are the only free numbers
        ///     left once the buttons are sized by their sprites, so they are derived rather than picked - a fixed
        ///     0.77 with hand-written widths is what let the row overflow its region while every individual number
        ///     looked fine.
        /// </remarks>
        private static string ApplyButtonRows(GameObject prefabRoot, out bool ok)
        {
            ok = false;

            var tabsGroup = prefabRoot.transform.Find("TopBar/" + TabsGroupName) as RectTransform;
            if (tabsGroup == null) return "MISSING node: TopBar/" + TabsGroupName;

            var timeGroup = prefabRoot.transform.Find("TopBar/" + TimeGroupName) as RectTransform;
            if (timeGroup == null) return "MISSING node: TopBar/" + TimeGroupName;

            var scaler = prefabRoot.GetComponent<CanvasScaler>();
            var referenceWidth = scaler != null ? scaler.referenceResolution.x : 1920f;

            if (!WorldHudPrefabButtonArtBinder.TryApply(WorldHudTabArt.Spec, tabsGroup, out var tabReport,
                    out var error)) return "tab art: " + error;

            if (!WorldHudPrefabButtonArtBinder.TryApply(WorldHudSpeedButtonArt.Spec, timeGroup, out var speedReport,
                    out error)) return "speed art: " + error;

            if (!TrySplitBar(referenceWidth, out var anchor, out error)) return error;

            var builder = new StringBuilder();
            builder.AppendLine(tabReport);
            builder.AppendLine(speedReport);

            var surfaceError = ApplyBarSurfaces(prefabRoot, builder);
            if (surfaceError != null) return surfaceError;

            SetRegion(tabsGroup, 0f, anchor);
            SetRegion(timeGroup, anchor, 1f);
            ApplyGroupLayout(tabsGroup, TextAnchor.MiddleLeft, builder);
            // CENTRED, because the speed group is handed whatever the tab row did not need and would otherwise sit
            // hard against the right edge with all of its slack on one side.
            ApplyGroupLayout(timeGroup, TextAnchor.MiddleCenter, builder);

            builder.AppendLine("bar split at " + anchor.ToString("0.0000") + " of " + referenceWidth.ToString("0")
                               + " px: tabs get " + (referenceWidth * anchor).ToString("0")
                               + " px, speed gets " + (referenceWidth * (1f - anchor)).ToString("0") + " px");

            ok = true;
            return builder.ToString().TrimEnd();
        }

        /// <summary>Places one region of the bar, as a fraction of its width, filling its height.</summary>
        private static void SetRegion(RectTransform group, float from, float to)
        {
            group.anchorMin = new Vector2(from, 0f);
            group.anchorMax = new Vector2(to, 1f);
            group.offsetMin = Vector2.zero;
            group.offsetMax = Vector2.zero;
        }

        /// <summary>
        ///     Puts the surface texture on both bars, stretched across each.
        /// </summary>
        /// <remarks>
        ///     BOTH, FROM ONE SHEET, because they are the two edges of the same interface - a bar dressed in a
        ///     different material would read as belonging to something else. Each keeps its own rect, so the bottom
        ///     bar's surface follows it as it expands and collapses; <see cref="WorldHudBarSurface" /> records what
        ///     that costs and how to change it.
        ///     <para>
        ///         THE COLOUR GOES WHITE, which matters more than it looks: both bars have been a flat
        ///         <c>(0.06, 0.07, 0.09)</c> fill until now, and leaving that on would multiply the texture down to
        ///         nearly black.
        ///     </para>
        /// </remarks>
        private static string ApplyBarSurfaces(GameObject prefabRoot, StringBuilder builder)
        {
            var sprite = WorldHudBarSurface.Apply();
            if (sprite == null) return "no sprite imported from " + WorldHudBarSurface.SheetPath;

            foreach (var name in new[] { TopBarName, BottomBarName })
            {
                var bar = prefabRoot.transform.Find(name);
                if (bar == null) return "MISSING node: " + name;

                var image = bar.GetComponent<Image>();
                if (image == null) return name + " has no Image, so there is nothing to put the surface on";

                image.sprite = sprite;
                image.type = Image.Type.Simple;
                image.preserveAspect = false;
                image.color = Color.white;

                builder.AppendLine(name + " surface: '" + sprite.name + "' " + (int)sprite.rect.width + "x"
                                   + (int)sprite.rect.height + " stretched over the bar");
            }

            return null;
        }

        /// <summary>
        ///     Divides the bar between the tab row and the speed group from the widths their art implies.
        /// </summary>
        /// <remarks>
        ///     THE SPLIT IS COMPUTED, NOT CHOSEN. It used to be a fixed <c>0.77</c> with the tabs given eight
        ///     hand-written widths and the speed group assumed to need 440 px - an assumption nothing rechecked, and
        ///     one the second sheet invalidated outright: four pause buttons at their art's 2.21 aspect are far
        ///     wider than four square ones, so the group that was assumed to need 440 now needs 700.
        /// </remarks>
        private static bool TrySplitBar(float referenceWidth, out float anchor, out string error)
        {
            anchor = 0f;
            error = null;

            var tabRow = RequiredRowWidth(WorldHudTabArt.Spec);
            var speedRow = RequiredRowWidth(WorldHudSpeedButtonArt.Spec);
            var total = tabRow + speedRow;

            if (total > referenceWidth)
            {
                error = "the two rows need " + tabRow.ToString("0") + " + " + speedRow.ToString("0") + " = "
                        + total.ToString("0") + " px and the bar is " + referenceWidth.ToString("0")
                        + " px. One sheet has to be drawn to a smaller height, or the bar wider.";
                return false;
            }

            anchor = (tabRow + BarSlack) / referenceWidth;
            var speedRegion = referenceWidth * (1f - anchor);
            if (speedRow <= speedRegion) return true;

            error = "the speed group needs " + speedRow.ToString("0") + " px but only "
                    + speedRegion.ToString("0") + " px is left after the tab row takes its "
                    + (referenceWidth * anchor).ToString("0") + ".";
            return false;
        }

        /// <summary>What a row of this sheet's art needs: every button at the row's height, plus its chrome.</summary>
        private static float RequiredRowWidth(UiSheetSpec spec)
        {
            return WorldHudPrefabButtonArtBinder.TryMeasureButtonWidth(spec, out var width, out _)
                ? width * spec.Columns.Length + spec.Chrome
                : 0f;
        }

        /// <summary>Pins a row's layout settings, which decide how each button's LayoutElement is honoured.</summary>
        /// <remarks>
        ///     WIDTH AND HEIGHT ARE BOTH CONTROLLED, NEITHER IS FORCE-EXPANDED, so a button ends up exactly the size
        ///     its LayoutElement asks for. Force-expanding the height would override the height the row was given,
        ///     and leaving the width uncontrolled would ignore the width the art just dictated.
        /// </remarks>
        private static void ApplyGroupLayout(RectTransform group, TextAnchor alignment, StringBuilder builder)
        {
            var layout = group.GetComponent<HorizontalLayoutGroup>();
            if (layout == null)
            {
                builder.AppendLine("MISSING HorizontalLayoutGroup on " + group.name);
                return;
            }

            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childAlignment = alignment;
        }

        // ── Backdrop ──────────────────────────────────────────────────────────

        /// <summary>
        ///     FIRST child of the canvas root, so uGUI's sibling-order draw puts it behind every other HUD
        ///     element - panels, bars, alert banner - while still drawing in front of the game camera. Getting
        ///     this backwards is not a subtle bug: as the LAST child the backdrop covers the entire interface.
        ///     Idempotent: an existing node is reused and only re-anchored.
        /// </summary>
        private static GameObject EnsureBackdropNode(GameObject prefabRoot)
        {
            var existing = prefabRoot.transform.Find(WorldHudPrefabAsset.BackdropName);
            var backdrop = existing != null
                ? existing.gameObject
                : BuildBackdropNode(prefabRoot.transform);

            var rt = backdrop.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;

            var image = backdrop.GetComponent<Image>();
            if (image == null) image = backdrop.AddComponent<Image>();
            image.color = WorldHudPrefabAsset.BackdropColor;
            image.raycastTarget = false;

            // Sibling order IS the layering here, so it is asserted rather than assumed.
            backdrop.transform.SetSiblingIndex(0);
            backdrop.SetActive(false);
            return backdrop;
        }

        /// <summary>
        ///     Creates the node itself. Deliberately NOT reused from the retired builder: that helper built
        ///     the node as the LAST child, which is the bug this patch exists to fix.
        /// </summary>
        private static GameObject BuildBackdropNode(Transform parent)
        {
            var go = new GameObject(WorldHudPrefabAsset.BackdropName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<Image>().color = WorldHudPrefabAsset.BackdropColor;
            go.SetActive(false);
            return go;
        }

        private static void WireBackdrop(WorldHUDController hud, GameObject backdrop)
        {
            var so = new SerializedObject(hud);
            var prop = so.FindProperty("backdropOverlay");
            if (prop == null)
            {
                Debug.LogWarning(
                    "[WorldHudPrefab] WorldHUDController has no 'backdropOverlay' field - the runtime half of " +
                    "this patch is missing, so the node will never be shown.");
                return;
            }

            prop.objectReferenceValue = backdrop.GetComponent<Image>();
            so.ApplyModifiedPropertiesWithoutUndo();
        }

    }
}
