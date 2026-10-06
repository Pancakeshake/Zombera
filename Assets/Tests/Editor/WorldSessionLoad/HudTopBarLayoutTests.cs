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
    ///     Both rows of the top bar must fit inside it, every button must carry its own art and a lit overlay, and
    ///     the full-screen Backdrop must exist exactly once as the first child of the canvas root.
    /// </summary>
    /// <remarks>
    ///     WHY THE WIDTH IS A TEST AND NOT A CODE REVIEW. The bar was laid out as two independent numbers - a fixed
    ///     width per tab, and a <c>0.72</c> anchor splitting the row between tabs and the speed group - and NOTHING
    ///     compared them. Eight tabs were authored at 1600 px inside a region that is 1382 px at the 1920 reference;
    ///     the row overflowed, the later sibling painted over the overflow, and the pause button landed on top of
    ///     "F8 FACTIONS". It failed quietly, in the visual layer, where no test and no log line was looking - which
    ///     is precisely the shape of defect worth an assertion.
    ///     <para>
    ///         THE ROWS ARE MEASURED FROM THE PREFAB, NOT COMPARED AGAINST A RESTATED NUMBER. This test used to
    ///         assert that the speed group needed 440 px - true of four square buttons, and false the moment the
    ///         pause art, at more than twice the tab art's aspect, was bound to them. A constant that has to be
    ///         re-derived by hand whenever the art changes is the same failure mode one level up, so each row is
    ///         summed the way its layout group sums it and the assertion is against the canvas reference, which is
    ///         the number that genuinely does not move.
    ///     </para>
    ///     <para>
    ///         THE LABEL CONTRACT IS GONE, NOT RELAXED. Buttons used to carry a TMP label and the test checked that
    ///         each one's width covered its own text. The lettering is baked into the art now, so the widths are
    ///         uniform and there is no text left to measure - a hidden label would be a stale string that disagrees
    ///         with the picture beside it, which is why a button is asserted to have NO label at all.
    ///     </para>
    /// </remarks>
    public sealed class HudTopBarLayoutTests
    {
        // Restated rather than imported from WorldHudPrefabAsset.Path: WorldHudPrefabAsset lives in the
        // Zombera.Editor assembly and this test assembly deliberately does not reference it. A test that
        // shared the production constant could not notice the constant being pointed at the wrong asset.
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";

        // The same argument, applied to the art: the sheet paths and the naming convention are restated so this
        // test fails if either one moves without the prefab following it.
        private const string TabSheetPath = "Assets/02_Shared/Art/UI/JobButtons.png";
        private const string SpeedSheetPath = "Assets/02_Shared/Art/UI/PauseButtons.png";
        private const string TopBarSurfacePath = "Assets/02_Shared/Art/UI/Topbar.png";
        private const string TopBarSurfaceSpriteName = "Topbar";
        private const string SelectedSuffix = "_Selected";
        private const string SelectedOverlayName = "Selected";

        private const string TabsGroupPath = "TopBar/TabsGroup";
        private const string TimeGroupPath = "TopBar/TimeGroup";
        private const string TopBarName = "TopBar";
        private const string BottomBarName = "BottomBar";
        private const string BackdropName = "Backdrop";

        /// <summary>Node and sprite name of each tab, left to right - which is also the column order of the sheet.</summary>
        private static readonly string[] Tabs =
        {
            "Tab_Squad", "Tab_Inventory", "Tab_Crafting", "Tab_Map",
            "Tab_Missions", "Tab_Formations", "Tab_Jobs", "Tab_Factions"
        };

        /// <summary>Node and sprite name of each speed control, left to right.</summary>
        private static readonly string[] SpeedButtons = { "Btn_Pause", "Btn_1x", "Btn_2x", "Btn_4x" };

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

        /// <summary>Sums a row the way its layout group does, chrome included.</summary>
        private static float MeasureRow(RectTransform row)
        {
            var sum = 0f;
            for (var i = 0; i < row.childCount; i++)
            {
                var element = row.GetChild(i).GetComponent<LayoutElement>();
                Assert.IsNotNull(element, row.GetChild(i).name + " has no LayoutElement, so it is not in the budget");
                sum += element.minWidth;
            }

            var layout = row.GetComponent<HorizontalLayoutGroup>();
            Assert.IsNotNull(layout, row.name + " has no HorizontalLayoutGroup, so nothing sizes its buttons");

            return sum + Mathf.Max(0, row.childCount - 1) * layout.spacing + layout.padding.left
                   + layout.padding.right;
        }

        private static void AssertUniformWidths(RectTransform row)
        {
            var narrowest = float.MaxValue;
            var widest = 0f;

            for (var i = 0; i < row.childCount; i++)
            {
                var element = row.GetChild(i).GetComponent<LayoutElement>();
                Assert.IsNotNull(element, row.GetChild(i).name + " has no LayoutElement");
                if (element.minWidth < narrowest) narrowest = element.minWidth;
                if (element.minWidth > widest) widest = element.minWidth;
            }

            Assert.AreEqual(narrowest, widest, 0.01f,
                row.name + " must have buttons of one width. The art carries the label now, so the widths no " +
                "longer differ by text length, and a row whose buttons differ by a few pixels reads as ragged.");
        }

        /// <summary>
        ///     THE regression. Sums both rows the way their layout groups do and compares them against the
        ///     resolution the CanvasScaler scales to.
        /// </summary>
        [Test]
        public void Bar_TwoRegionsFitCanvasReferenceWidth()
        {
            var prefab = LoadPrefab();

            var tabsGroup = RequireChild(prefab.transform, TabsGroupPath);
            var timeGroup = RequireChild(prefab.transform, TimeGroupPath);

            Assert.AreEqual(Tabs.Length, tabsGroup.childCount, "the top bar is expected to hold the eight F1-F8 tabs");
            Assert.AreEqual(SpeedButtons.Length, timeGroup.childCount,
                "the speed group is expected to hold pause plus the three speed rates");

            AssertUniformWidths(tabsGroup);
            AssertUniformWidths(timeGroup);

            var scaler = prefab.GetComponent<CanvasScaler>();
            Assert.IsNotNull(scaler, "canvas root has no CanvasScaler");
            var referenceWidth = scaler.referenceResolution.x;

            var tabsRowWidth = MeasureRow(tabsGroup);
            var speedRowWidth = MeasureRow(timeGroup);

            var tabRegion = referenceWidth * tabsGroup.anchorMax.x;
            var speedRegion = referenceWidth * (timeGroup.anchorMax.x - timeGroup.anchorMin.x);

            Assert.AreEqual(
                tabsGroup.anchorMax.x, timeGroup.anchorMin.x, 0.0001f,
                "TimeGroup must begin exactly where TabsGroup ends, or the two regions overlap and the later " +
                "sibling paints over the tabs.");
            Assert.AreEqual(1f, timeGroup.anchorMax.x, 0.0001f, "the two groups must together span the full bar");

            Assert.LessOrEqual(
                tabsRowWidth, tabRegion,
                $"the tab row needs {tabsRowWidth:0} px but its region is {tabRegion:0} px. The overflow is painted " +
                "over by the later sibling, which is how the pause button ended up covering the F8 tab.");

            Assert.LessOrEqual(
                speedRowWidth, speedRegion,
                $"the speed group needs {speedRowWidth:0} px but its region is {speedRegion:0} px.");

            Assert.LessOrEqual(
                tabsRowWidth + speedRowWidth, referenceWidth,
                $"the two rows together need {tabsRowWidth + speedRowWidth:0} px against a {referenceWidth:0} px " +
                "reference resolution.");

            TestContext.WriteLine(
                $"tabs {tabsRowWidth:0} px in {tabRegion:0} px, speed {speedRowWidth:0} px in {speedRegion:0} px, " +
                $"bar {referenceWidth:0} px.");
        }

        /// <summary>
        ///     Both rows draw their own named tiles off their own sheets, and carry no TMP label.
        /// </summary>
        /// <remarks>
        ///     The name check is the load-bearing half. A slice that shifted every rect would still hand each button
        ///     a perfectly plausible piece of art, so the only thing that catches a mis-ordered sheet is the name on
        ///     the sprite against the name of the node wearing it - and that both come off the same sheet.
        /// </remarks>
        [Test]
        public void EveryButton_CarriesItsOwnArt_AndNoLabel()
        {
            var prefab = LoadPrefab();

            AssertArt(RequireChild(prefab.transform, TabsGroupPath), Tabs, TabSheetPath);
            AssertArt(RequireChild(prefab.transform, TimeGroupPath), SpeedButtons, SpeedSheetPath);
        }

        private static void AssertArt(RectTransform row, string[] names, string sheetPath)
        {
            foreach (var name in names)
            {
                var button = row.Find(name);
                Assert.IsNotNull(button, "missing button node " + name);

                var image = button.GetComponent<Image>();
                Assert.IsNotNull(image, name + " has no Image to draw its art on");
                Assert.IsNotNull(image.sprite, name + " has no sprite, so it draws as a flat rectangle");

                Assert.AreEqual(name, image.sprite.name,
                    $"{name} is showing the sprite '{image.sprite.name}'. Sprite names follow node names, so a " +
                    "mismatch means the sheet was sliced into a different order than the row expects.");

                Assert.AreEqual(sheetPath, AssetDatabase.GetAssetPath(image.sprite),
                    name + " is not drawing art off " + sheetPath);

                Assert.IsNotNull(button.GetComponent<Button>(), name + " has no Button, so clicking it does nothing");
                Assert.IsTrue(image.raycastTarget,
                    name + "'s Image must raycast - it is the clickable area. The lit overlay is deliberately not a " +
                    "raycast target so it cannot shadow this one.");

                var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                Assert.IsNull(label,
                    name + " still carries a TMP label" + (label != null ? $" ('{label.text}')" : "") +
                    ". The lettering is baked into the art now, and a hidden copy would be a stale string that " +
                    "disagrees with the picture beside it.");
            }
        }

        /// <summary>
        ///     Every button carries its lit art as an inactive child, which is what the live control shows.
        /// </summary>
        /// <remarks>
        ///     The overlay replaced a colour tint: the controller used to multiply a button's Image by a green to
        ///     mark the open tab or the running speed, which worked over a flat fill and would have turned the art
        ///     to mud.
        /// </remarks>
        [Test]
        public void EveryButton_HasALitOverlay()
        {
            var prefab = LoadPrefab();

            AssertOverlays(RequireChild(prefab.transform, TabsGroupPath), Tabs, TabSheetPath);
            AssertOverlays(RequireChild(prefab.transform, TimeGroupPath), SpeedButtons, SpeedSheetPath);
        }

        private static void AssertOverlays(RectTransform row, string[] names, string sheetPath)
        {
            foreach (var name in names)
            {
                var button = row.Find(name);
                Assert.IsNotNull(button, "missing button node " + name);

                var overlay = button.Find(SelectedOverlayName);
                Assert.IsNotNull(overlay,
                    name + " has no '" + SelectedOverlayName + "' child, so nothing can show it as the live control");

                Assert.IsFalse(overlay.gameObject.activeSelf,
                    name + "'s lit overlay is enabled in the prefab, so every button would start lit");

                Assert.AreEqual(button.childCount - 1, overlay.GetSiblingIndex(),
                    name + "'s lit overlay must be its LAST child - uGUI draws later siblings on top, and anywhere " +
                    "earlier it would be hidden behind the button's own art.");

                var image = overlay.GetComponent<Image>();
                Assert.IsNotNull(image, name + "'s overlay has no Image");
                Assert.IsNotNull(image.sprite, name + "'s overlay has no sprite");
                Assert.AreEqual(name + SelectedSuffix, image.sprite.name,
                    name + "'s overlay is showing '" + image.sprite.name + "'");
                Assert.AreEqual(sheetPath, AssetDatabase.GetAssetPath(image.sprite),
                    name + "'s overlay is not drawing art off " + sheetPath);

                Assert.IsFalse(image.raycastTarget,
                    name + "'s overlay must not raycast: the button's own Image is the clickable area, and an " +
                    "overlay that took raycasts would sit between the pointer and it.");

                var rect = overlay as RectTransform;
                Assert.AreEqual(Vector2.zero, rect.anchorMin, name + "'s overlay must fill the button (anchorMin)");
                Assert.AreEqual(Vector2.one, rect.anchorMax, name + "'s overlay must fill the button (anchorMax)");
                Assert.AreEqual(Vector2.zero, rect.sizeDelta, name + "'s overlay must not be inset");
            }
        }

        /// <summary>
        ///     Both bars wear the surface texture, and the importer did not downscale it.
        /// </summary>
        /// <remarks>
        ///     The imported size is checked as well as the sprite reference because a sprite's rect is stated in
        ///     SOURCE pixels and reads the same whether or not the texture underneath was crushed - so the sprite
        ///     alone can look perfect while the bar renders a soft, wrong-looking band.
        /// </remarks>
        [Test]
        public void BothBars_WearTheirSurfaceAtNativeSize()
        {
            var prefab = LoadPrefab();

            foreach (var name in new[] { TopBarName, BottomBarName })
            {
                var bar = RequireChild(prefab.transform, name);
                var image = bar.GetComponent<Image>();
                Assert.IsNotNull(image, name + " has no Image");
                Assert.IsNotNull(image.sprite, name + " has no surface sprite, so it draws as a flat fill");

                Assert.AreEqual(TopBarSurfacePath, AssetDatabase.GetAssetPath(image.sprite),
                    name + " is not drawing its surface off " + TopBarSurfacePath);
                Assert.AreEqual(TopBarSurfaceSpriteName, image.sprite.name,
                    name + " is showing '" + image.sprite.name + "'");
                Assert.AreEqual(
                    Color.white, image.color,
                    name + " is tinted, which multiplies the surface down - its colour must be white.");
            }

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TopBarSurfacePath);
            Assert.IsNotNull(texture, "no imported texture at " + TopBarSurfacePath);

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(TopBarSurfacePath);
            Assert.IsNotNull(sprite, "the surface sheet did not import as a sprite");
            Assert.AreEqual(
                sprite.rect.width, texture.width, 0.5f,
                $"the surface sprite is {sprite.rect.width:0} px wide but the imported texture is " +
                $"{texture.width} px - the importer downscaled the sheet, which is silent everywhere except on screen.");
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
    }
}
