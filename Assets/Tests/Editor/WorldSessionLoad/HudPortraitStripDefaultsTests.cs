#region

using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.UI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The portrait strip's two data-driven settings: how many cards it shows, and whether the health fill is
    ///     tinted or left as painted.
    /// </summary>
    /// <remarks>
    ///     BOTH WERE WRONG IN THE SAME WAY, which is why they are asserted together. The health tint and the card
    ///     count were each written to the FIRST <c>SquadPortraitStrip</c> in the prefab - the squad panel's
    ///     RosterStrip - while the strip that actually shows cards is <c>BottomBar/PortraitStrip</c>. One left the
    ///     bottom bar's health plate multiplied down to a dark red, the other left the bottom row on a hard-coded
    ///     ten. A test that resolves the strip by PATH is the only kind that can catch either.
    /// </remarks>
    public sealed class HudPortraitStripDefaultsTests
    {
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";
        private const string BottomStripPath = "BottomBar/PortraitStrip";

        /// <summary>The flat pair a colour-block bar is drawn with. Restated; it is the code default on the strip.</summary>
        private static readonly Color FlatLow = new(0.72f, 0.22f, 0.12f, 1f);

        private static readonly Color FlatFull = new(0.22f, 0.65f, 0.30f, 1f);

        /// <summary>
        ///     The strip that wears a health plate has a white tint; the ones that are flat colour blocks keep theirs.
        /// </summary>
        /// <remarks>
        ///     <c>TickBars</c> writes <c>Color.Lerp(hpLow, hpFull, frac)</c> into <c>hpFill.color</c> on every strip.
        ///     Over flat art that lerp IS the bar. Over a plate it MULTIPLIES it, so a green endpoint cuts the red
        ///     channel of a red plate to a fifth and the bar reads as dark. White at both ends is the only value that
        ///     makes the lerp a no-op, and writing it to the wrong strip leaves the bug in place while reporting
        ///     success.
        /// </remarks>
        [Test]
        public void HealthTint_IsWhiteOnTheArtStripAndColouredOnTheFlatOnes()
        {
            var prefab = Load();
            var strips = prefab.GetComponentsInChildren<SquadPortraitStrip>(true);
            Assert.Greater(strips.Length, 0, "no SquadPortraitStrip in the prefab");

            var artStrips = 0;
            var flatStrips = 0;
            var bottomSeen = false;

            foreach (var strip in strips)
            {
                var so = new SerializedObject(strip);
                var low = so.FindProperty("hpLow")?.colorValue ?? Color.black;
                var full = so.FindProperty("hpFull")?.colorValue ?? Color.black;

                var path = PathOf(strip);
                var wearsArt = TryGetFillSprite(strip, out var sprite) && IsProjectArt(sprite);

                if (!wearsArt)
                {
                    flatStrips++;
                    Assert.AreEqual(FlatLow, low,
                        path + " is a flat colour block, so its low-health colour IS the bar and must not be white");
                    Assert.AreEqual(FlatFull, full,
                        path + " is a flat colour block, so its full-health colour IS the bar and must not be white");
                    continue;
                }

                artStrips++;

                Assert.AreEqual(Color.white, low,
                    path + " wears health art, so its low tint multiplies the plate down - it must be white");
                Assert.AreEqual(Color.white, full,
                    path + " wears health art, so its full tint multiplies the plate down - it must be white");

                if (!string.Equals(path, "WorldHUDCanvas/" + BottomStripPath, StringComparison.Ordinal)) continue;

                bottomSeen = true;
            }

            Assert.Greater(artStrips, 0,
                "no strip wears a health plate, so nothing is actually being untinted");
            Assert.IsTrue(bottomSeen,
                "the bottom strip is not one of the art strips - has its health plate been unbound?");
        }

        /// <summary>
        ///     The bottom strip shows nine cards, and the code's ceiling agrees with that number.
        /// </summary>
        /// <remarks>
        ///     THE TWO HALVES MUST MATCH, and either one alone is a silent bug. The prefab's field is
        ///     <c>slotsPerSquadTab</c>; the row clones slots up to it. The code's <c>MaxBottomStripPortraitCards</c>
        ///     clamps it. A prefab value above the cap would be quietly reduced, and a cap below the prefab value
        ///     would quietly shrink the row - which is exactly what happened when the strip forced a FLOOR of ten and
        ///     a prefab asking for five still came up with ten.
        /// </remarks>
        [Test]
        public void PortraitCards_AreCappedAtNine()
        {
            var capField = typeof(SquadPortraitStrip).GetField("MaxBottomStripPortraitCards",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.IsNotNull(capField, "SquadPortraitStrip has no MaxBottomStripPortraitCards - has it been renamed?");

            var cap = (int)capField.GetRawConstantValue();
            Assert.AreEqual(9, cap, "the code's portrait card cap is not nine");

            var strip = Load().transform.Find(BottomStripPath);
            Assert.IsNotNull(strip, "no " + BottomStripPath + " in the prefab");

            var component = strip.GetComponent<SquadPortraitStrip>();
            Assert.IsNotNull(component, BottomStripPath + " has no SquadPortraitStrip");

            var field = new SerializedObject(component).FindProperty("slotsPerSquadTab");
            Assert.IsNotNull(field, "SquadPortraitStrip has no slotsPerSquadTab field");

            Assert.AreEqual(cap, field.intValue,
                "the bottom strip is set to " + field.intValue + " cards against a cap of " + cap
                + "; the prefab chooses the number and the cap only bounds it, so the two have to agree");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static GameObject Load()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);
            return prefab;
        }

        private static bool TryGetFillSprite(SquadPortraitStrip strip, out Sprite sprite)
        {
            sprite = null;

            var slot = strip.GetComponentInChildren<SquadPortraitSlot>(true);
            if (slot == null || slot.hpFill == null) return false;

            sprite = slot.hpFill.sprite;
            return sprite != null;
        }

        /// <summary>
        ///     True for a sprite living in <c>Assets/</c> - a plate cut from a sheet.
        /// </summary>
        /// <remarks>
        ///     A built-in sprite DOES have an asset path: <c>Resources/unity_builtin_extra</c>. Testing for an empty
        ///     path, as the first version of the tool did, classifies every flat fill as art and whitens the strips
        ///     whose colour is the bar.
        /// </remarks>
        private static bool IsProjectArt(Sprite sprite)
        {
            var path = AssetDatabase.GetAssetPath(sprite);
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal);
        }

        private static string PathOf(SquadPortraitStrip strip)
        {
            var path = strip.gameObject.name;
            var parent = strip.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }

            return path;
        }
    }
}
