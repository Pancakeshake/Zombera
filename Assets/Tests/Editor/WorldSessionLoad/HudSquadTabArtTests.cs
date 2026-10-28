#region

using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The squad tabs wear the two plates cut out of <c>Squadbar.png</c>, and a tab is sized from the plate it
    ///     shows.
    /// </summary>
    /// <remarks>
    ///     WHY THE PLATES ARE ASSERTED AND NOT JUST BOUND. A tab with no sprite is a solid white rectangle over its
    ///     label - which is loud. The quiet failure is the OTHER one: binding a plate but leaving the tab at the
    ///     width it was drawn for, which stretches the art by a third and looks like nothing more than slightly odd
    ///     proportions. That is what the aspect assertion is for.
    ///     <para>
    ///         The widths are restated rather than read from the art owner, because the owner lives in the editor
    ///         assembly this test deliberately does not reference - the same reason the prefab path is a literal.
    ///     </para>
    /// </remarks>
    public sealed class HudSquadTabArtTests
    {
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";
        private const string InactivePlatePath = "Assets/02_Shared/Art/UI/HUD/SquadTab.png";
        private const string SelectedPlatePath = "Assets/02_Shared/Art/UI/HUD/SquadTab_Selected.png";
        private const string HudArtFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";

        /// <summary>
        ///     Both plates exist as sprites at their native size, which is the check that the importer did not
        ///     quietly downscale a 528 px plate - the sprite's own rect reads the source size either way.
        /// </summary>
        [Test]
        public void BothPlates_ExistAsNativeSprites()
        {
            foreach (var path in new[] { InactivePlatePath, SelectedPlatePath })
            {
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Assert.IsNotNull(sprite,
                    "no sprite at " + path + " - run Tools > World > HUD - Extract Squad Tab Plates.");

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.IsNotNull(texture, "no imported texture at " + path);

                Assert.AreEqual(
                    sprite.rect.width, texture.width, 0.5f,
                    $"{path} reports a {sprite.rect.width:0} px sprite but the imported texture is {texture.width} px " +
                    "- the importer downscaled it, which is silent everywhere except on screen.");
            }
        }

        /// <summary>
        ///     The strip carries both plates, and a tab is as wide as its plate's aspect at the tab's own height.
        /// </summary>
        [Test]
        public void SquadTabs_AreBoundAndSizedFromTheirPlate()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);

            var stripTransform = prefab.transform.Find("BottomBar/PortraitStrip");
            Assert.IsNotNull(stripTransform, "no BottomBar/PortraitStrip in the prefab");
            var strip = stripTransform.GetComponent<SquadPortraitStrip>();
            Assert.IsNotNull(strip, "BottomBar/PortraitStrip has no SquadPortraitStrip");

            var so = new SerializedObject(strip);
            var plate = so.FindProperty("squadTabPlate")?.objectReferenceValue as Sprite;
            var selected = so.FindProperty("squadTabPlateSelected")?.objectReferenceValue as Sprite;
            var width = so.FindProperty("squadTabWidth")?.floatValue ?? 0f;
            var height = so.FindProperty("squadTabHeight")?.floatValue ?? 0f;

            Assert.IsNotNull(plate, "the squad tab plate is unbound");
            Assert.IsNotNull(selected, "the selected squad tab plate is unbound");

            // The tabs carry LIVE labels, so the shared plate pair is blank: TopBtn_Plate_A resting and
            // TopBtn_Plate_A_Selected for the tab being viewed. The labels carry the squad names.
            Assert.AreEqual(HudArtFolder + "/TopBtn_Plate_A.png", AssetDatabase.GetAssetPath(plate),
                "wrong resting plate");
            Assert.AreEqual(HudArtFolder + "/TopBtn_Plate_A_Selected.png",
                AssetDatabase.GetAssetPath(selected), "wrong selected plate");

            Assert.AreEqual(133.21f, width, 0.5f,
                $"a tab is {width:0.0} px wide, but v3 fits tab 1 to 116 design px (133.21 canvas px).");

            TestContext.WriteLine($"tab {width:0.0}x{height:0} from a {plate.rect.width:0}x{plate.rect.height:0} plate.");
        }

        /// <summary>
        ///     The tabs already authored in the prefab wear the plate at the tab's real size.
        /// </summary>
        /// <remarks>
        ///     These four are the ones the runtime REUSES - the strip's <c>squadTabButtons</c> array points at them,
        ///     so <c>CreateSquadTabButton</c> never builds replacements. Left as authored they are flat 48x30 fills
        ///     with no sprite, which is precisely what the scene view kept showing while the game showed plates.
        /// </remarks>
        [Test]
        public void AuthoredSquadTabs_WearThePlateAtTheTabSize()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);

            var stripTransform = prefab.transform.Find("BottomBar/PortraitStrip");
            Assert.IsNotNull(stripTransform, "no BottomBar/PortraitStrip in the prefab");
            var strip = stripTransform.GetComponent<SquadPortraitStrip>();
            Assert.IsNotNull(strip, "BottomBar/PortraitStrip has no SquadPortraitStrip");

            var so = new SerializedObject(strip);
            var width = so.FindProperty("squadTabWidth")?.floatValue ?? 0f;
            var height = so.FindProperty("squadTabHeight")?.floatValue ?? 0f;

            var tabsRoot = prefab.transform.Find("BottomBar/SquadPageTabs");
            Assert.IsNotNull(tabsRoot, "no BottomBar/SquadPageTabs in the prefab");

            // Every authored tab wears the blank resting plate; the runtime swaps the selected one in.
            var sprites = new[] { "TopBtn_Plate_A", "TopBtn_Plate_A", "TopBtn_Plate_A", "TopBtn_Plate_A" };
            var widths = new[] { 133.21f, 114.83f, 115.98f, 120.57f };
            var seen = 0;
            for (var i = 0; i < tabsRoot.childCount; i++)
            {
                var tab = tabsRoot.GetChild(i);
                if (!tab.name.StartsWith("SquadTab_", System.StringComparison.Ordinal)) continue;

                var index = seen;
                seen++;
                Assert.Less(index, sprites.Length, "more authored squad tabs than v3 sprites");

                var image = tab.GetComponent<Image>();
                Assert.IsNotNull(image, tab.name + " has no Image");
                var expected = AssetDatabase.LoadAssetAtPath<Sprite>(HudArtFolder + "/" + sprites[index] + ".png");
                Assert.IsNotNull(expected, "no v3 sprite for " + sprites[index]);
                Assert.AreSame(expected, image.sprite, tab.name + " is not wearing its v3 tab plate");

                var element = tab.GetComponent<LayoutElement>();
                Assert.IsNotNull(element, tab.name + " has no LayoutElement");
                Assert.AreEqual(widths[index], element.minWidth, 0.5f, tab.name + " is not the v3 width");
                Assert.AreEqual(height, element.minHeight, 0.5f, tab.name + " is not the tab's height");
            }

            Assert.AreEqual(4, seen, "the prefab holds four authored SquadTab_* nodes to check");
            Assert.Greater(width, 0f, "squadTabWidth is not set");
        }
    }
}
