#region

using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The F1-F8 tab row must fit inside the top bar, and the full-screen Backdrop must exist exactly once
    ///     as the last child of the canvas root.
    /// </summary>
    /// <remarks>
    ///     WHY THE WIDTH IS A TEST AND NOT A CODE REVIEW. The bar was laid out as two independent numbers - a
    ///     fixed width per tab, and a <c>0.72</c> anchor splitting the row between tabs and the speed group -
    ///     and NOTHING compared them. Eight tabs were authored at 1600 px inside a region that is 1382 px at
    ///     the 1920 reference; the row overflowed, the later sibling painted over the overflow, and the pause
    ///     button landed on top of "F8 FACTIONS". It failed quietly, in the visual layer, where no test and no
    ///     log line was looking - which is precisely the shape of defect worth an assertion.
    ///     <para>
    ///         These assertions read the SAVED PREFAB ASSET, because the prefab is the source of truth
    ///         (AGENTS.md section 7). A code builder that disagrees with it is a separate problem; what a
    ///         player sees is the asset.
    ///     </para>
    /// </remarks>
    public sealed class HudTopBarLayoutTests
    {
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";

        private const string TabsGroupPath = "TopBar/TabsGroup";
        private const string TimeGroupPath = "TopBar/TimeGroup";
        private const string BackdropName = "Backdrop";

        /// <summary>
        ///     Room the speed group needs: four 100 px buttons + 3x4 spacing + 8 px padding each side.
        ///     Kept here rather than read from the prefab because the prefab's own numbers are what the test is
        ///     checking, and deriving the expected value from them would make the assertion circular.
        /// </summary>
        private const float TimeGroupRequiredWidth = 440f;

        /// <summary>
        ///     Per-glyph width of a bold fontSize-20 tab label plus the gutter a tab needs, derived from the
        ///     labels the live prefab already renders without clipping. Deliberately an estimate: the
        ///     production-true alternative is a TMP mesh measurement, which needs a layout pass this edit-mode
        ///     test does not have.
        /// </summary>
        private const float PixelsPerGlyph = 10.3f;

        /// <summary>Sibling spacing and left padding of TabsGroup's HorizontalLayoutGroup.</summary>
        private const float TabSpacing = 2f;

        private const float TabsGroupPadding = 6f;

        private static GameObject LoadPrefab()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);
            return prefab;
        }

        private static RectTransform RequireChild(Transform parent, string path)
        {
            var found = parent.Find(path) as RectTransform;
            Assert.IsNotNull(found, "missing RectTransform node: " + path);
            return found;
        }

        /// <summary>
        ///     THE regression. Sums the tab minimums the way the layout group does and compares them, plus the
        ///     speed group, against the resolution the CanvasScaler scales to.
        /// </summary>
        [Test]
        public void TabRowPlusSpeedGroup_FitsCanvasReferenceWidth()
        {
            var prefab = LoadPrefab();

            var tabsGroup = RequireChild(prefab.transform, TabsGroupPath);
            var timeGroup = RequireChild(prefab.transform, TimeGroupPath);

            var layout = tabsGroup.GetComponent<HorizontalLayoutGroup>();
            Assert.IsNotNull(layout, TabsGroupPath + " has no HorizontalLayoutGroup, so nothing sizes the tabs");

            var minSum = 0f;
            var tabCount = 0;
            var widest = string.Empty;
            var widestNeed = 0f;

            for (var i = 0; i < layout.transform.childCount; i++)
            {
                var tab = layout.transform.GetChild(i);
                var element = tab.GetComponent<LayoutElement>();
                Assert.IsNotNull(element, tab.name + " has no LayoutElement, so it is not part of the row budget");

                minSum += element.minWidth;
                tabCount++;

                var label = tab.GetComponentInChildren<TextMeshProUGUI>(true);
                var need = label != null ? EstimateLabelWidth(label.text) : 0f;
                if (need <= widestNeed) continue;

                widestNeed = need;
                widest = tab.name;
            }

            Assert.AreEqual(8, tabCount, "the top bar is expected to hold the eight F1-F8 tabs");

            var tabsRowWidth = minSum + (tabCount - 1) * TabSpacing + TabsGroupPadding;

            var scaler = prefab.GetComponent<CanvasScaler>();
            Assert.IsNotNull(scaler, "canvas root has no CanvasScaler");
            var referenceWidth = scaler.referenceResolution.x;

            var tabsShare = tabsGroup.anchorMax.x - tabsGroup.anchorMin.x;
            var timeShare = timeGroup.anchorMax.x - timeGroup.anchorMin.x;
            var availableToTabs = referenceWidth * tabsShare;

            Assert.AreEqual(
                tabsGroup.anchorMax.x, timeGroup.anchorMin.x, 0.0001f,
                "TimeGroup must begin exactly where TabsGroup ends, or the two regions overlap and the later " +
                "sibling paints over the tabs.");

            Assert.AreEqual(
                timeGroup.anchorMax.x, tabsGroup.anchorMin.x + tabsShare + timeShare, 0.0001f,
                "the two groups must together span the full bar width");

            Assert.LessOrEqual(
                tabsRowWidth, availableToTabs,
                $"tab row needs {tabsRowWidth:0} px but TabsGroup only spans {tabsShare:0.##} of {referenceWidth:0} " +
                $"= {availableToTabs:0} px. The overflow is painted over by the later sibling (TimeGroup), which is " +
                "how the pause button ended up covering the F8 label.");

            Assert.GreaterOrEqual(
                referenceWidth * timeShare, TimeGroupRequiredWidth,
                $"TimeGroup spans {timeShare:0.##} of {referenceWidth:0} = {referenceWidth * timeShare:0} px, " +
                $"less than the {TimeGroupRequiredWidth:0} px the four speed buttons need.");

            var totalWidth = tabsRowWidth + TimeGroupRequiredWidth;
            Assert.LessOrEqual(
                totalWidth, referenceWidth,
                $"tab row {tabsRowWidth:0} px + speed group {TimeGroupRequiredWidth:0} px = {totalWidth:0} px, " +
                $"which does not fit the {referenceWidth:0} px reference resolution.");

            TestContext.WriteLine(
                $"tabs {tabsRowWidth:0} px in {availableToTabs:0} px, " +
                $"time {referenceWidth * timeShare:0} px, total {totalWidth:0}/{referenceWidth:0} px. " +
                $"Widest label: {widest} needs {widestNeed:0} px.");
        }

        /// <summary>
        ///     A tab's minimum width must cover its own label. This is the contract that drifted: the label and
        ///     the width lived in two files, so shortening a label and forgetting its width would now fail here
        ///     instead of silently over-shrinking or over-widening the row.
        /// </summary>
        [Test]
        public void EveryTab_CanFitItsOwnLabel()
        {
            var prefab = LoadPrefab();
            var tabsGroup = RequireChild(prefab.transform, TabsGroupPath);

            for (var i = 0; i < tabsGroup.childCount; i++)
            {
                var tab = tabsGroup.GetChild(i);
                var element = tab.GetComponent<LayoutElement>();
                var label = tab.GetComponentInChildren<TextMeshProUGUI>(true);

                Assert.IsNotNull(element, tab.name + " has no LayoutElement");
                Assert.IsNotNull(label, tab.name + " has no label");

                var need = EstimateLabelWidth(label.text);
                Assert.GreaterOrEqual(
                    element.minWidth, need,
                    $"{tab.name} ('{label.text}') needs about {need:0} px but its minimum is {element.minWidth:0} px, " +
                    "so the label would not fit its own button.");
            }
        }

        /// <summary>
        ///     Every tab must be able to absorb leftover width, or a wider window leaves a ragged gap at the end
        ///     of the row instead of sharing the slack.
        /// </summary>
        [Test]
        public void EveryTab_CanAbsorbSlack()
        {
            var prefab = LoadPrefab();
            var tabsGroup = RequireChild(prefab.transform, TabsGroupPath);

            for (var i = 0; i < tabsGroup.childCount; i++)
            {
                var tab = tabsGroup.GetChild(i);
                var element = tab.GetComponent<LayoutElement>();
                Assert.IsNotNull(element, tab.name + " has no LayoutElement");

                Assert.Greater(element.flexibleWidth, 0f,
                    tab.name + " has flexibleWidth 0, so it cannot take any of the row's leftover space.");
                Assert.GreaterOrEqual(element.flexibleWidth, element.minWidth * 0.1f,
                    tab.name + " claims so little slack share that the row would grow unevenly.");
            }
        }

        /// <summary>
        ///     Exactly one Backdrop, and it must be the FIRST child of the canvas root - sibling order is the
        ///     draw order in uGUI, so that position is the whole mechanism by which one node sits behind the
        ///     panels and both bars while still drawing in front of the game camera. As the LAST child the
        ///     same node would cover the entire interface instead.
        /// </summary>
        [Test]
        public void Backdrop_ExistsOnce_AsFirstCanvasChild()
        {
            var prefab = LoadPrefab();

            var count = 0;
            for (var i = 0; i < prefab.transform.childCount; i++)
                if (prefab.transform.GetChild(i).name == BackdropName) count++;

            Assert.AreEqual(1, count, "exactly one Backdrop node is expected; more than one means a patch duplicated it");

            var first = prefab.transform.GetChild(0);
            Assert.AreEqual(
                BackdropName, first.name,
                "Backdrop must be the FIRST child of the canvas root. uGUI draws later siblings on top, so " +
                "anywhere later and it covers the interface it is supposed to sit behind.");
            Assert.AreEqual(0, first.GetSiblingIndex(), "Backdrop must be at sibling index 0");

            var image = first.GetComponent<Image>();
            Assert.IsNotNull(image, "Backdrop has no Image, so it draws nothing");

            Assert.IsFalse(
                image.raycastTarget,
                "Backdrop must not raycast: it covers the whole screen while a panel is open.");

            var rect = first.GetComponent<RectTransform>();
            Assert.AreEqual(Vector2.zero, rect.anchorMin, "Backdrop must fill the canvas (anchorMin)");
            Assert.AreEqual(Vector2.one, rect.anchorMax, "Backdrop must fill the canvas (anchorMax)");
            Assert.AreEqual(Vector2.zero, rect.sizeDelta, "Backdrop must not be inset");
        }

        private static float EstimateLabelWidth(string text)
        {
            return string.IsNullOrEmpty(text) ? 0f : text.Length * PixelsPerGlyph;
        }
    }
}
