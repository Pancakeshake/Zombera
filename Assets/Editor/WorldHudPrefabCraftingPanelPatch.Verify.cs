#if UNITY_EDITOR
// WorldHudPrefabCraftingPanelPatch.Verify.cs
//
// The verification half of the crafting-panel patch: re-read the SAVED prefab and report anything
// still wrong, so the caller reports a result instead of trusting the write.
//
// WHY IT IS A SEPARATE FILE. The patch and its checks are one concern but not one screenful; keeping
// them together pushed the class past the repo's 500-line limit. Nothing here writes anything.
//
// THE OVERLAP CHECKS DELIBERATELY AVOID THE ROW'S WIDTH. A prefab asset has no layout pass behind it,
// so rect.width is not reliable at the moment this runs. Each check instead compares two edges
// measured from the SAME parent edge, which makes the comparison exact without a width.

using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    public static partial class WorldHudPrefabCraftingPanelPatch
    {
        /// <summary>
        ///     Re-reads the saved asset and returns a report of anything still wrong. An empty result
        ///     means the patch landed.
        /// </summary>
        /// <remarks>
        ///     Informational lines must NOT go into the returned report: a report that is never empty
        ///     reads as a permanent failure and trains you to ignore it.
        /// </remarks>
        private static StringBuilder Verify()
        {
            var report = new StringBuilder();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            if (prefab == null) return report.AppendLine("prefab not found after patch");

            var craft = prefab.transform.Find(CraftingPanelPath);
            if (craft == null) return report.AppendLine("CraftingPanel missing after patch");

            CheckBackground(craft, prefab, report);
            CheckTabBody(craft, report);
            CheckColumns(craft, report);
            CheckDetailsHeader(craft, report);
            CheckControls(craft, report);

            return report;
        }

        /// <summary>
        ///     The page must be wearing the bars' texture, and the redundant plate must be gone.
        /// </summary>
        /// <remarks>
        ///     The sprite is compared by REFERENCE against what the bars are currently using, not merely
        ///     checked for non-null. "Has some sprite" is what a flat grey placeholder would also pass,
        ///     and being the same texture as the bars is the entire requirement.
        /// </remarks>
        private static void CheckBackground(Transform craft, GameObject prefab, StringBuilder report)
        {
            if (craft.Find(RedundantBackdropName) != null)
                report.AppendLine("the redundant full-screen backdrop '" + RedundantBackdropName + "' is still present");

            var panelImage = craft.GetComponent<Image>();
            if (panelImage == null || panelImage.sprite == null)
            {
                report.AppendLine("CraftingPanel still has no background sprite (it is still a flat sheet)");
            }
            else
            {
                var barSprite = WorldHudBarSurface.ResolveFromHud(prefab);
                if (barSprite != null && panelImage.sprite != barSprite)
                    report.AppendLine("CraftingPanel background is not the bars' sprite");
            }

            if (craft.Find(HeaderName) is not Transform header)
            {
                report.AppendLine("PanelHeader is missing");
                return;
            }

            var headerImage = header.GetComponent<Image>();
            if (headerImage == null || headerImage.sprite == null)
                report.AppendLine("PanelHeader has no background sprite");
        }

        private static void CheckTabBody(Transform craft, StringBuilder report)
        {
            if (craft.Find(TabPath) is not RectTransform tab)
            {
                report.AppendLine("CraftingTab is missing");
                return;
            }

            if (tab.anchorMin != Vector2.zero || tab.anchorMax != Vector2.one)
                report.AppendLine($"CraftingTab is not stretched (anchors {tab.anchorMin}..{tab.anchorMax})");

            if (tab.localScale != Vector3.one)
                report.AppendLine($"CraftingTab localScale is {tab.localScale}, which stretches its text");

            var expectedTop = -(HeaderHeight + BodyTopGap);
            if (Mathf.Abs(tab.offsetMax.y - expectedTop) > 0.5f)
                report.AppendLine($"CraftingTab top inset is {tab.offsetMax.y:0.#}, expected {expectedTop:0.#}");
        }

        private static void CheckColumns(Transform craft, StringBuilder report)
        {
            CheckColumn(craft, TabPath + "/Sidebar", SidebarRight, report);
            CheckColumn(craft, TabPath + "/MainList", ListRight, report);
        }

        private static void CheckColumn(Transform craft, string path, float expectedAnchorMaxX,
            StringBuilder report)
        {
            if (craft.Find(path) is not RectTransform rect)
            {
                report.AppendLine(path + " is missing");
                return;
            }

            if (Mathf.Abs(rect.anchorMax.x - expectedAnchorMaxX) > 0.001f)
                report.AppendLine($"{path} right edge is {rect.anchorMax.x:0.###}, expected {expectedAnchorMaxX:0.###}");
        }

        private static void CheckControls(Transform craft, StringBuilder report)
        {
            var row = craft.Find(TabPath + "/DetailsPanel/Controls/QuantityRow");
            if (row == null)
            {
                report.AppendLine("Controls/QuantityRow is missing");
                return;
            }

            // These are the overlaps the layout exists to prevent, and they are easy to reintroduce by
            // nudging one of the four widths.
            CheckRightPinnedGap(row, "Plus", "Max", report);
            CheckStepperClearsReadout(row, report);
            CheckActionButtonsSplit(row.parent, report);
        }

        private static void CheckRightPinnedGap(Transform row, string leftName, string rightName,
            StringBuilder report)
        {
            if (row.Find(leftName) is not RectTransform left) return;
            if (row.Find(rightName) is not RectTransform right) return;

            if (!IsRightPinned(left) || !IsRightPinned(right))
            {
                report.AppendLine($"'{leftName}' and '{rightName}' are not both pinned to the row's right edge");
                return;
            }

            // Both offsets are measured from the row's right edge, so subtracting the width of the
            // right-hand button gives the gap between them directly.
            var leftRightEdge = left.anchoredPosition.x;
            var rightLeftEdge = right.anchoredPosition.x - right.sizeDelta.x;

            if (leftRightEdge <= rightLeftEdge + 0.01f) return;
            report.AppendLine($"'{leftName}' and '{rightName}' overlap in the quantity row");
        }

        private static bool IsRightPinned(RectTransform rect)
        {
            return Mathf.Approximately(rect.anchorMin.x, 1f) && Mathf.Approximately(rect.pivot.x, 1f);
        }

        /// <summary>The minus button must end before the quantity readout begins.</summary>
        private static void CheckStepperClearsReadout(Transform row, StringBuilder report)
        {
            if (row.Find("Minus") is not RectTransform minus) return;
            if (row.Find("QtyText") is not RectTransform qty) return;

            if (!Mathf.Approximately(minus.anchorMin.x, 0f) || !Mathf.Approximately(minus.pivot.x, 0f))
            {
                report.AppendLine("'Minus' is not pinned to the row's left edge");
                return;
            }

            // Both measured from the row's LEFT edge: the button ends at its own width, and the readout
            // begins at its left inset.
            var minusRightEdge = minus.anchoredPosition.x + minus.sizeDelta.x;
            if (minusRightEdge <= qty.offsetMin.x + 0.01f) return;

            report.AppendLine("'Minus' and 'QtyText' overlap in the quantity row " +
                              $"({minusRightEdge:0.#} > {qty.offsetMin.x:0.#})");
        }

        /// <summary>CRAFT and QUEUE each own half the footer and must not meet in the middle.</summary>
        private static void CheckActionButtonsSplit(Transform controls, StringBuilder report)
        {
            if (controls == null) return;

            if (controls.Find("CraftButton") is not RectTransform craft) return;
            if (controls.Find("QueueButton") is not RectTransform queue) return;

            // The left button insets its right edge, the right button its left edge; both are measured
            // from the shared centre line.
            if (craft.offsetMax.x <= queue.offsetMin.x + 0.01f) return;

            report.AppendLine("'CraftButton' and 'QueueButton' overlap " +
                              $"({craft.offsetMax.x:0.#} > {queue.offsetMin.x:0.#})");
        }
    }
}
#endif
