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
    ///     The verification half of the top bar patch: re-reads the SAVED prefab and reports what is wrong with it.
    /// </summary>
    /// <remarks>
    ///     SPLIT OUT AT THE 500-LINE RULE, along the seam that matters. Nothing here can change the prefab - it
    ///     only reads it back - so a failure in this file costs a report, never a bad asset. The claim that an
    ///     asset is right is worth exactly as much as the independence of the code checking it.
    /// </remarks>
    public static partial class WorldHudPrefabBackdropAndTabsPatch
    {
        // ── Verify ────────────────────────────────────────────────────────────

        /// <summary>
        ///     Re-reads the SAVED prefab and asserts what the bar has to satisfy: two rows of equal buttons each
        ///     carrying their own art, each row inside its own region, and the two regions filling the bar without
        ///     overlapping.
        /// </summary>
        /// <remarks>
        ///     The per-button art checks live in <see cref="WorldHudPrefabButtonArtBinder.Verify" />. What stays here
        ///     is the BUDGET, because that is the number this file owns - and the one whose absence let eight fixed
        ///     widths overrun a 0.72-anchored region with nothing anywhere comparing them.
        /// </remarks>
        private static string VerifySavedPrefab(out bool ok)
        {
            ok = false;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            if (asset == null) return "verify: prefab not found after save";

            var tabsGroup = asset.transform.Find("TopBar/" + TabsGroupName);
            if (tabsGroup == null) return "verify: no TopBar/" + TabsGroupName + " after save";

            var timeGroup = asset.transform.Find("TopBar/" + TimeGroupName);
            if (timeGroup == null) return "verify: no TopBar/" + TimeGroupName + " after save";

            var builder = new StringBuilder();
            var violations = WorldHudPrefabButtonArtBinder.Verify(WorldHudTabArt.Spec, tabsGroup, builder);
            violations += WorldHudPrefabButtonArtBinder.Verify(WorldHudSpeedButtonArt.Spec, timeGroup, builder);

            violations += VerifyBarBudget(asset, tabsGroup, timeGroup, builder);
            violations += VerifyBarSurfaces(asset, builder);
            violations += VerifyBackdrop(asset, builder);

            builder.AppendLine("verify scene prefab overrides on buttons: " + DescribeSceneButtonOverrides());

            ok = violations == 0;
            builder.AppendLine("verify result: " + (ok ? "OK" : violations + " problem(s)"));
            return builder.ToString().TrimEnd();
        }

        /// <summary>Both rows inside their own regions, and the regions adjacent and spanning the bar.</summary>
        private static int VerifyBarBudget(GameObject asset, Transform tabsGroup, Transform timeGroup,
            StringBuilder builder)
        {
            var violations = 0;

            var scaler = asset.GetComponent<CanvasScaler>();
            var referenceWidth = scaler != null ? scaler.referenceResolution.x : 1920f;

            var split = ((RectTransform)tabsGroup).anchorMax.x;
            var tabRegion = referenceWidth * split;
            var speedRegion = referenceWidth * (1f - split);

            var tabUsed = MeasureRowWidth(tabsGroup);
            var speedUsed = MeasureRowWidth(timeGroup);

            builder.AppendLine(string.Format(
                "verify bar: tabs use {0:0} of {1:0} px   speed uses {2:0} of {3:0} px   split {4:0.0000}",
                tabUsed, tabRegion, speedUsed, speedRegion, split));

            if (tabUsed > tabRegion)
            {
                builder.AppendLine("  the tab row overflows its region by " + (tabUsed - tabRegion).ToString("0")
                                   + " px, and the later sibling paints over the overflow.");
                violations++;
            }

            if (speedUsed > speedRegion)
            {
                builder.AppendLine("  the speed group overflows its region by " + (speedUsed - speedRegion).ToString("0")
                                   + " px.");
                violations++;
            }

            var timeRect = (RectTransform)timeGroup;
            if (!Mathf.Approximately(split, timeRect.anchorMin.x))
            {
                builder.AppendLine("  TimeGroup must begin exactly where TabsGroup ends, or the two regions overlap.");
                violations++;
            }

            if (tabUsed + speedUsed > referenceWidth)
            {
                builder.AppendLine("  the two rows together need " + (tabUsed + speedUsed).ToString("0")
                                   + " px against a " + referenceWidth.ToString("0") + " px reference.");
                violations++;
            }

            return violations;
        }

        /// <summary>Both bars must be wearing the surface texture off its own sheet, not a flat fill.</summary>
        /// <remarks>
        ///     The imported-size check is the half that cannot be skipped. A sprite's rect is stated in SOURCE pixels
        ///     and reads identically whether or not the importer downscaled the texture underneath it, so a crushed
        ///     sheet looks perfect from the sprite and wrong on screen - which is exactly how a 1774x887 plate on the
        ///     settings page became a hard-edged dark band. It only needs doing once, since both bars draw the same
        ///     sprite.
        /// </remarks>
        private static int VerifyBarSurfaces(GameObject asset, StringBuilder builder)
        {
            var problems = 0;

            foreach (var name in new[] { TopBarName, BottomBarName })
            {
                var bar = asset.transform.Find(name);
                var image = bar != null ? bar.GetComponent<Image>() : null;

                if (image == null || image.sprite == null)
                {
                    builder.AppendLine("verify " + name + ": NO surface - it draws as a flat fill");
                    problems++;
                    continue;
                }

                var path = AssetDatabase.GetAssetPath(image.sprite);
                builder.AppendLine("verify " + name + ": '" + image.sprite.name + "' "
                                   + (int)image.sprite.rect.width + "x" + (int)image.sprite.rect.height
                                   + " from " + path);

                if (path == WorldHudBarSurface.SheetPath) continue;

                builder.AppendLine("  expected " + WorldHudBarSurface.SheetPath);
                problems++;
            }

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(WorldHudBarSurface.SheetPath);
            var source = WorldHudBarSurface.Sprite();
            if (texture == null || source == null) return problems;

            var native = Mathf.Approximately(texture.width, source.rect.width);
            builder.AppendLine("verify surface imported: " + texture.width + "x" + texture.height
                               + (native ? "  native" : "  NOT the source width - the sheet was downscaled"));

            return native ? problems : problems + 1;
        }

        private static int VerifyBackdrop(GameObject asset, StringBuilder builder)
        {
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

                if (child.name == WorldHudPrefabAsset.BackdropName) backdrops++;
            }

            builder.AppendLine("verify backdrop: count=" + backdrops +
                               " firstCanvasChild='" + firstChildName + "' index=" + firstChildSiblingIndex);

            return backdrops == 1 && firstChildSiblingIndex == 0 ? 0 : 1;
        }

        /// <summary>
        ///     Sums a row the way its layout group does, read back off the SAVED prefab - the only version of the
        ///     number worth asserting against - and taking the spacing and padding from that group rather than
        ///     from constants, since each row has its own.
        /// </summary>
        private static float MeasureRowWidth(Transform group)
        {
            var sum = 0f;
            for (var i = 0; i < group.childCount; i++)
            {
                var element = group.GetChild(i).GetComponent<LayoutElement>();
                if (element != null) sum += element.minWidth;
            }

            var layout = group.GetComponent<HorizontalLayoutGroup>();
            if (layout == null) return sum;

            var gaps = Mathf.Max(0, group.childCount - 1);
            return sum + gaps * layout.spacing + layout.padding.left + layout.padding.right;
        }

        /// <summary>
        ///     A scene instance can override a prefab value, in which case the prefab is right and the SCENE still
        ///     shows the old layout. Reporting the overrides separates "the patch did not land" from "something is
        ///     shadowing it", which otherwise look identical in a screenshot.
        /// </summary>
        private static string DescribeSceneButtonOverrides()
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

                var overrides = 0;
                foreach (var modification in modifications)
                {
                    if (modification.target is not Component component) continue;
                    if (modification.propertyPath == null) continue;

                    // MATCHED ON THE NODE NAME, not on which property moved. The properties worth watching changed
                    // with this patch - widths and TMP font sizes were the old set, and now a stale sprite matters
                    // more - so filtering by property name would quietly stop reporting what had just gone wrong.
                    var owner = component.gameObject.name;
                    if (!IsButtonNode(owner)) continue;

                    overrides++;
                    if (overrides <= MaxReportedOverrides)
                        builder.Append("\n    ").Append(owner).Append('.').Append(modification.propertyPath)
                            .Append(" -> ").Append(modification.value);
                }

                builder.Append("\n    button overrides: ").Append(overrides).Append('\n');
            }

            return builder.ToString().TrimEnd();
        }

        /// <summary>Whether a node name belongs to one of the two button rows, or to a lit overlay on one.</summary>
        private static bool IsButtonNode(string name)
        {
            return name.StartsWith("Tab_", StringComparison.Ordinal)
                   || name.StartsWith("Btn_", StringComparison.Ordinal)
                   || string.Equals(name, WorldHudTabArt.SelectedOverlayName, StringComparison.Ordinal);
        }
    }
}
