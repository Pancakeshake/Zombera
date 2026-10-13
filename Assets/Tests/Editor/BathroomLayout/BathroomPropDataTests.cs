using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.Tests.Editor.BathroomLayout
{
    /// <summary>
    ///     Pins the FRONT DATUM of the shipped prop data: which end of each prefab is its back.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A TEST FOR A DATUM. <c>FrontIsNegativeZ</c> cannot be derived from a prop's name, its role or
    ///     its bounds — the bounds of a vanity are -0.251..+0.231 and say nothing — so it is measured once per
    ///     prefab and stored. Nothing in the placer can notice when it is wrong: the prop still seats against
    ///     a wall at exactly the right clearance, and only the object's FRONT and BACK are swapped, which is
    ///     a silent wrong answer that reads as correct in every clearance table.
    ///     </para>
    ///     <para>
    ///     THAT IS EXACTLY WHAT HAPPENED. Every toilet was placed with its bowl in the wall and its tank in
    ///     the room, was reported correct twice, and was only settled by measuring the geometry — a toilet is
    ///     0.83 m tall at the tank and 0.40 m at the bowl rim, and in all seven prefabs the tall half sits at
    ///     local +Z. See <c>AgentScripts/MeasureToiletFacing.cs</c> to re-measure, and
    ///     <c>MeasurePropFronts.cs</c> for the fixtures whose front is an overhanging part.
    ///     </para>
    ///     <para>
    ///     These assert the SHIPPED data rather than the code, because the data is what carries the mistake —
    ///     the catalog the generator packs from and the palette asset the studio tool reads.
    ///     </para>
    /// </remarks>
    public sealed class BathroomPropDataTests
    {
        private const string PalettePath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

        /// <summary>
        ///     A toilet's bowl reaches to local -Z in every prefab of the set, so its front is -Z.
        /// </summary>
        /// <remarks>
        ///     Measured, all seven: <c>Toilet01</c> cover z [0.084..0.111] y up to 0.814 with its seat
        ///     reaching -0.341; <c>Toilet02</c> handle z [0.252..0.309] with its seat reaching -0.323;
        ///     the same shape on 03 to 07, each with the raised lid and the flush button in the +Z half.
        /// </remarks>
        [Test]
        public void Catalog_EveryToiletFacesLocalNegativeZ()
        {
            var checkedToilets = 0;

            foreach (var module in BathroomModuleCatalog.All)
            {
                if (!module.Prefab.StartsWith("Toilet", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                checkedToilets++;
                Assert.IsTrue(module.FrontIsNegativeZ,
                    $"'{module.Prefab}' must face local -Z, or its bowl is seated against the wall — " +
                    "re-measure with AgentScripts/MeasureToiletFacing.cs");
            }

            Assert.Greater(checkedToilets, 0, "the catalog must list at least one toilet");
        }

        /// <summary>The palette asset carries its own copy of the datum, and it must agree.</summary>
        [Test]
        public void Palette_EveryToiletFacesLocalNegativeZ()
        {
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
            Assert.IsNotNull(palette, "no palette at " + PalettePath);

            var checkedToilets = 0;

            foreach (var entry in palette.entries)
            {
                if (string.IsNullOrEmpty(entry.prefabName) ||
                    !entry.prefabName.StartsWith("Toilet", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                checkedToilets++;
                Assert.IsTrue(entry.frontIsNegativeZ,
                    $"palette entry '{entry.prefabName}' must face local -Z, or the tool seats its bowl " +
                    "against the wall while every clearance still reads correct");
            }

            Assert.Greater(checkedToilets, 0, "the shipped palette must list at least one toilet");
        }
    }
}
