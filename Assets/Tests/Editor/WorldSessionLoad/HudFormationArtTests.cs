#region

using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Systems;
using Zombera.UI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The quick-formation row is authored in the prefab, wears the plates cut out of
    ///     <c>formationcontrols.png</c>, and the strip binds to those nodes rather than building its own.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS ASSERTED AT ALL. This row used to exist only at runtime: five buttons built as the strip came
    ///     up, which is why they appeared in play mode and were invisible in the Scene View. The fix moves them into
    ///     the prefab, and the failure mode of getting that half-right is quiet - the strip does not replace a node
    ///     it finds, so a row that is authored but NOT bound leaves five dead buttons sitting in the prefab while a
    ///     second set does the work. Nothing about that looks wrong until someone clicks one.
    ///     <para>
    ///         The five type/label pairs and the ten plate paths are restated rather than read from
    ///         <c>FormationPresetCatalog</c> and the art owner, for the reason the squad-tab tests already record:
    ///         both live in assemblies this test deliberately does not reference.
    ///     </para>
    /// </remarks>
    public sealed class HudFormationArtTests
    {
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";
        private const string PlateFolder = "Assets/02_Shared/Art/UI/HUD";
        private const string RowPath = "BottomBar/SquadPageTabs/QuickFormationStrip";

        private const string SeparatorName = "Separator";
        private const string HudArtFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";

        private static readonly string[] RestingSprites =
        {
            "IconBtn_Shield", "IconBtn_Target", "IconBtn_Group", "IconBtn_Warning", "IconBtn_Grid"
        };

        private static readonly string[] SelectedSprites =
        {
            "IconBtn_Shield_Red", "IconBtn_Target_Red", "IconBtn_Group_Red",
            "IconBtn_Warning_Red", "IconBtn_Grid_Red"
        };

        private static readonly float[] Widths = { 43.64f, 49.38f, 43.64f, 44.78f, 41.34f };

        /// <summary>The row's five buttons, in the order <c>FormationPresetCatalog.QuickStripPresets</c> declares.</summary>
        private static readonly (FormationType Type, string Label)[] Presets =
        {
            (FormationType.DefaultMovement, "DEF"),
            (FormationType.Spread, "SPR"),
            (FormationType.Wedge, "WDG"),
            (FormationType.DefensiveCircle, "CIR"),
            (FormationType.SpearWall, "SPW")
        };

        /// <summary>
        ///     All ten plates exist as sprites at their native size.
        /// </summary>
        /// <remarks>
        ///     The sprite's rect reads the source size whatever the importer did, so a plate quietly downscaled by a
        ///     platform override still reports the right rect while drawing soft - which is why the imported texture
        ///     is compared too. This is the check the squad-tab plates already carry.
        /// </remarks>
        [Test]
        public void AllTenPlates_ExistAsNativeSprites()
        {
            foreach (var preset in Presets)
            foreach (var suffix in new[] { string.Empty, "_Selected" })
            {
                var path = $"{PlateFolder}/Formation_{preset.Label}{suffix}.png";

                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Assert.IsNotNull(sprite, "no sprite at " + path + " - run Tools > World > HUD - Extract Formation Plates.");

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.IsNotNull(texture, "no imported texture at " + path);

                Assert.AreEqual(
                    sprite.rect.width, texture.width, 0.5f,
                    $"{path} reports a {sprite.rect.width:0} px sprite but the imported texture is {texture.width} px " +
                    "- the importer downscaled it, which is silent everywhere except on screen.");
            }
        }

        /// <summary>
        ///     The row exists in the prefab, after the squad tabs, with one dressed button per preset in order.
        /// </summary>
        /// <remarks>
        ///     THE SIBLING ORDER IS THE LAYOUT. The row is a <c>HorizontalLayoutGroup</c>, so it draws in sibling
        ///     order: a button that slipped an index would still be bound, still be dressed and still be in the wrong
        ///     place - the exact shape of failure that looks like a design choice.
        /// </remarks>
        [Test]
        public void FormationRow_IsAuthoredAndWearsItsRestingPlates()
        {
            var row = ResolveRow(out var strip);
            Assert.IsNotNull(row, "no " + RowPath + " in the prefab - the buttons exist only at runtime again");

            var so = new SerializedObject(strip);
            var buttonWidth = so.FindProperty("quickFormationButtonWidth")?.floatValue ?? 0f;
            var buttonHeight = so.FindProperty("quickFormationButtonHeight")?.floatValue ?? 0f;

            Assert.Greater(buttonWidth, 0f, "quickFormationButtonWidth is not set");
            Assert.Greater(buttonHeight, 0f, "quickFormationButtonHeight is not set");

            var expectedChildren = Presets.Length + 1;
            Assert.AreEqual(expectedChildren, row.childCount,
                "the row should hold " + SeparatorName + " and " + Presets.Length + " buttons");

            Assert.AreEqual(SeparatorName, row.GetChild(0).name,
                "the separator is not first, so it draws between two buttons instead of before them");

            for (var i = 0; i < Presets.Length; i++)
            {
                var preset = Presets[i];
                var child = row.GetChild(i + 1);
                var suffix = " (sibling " + (i + 1) + ")";

                Assert.AreEqual("QuickFormation_" + preset.Label, child.name,
                    "the row is out of order at index " + (i + 1));

                var image = child.GetComponent<Image>();
                Assert.IsNotNull(image, child.name + " has no Image" + suffix);

                var resting = AssetDatabase.LoadAssetAtPath<Sprite>(
                    $"{HudArtFolder}/{RestingSprites[i]}.png");

                Assert.IsNotNull(resting, "no v3 resting sprite for " + preset.Label);
                Assert.AreSame(resting, image.sprite,
                    child.name + " is not wearing its v3 resting plate");

                // THE TINT IS THE BUG THIS ROW ALREADY HAD ONCE. A non-white colour MULTIPLIES the plate, which is
                // what turned the gold art dark olive; white is the only value that leaves the art as painted.
                Assert.AreEqual(Color.white, image.color,
                    child.name + " carries a tint, which multiplies its plate down");

                var element = child.GetComponent<LayoutElement>();
                Assert.IsNotNull(element, child.name + " has no LayoutElement");
                Assert.AreEqual(Widths[i], element.minWidth, 0.5f, child.name + " is not the v3 width");
                Assert.AreEqual(buttonHeight, element.minHeight, 0.5f, child.name + " is not the button's height");
            }
        }

        /// <summary>
        ///     The strip's serialized bindings survive a round trip through the prefab and cover all five presets.
        /// </summary>
        /// <remarks>
        ///     READ THROUGH THE REAL FIELD, not through <c>SerializedObject</c>. The binder writes with
        ///     <c>SerializedObject</c>, so a test that read the same way would agree with a value that never made it
        ///     into the asset. Reading the deserialized array is the only version of this check that can fail.
        /// </remarks>
        [Test]
        public void StripBindings_RoundTripEveryPresetWithBothPlates()
        {
            var row = ResolveRow(out var strip);
            Assert.IsNotNull(row, "no " + RowPath + " in the prefab");

            var field = typeof(SquadPortraitStrip).GetField("quickFormationBindings",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(field, "SquadPortraitStrip has no quickFormationBindings field - has it been renamed?");

            var bindings = field.GetValue(strip) as QuickFormationBinding[];
            Assert.IsNotNull(bindings, "quickFormationBindings did not deserialize as an array");
            Assert.AreEqual(Presets.Length, bindings.Length,
                "the strip binds " + bindings.Length + " of " + Presets.Length + " presets");

            var seen = new Dictionary<FormationType, QuickFormationBinding>();
            foreach (var binding in bindings) seen[binding.type] = binding;

            foreach (var preset in Presets)
            {
                var index = System.Array.FindIndex(Presets, p => p.Label == preset.Label);
                Assert.IsTrue(seen.ContainsKey(preset.Type), preset.Type + " has no binding");

                var binding = seen[preset.Type];

                Assert.IsNotNull(binding.button, preset.Type + " has no button bound");
                Assert.IsTrue(binding.button.transform.IsChildOf(row),
                    preset.Type + "'s button is not inside the row, so the row cannot lay it out");

                Assert.AreEqual("QuickFormation_" + preset.Label, binding.button.name,
                    preset.Type + " is bound to the wrong button");

                Assert.IsNotNull(binding.resting, preset.Type + " has no resting plate");
                Assert.IsNotNull(binding.selected, preset.Type + " has no selected plate");

                Assert.AreEqual($"{HudArtFolder}/{RestingSprites[index]}.png",
                    AssetDatabase.GetAssetPath(binding.resting), preset.Type + "'s resting plate is the wrong asset");
                Assert.AreEqual($"{HudArtFolder}/{SelectedSprites[index]}.png",
                    AssetDatabase.GetAssetPath(binding.selected), preset.Type + "'s selected plate is the wrong asset");
            }
        }

        /// <summary>
        ///     Resolves the strip the HUD controller drives, by path rather than by search.
        /// </summary>
        /// <remarks>
        ///     NOT <c>GetComponentInChildren&lt;SquadPortraitStrip&gt;</c>. That returns the FIRST strip in hierarchy
        ///     order - the squad panel's RosterStrip - and a test that picks that one asserts against a strip the
        ///     controller never reads. The same lookup is what put the squad tab plates on the wrong strip and left
        ///     this one unbound.
        ///     <para>
        ///         The row is NOT a child of the strip: both hang off the bottom bar, the strip as
        ///         <c>BottomBar/PortraitStrip</c> and the tabs row as <c>BottomBar/SquadPageTabs</c>. The strip finds
        ///         it through <c>transform.parent</c>, and so does this.
        ///     </para>
        /// </remarks>
        private static RectTransform ResolveRow(out SquadPortraitStrip strip)
        {
            strip = null;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);

            var stripTransform = prefab.transform.Find("BottomBar/PortraitStrip");
            Assert.IsNotNull(stripTransform, "no BottomBar/PortraitStrip in the prefab");

            strip = stripTransform.GetComponent<SquadPortraitStrip>();
            Assert.IsNotNull(strip, "BottomBar/PortraitStrip has no SquadPortraitStrip");

            var enabled = new SerializedObject(strip).FindProperty("enableQuickFormationStrip");
            Assert.IsNotNull(enabled, "SquadPortraitStrip has no enableQuickFormationStrip field");
            Assert.IsTrue(enabled.boolValue,
                "enableQuickFormationStrip is off on the bottom strip, so the whole row is hidden");

            var tabsRoot = stripTransform.parent != null
                ? stripTransform.parent.Find("SquadPageTabs") as RectTransform
                : null;
            Assert.IsNotNull(tabsRoot, "no SquadPageTabs beside BottomBar/PortraitStrip");

            return tabsRoot.Find("QuickFormationStrip") as RectTransform;
        }
    }
}
