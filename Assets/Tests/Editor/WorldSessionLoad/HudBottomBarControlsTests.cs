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
    ///     The bottom bar's two leading controls: the arrow that collapses it, and the authored <c>+</c>.
    /// </summary>
    /// <remarks>
    ///     BOTH ARE ASSERTED FROM THE SAVED PREFAB because both have already been wrong in the same way - dressed,
    ///     correctly placed, and inert. The arrow carried art and a layout slot for a whole release with NO listener
    ///     anywhere, which is why the collapse action had to be built a second time as a runtime "Squads" button
    ///     beside it. The <c>+</c> was built at runtime too, so it never appeared in the Scene View at all.
    ///     <para>
    ///         The plate paths and the arrow names are restated rather than read from the tools that write them, for
    ///         the reason the squad-tab tests already record: those tools live in the editor assembly this test
    ///         deliberately does not reference.
    ///     </para>
    /// </remarks>
    public sealed class HudBottomBarControlsTests
    {
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";
        private const string PlateFolder = "Assets/02_Shared/Art/UI/HUD";
        private const string PlusRestingPath = PlateFolder + "/AddSquadTab.png";
        private const string PlusLitPath = PlateFolder + "/AddSquadTab_Selected.png";
        private const string ArrowSheetPath = "Assets/02_Shared/Art/UI/Dropdownarrow.png";

        private const string TabsPath = "BottomBar/SquadPageTabs";

        /// <summary>
        ///     Both plus plates exist as sprites at their native size.
        /// </summary>
        /// <remarks>
        ///     The sprite rect reads the source size whatever the importer did, so a plate downscaled by a platform
        ///     override still reports the right rect while drawing soft - which is why the imported texture is
        ///     compared too.
        /// </remarks>
        [Test]
        public void BothPlusPlates_ExistAsNativeSprites()
        {
            foreach (var path in new[] { PlusRestingPath, PlusLitPath })
            {
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Assert.IsNotNull(sprite,
                    "no sprite at " + path + " - run Tools > World > HUD - Extract Add-Squad Plates.");

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.IsNotNull(texture, "no imported texture at " + path);

                Assert.AreEqual(
                    sprite.rect.width, texture.width, 0.5f,
                    $"{path} reports a {sprite.rect.width:0} px sprite but the imported texture is {texture.width} px " +
                    "- the importer downscaled it, which is silent everywhere except on screen.");
            }
        }

        /// <summary>
        ///     The <c>+</c> is authored in the row, wearing the plus plate at the plate's own aspect.
        /// </summary>
        /// <remarks>
        ///     THE HIGHLIGHT STATE IS CHECKED, NOT JUST THE SPRITE. The sheet draws two states and neither means
        ///     "selected" - this button has no selected state - so the lit plate is the pointer state. A button whose
        ///     <c>SpriteState</c> lost it looks entirely correct at rest and simply never lights up, which no prefab
        ///     screenshot can show.
        /// </remarks>
        [Test]
        public void AddSquadButton_IsAuthoredInTheRowWearingThePlusPlate()
        {
            var tabs = ResolveTabs(out var strip);
            Assert.IsNotNull(tabs, "no " + TabsPath + " in the prefab");

            var node = tabs.Find("AddSquadTab");
            Assert.IsNotNull(node,
                "no AddSquadTab in the prefab - the plus is built at runtime again and stays invisible in the "
                + "Scene View");

            var resting = AssetDatabase.LoadAssetAtPath<Sprite>(PlusRestingPath);
            var lit = AssetDatabase.LoadAssetAtPath<Sprite>(PlusLitPath);
            Assert.IsNotNull(resting, "no resting plus plate at " + PlusRestingPath);
            Assert.IsNotNull(lit, "no lit plus plate at " + PlusLitPath);

            var image = node.GetComponent<Image>();
            Assert.IsNotNull(image, "AddSquadTab has no Image");
            Assert.AreSame(resting, image.sprite, "AddSquadTab is not wearing the plus plate");
            Assert.AreEqual(Color.white, image.color, "AddSquadTab carries a tint, which multiplies the plate down");

            var button = node.GetComponent<Button>();
            Assert.IsNotNull(button, "AddSquadTab has no Button");
            Assert.AreEqual(Selectable.Transition.SpriteSwap, button.transition,
                "AddSquadTab does not use a sprite swap, so its lit plate never shows");
            Assert.AreSame(lit, button.spriteState.highlightedSprite,
                "AddSquadTab has no lit plate on hover");

            var height = ReadTabHeight(strip);
            var expectedWidth = height * (resting.rect.width / resting.rect.height);

            var element = node.GetComponent<LayoutElement>();
            Assert.IsNotNull(element, "AddSquadTab has no LayoutElement");
            Assert.AreEqual(expectedWidth, element.preferredWidth, 0.5f,
                $"AddSquadTab is {element.preferredWidth:0.0} px wide, but the plate's aspect at {height:0} px tall "
                + $"gives {expectedWidth:0.0} - anything else stretches the plate.");
            Assert.AreEqual(height, element.preferredHeight, 0.5f, "AddSquadTab is not the row's height");

            AssertSitsAfterTheLastSquadTab(tabs, node);
        }

        /// <summary>
        ///     The arrow is bound to the controller with both of its plates, and the drop-tab it replaces is off.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE WHOLE CONTRACT FOR THE COLLAPSE CONTROL. The node alone is worthless: the tool places art,
        ///     and only these three references make a click do anything. The drop-tab check is the other half - with
        ///     its flag still on, a second "Squads" button is built at runtime beside the arrow and the row has two
        ///     controls for one action again.
        /// </remarks>
        [Test]
        public void BarToggle_IsBoundToTheControllerAndOwnsTheCollapse()
        {
            var tabs = ResolveTabs(out _);
            Assert.IsNotNull(tabs, "no " + TabsPath + " in the prefab");

            var node = tabs.Find("BarToggle");
            Assert.IsNotNull(node, "no BarToggle at the head of the row");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var controller = prefab.GetComponentInChildren<WorldHUDController>(true);
            Assert.IsNotNull(controller, "no WorldHUDController in the prefab");

            var so = new SerializedObject(controller);

            var bound = so.FindProperty("bottomBarToggleButton")?.objectReferenceValue as Button;
            Assert.IsNotNull(bound,
                "bottomBarToggleButton is unbound, so the arrow does nothing when it is clicked");
            Assert.AreSame(node.GetComponent<Button>(), bound, "bottomBarToggleButton points at the wrong node");

            var down = so.FindProperty("bottomBarCollapsePlate")?.objectReferenceValue as Sprite;
            var up = so.FindProperty("bottomBarExpandPlate")?.objectReferenceValue as Sprite;
            Assert.IsNotNull(down, "the arrow has no down plate, so it cannot show the bar is open");
            Assert.IsNotNull(up, "the arrow has no up plate, so it cannot show the bar is collapsed");

            Assert.AreEqual("Bar_Collapse", down.name, "the down plate is not the collapse arrow");
            Assert.AreEqual("Bar_Expand", up.name, "the up plate is not the expand arrow");
            Assert.AreEqual(ArrowSheetPath, AssetDatabase.GetAssetPath(down), "the down plate is from another sheet");
            Assert.AreEqual(ArrowSheetPath, AssetDatabase.GetAssetPath(up), "the up plate is from another sheet");

            var dropTab = so.FindProperty("enableBottomSquadsDropTab");
            Assert.IsNotNull(dropTab, "WorldHUDController has no enableBottomSquadsDropTab field");
            Assert.IsFalse(dropTab.boolValue,
                "enableBottomSquadsDropTab is on, so a second 'Squads' button is built at runtime beside the arrow");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>
        ///     Resolves the row and the strip the HUD controller drives, by path rather than by search.
        /// </summary>
        /// <remarks>
        ///     NOT <c>GetComponentInChildren&lt;SquadPortraitStrip&gt;</c>. That returns the squad panel's RosterStrip
        ///     - a strip the controller never reads - which is how the squad tab plates ended up bound to the wrong
        ///     one and the scene view kept disagreeing with the game.
        /// </remarks>
        private static Transform ResolveTabs(out SquadPortraitStrip strip)
        {
            strip = null;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);

            var stripTransform = prefab.transform.Find("BottomBar/PortraitStrip");
            Assert.IsNotNull(stripTransform, "no BottomBar/PortraitStrip in the prefab");

            strip = stripTransform.GetComponent<SquadPortraitStrip>();
            Assert.IsNotNull(strip, "BottomBar/PortraitStrip has no SquadPortraitStrip");

            return stripTransform.parent != null ? stripTransform.parent.Find("SquadPageTabs") : null;
        }

        private static float ReadTabHeight(SquadPortraitStrip strip)
        {
            var height = new SerializedObject(strip).FindProperty("squadTabHeight")?.floatValue ?? 0f;
            Assert.Greater(height, 0f, "squadTabHeight is not set on the bottom strip");
            return height;
        }

        private static void AssertSitsAfterTheLastSquadTab(Transform tabs, Transform node)
        {
            var lastTab = -1;
            for (var i = 0; i < tabs.childCount; i++)
            {
                if (tabs.GetChild(i).name.StartsWith("SquadTab_", System.StringComparison.Ordinal)) lastTab = i;
            }

            Assert.Greater(lastTab, -1, "the row holds no SquadTab_* nodes");
            Assert.AreEqual(lastTab + 1, node.GetSiblingIndex(),
                "AddSquadTab is not immediately after the last squad tab - the row draws in sibling order");

            var formations = tabs.Find("QuickFormationStrip");
            if (formations == null) return;

            Assert.Greater(formations.GetSiblingIndex(), node.GetSiblingIndex(),
                "the formation row is not after the plus, so the two rows have swapped");
        }
    }
}
