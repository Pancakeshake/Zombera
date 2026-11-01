// Catalogue costs: exact PLAN §4.2/§4.3 rows and the closed material id set.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataBuildCatalogCostTests
    {
        private static ItemCost Cost(string itemId, int count) => new ItemCost(itemId, count);

        private static void AssertRow(string id, int tier, params ItemCost[] expected)
        {
            DataTestAssert.Costs(expected, BuildCatalog.Get(id).CostAt(tier));
        }

        [Test]
        public void EveryCostLine_UsesOnlyTheElevenAllowedMaterialIds()
        {
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                for (var tier = def.MinTier; tier <= def.MaxTier; tier++)
                {
                    var row = def.CostAt(tier);
                    Assert.That(row.Length, Is.GreaterThan(0), def.Id + " tier " + tier);
                    for (var line = 0; line < row.Length; line++)
                    {
                        Assert.That(BuildItemIds.IsAllowedMaterial(row[line].ItemId), Is.True,
                            def.Id + " tier " + tier + " uses " + row[line].ItemId);
                        Assert.That(row[line].Count, Is.GreaterThan(0), def.Id + " " + row[line].ItemId);
                    }
                }
            }
        }

        [Test]
        public void EveryDistinctMaterialId_IsUsedSomewhereInTheCatalogue()
        {
            var used = new HashSet<string>();
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                for (var tier = def.MinTier; tier <= def.MaxTier; tier++)
                {
                    var row = def.CostAt(tier);
                    for (var line = 0; line < row.Length; line++)
                    {
                        used.Add(row[line].ItemId);
                    }
                }
            }

            foreach (var id in BuildItemIds.AllowedMaterialIds)
            {
                Assert.That(used.Contains(id), Is.True, "no catalogue row uses " + id);
            }

            // 11 consts, 10 distinct ids: Wire and BarbedWire are both mat_wire (the tree has no
            // separate barbed-wire item), so the catalogue can only ever use ten strings.
            Assert.That(used.Count, Is.EqualTo(10));
        }

        [Test]
        public void NoTierRow_RepeatsAMaterial()
        {
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                for (var tier = def.MinTier; tier <= def.MaxTier; tier++)
                {
                    var row = def.CostAt(tier);
                    var seen = new HashSet<string>();
                    for (var line = 0; line < row.Length; line++)
                    {
                        Assert.That(seen.Add(row[line].ItemId), Is.True,
                            def.Id + " tier " + tier + " repeats " + row[line].ItemId);
                    }
                }
            }
        }

        [Test]
        public void Wall_AllFourTierCosts_AreExact()
        {
            AssertRow("wall", 1, Cost("mat_wood", 4), Cost("mat_plank", 6), Cost("mat_nails", 6));
            AssertRow("wall", 2, Cost("mat_scrap_metal", 4), Cost("mat_plank", 4), Cost("mat_nails", 4));
            AssertRow("wall", 3, Cost("mat_metal_sheet", 5), Cost("mat_nails", 4));
            AssertRow("wall", 4, Cost("mat_stone", 5), Cost("mat_clay", 3));
        }

        [Test]
        public void FoundationTierFour_AndWatchtowerExtremes_AreExact()
        {
            AssertRow("foundation", 4, Cost("mat_stone", 6), Cost("mat_clay", 4));
            AssertRow("watchtower", 1,
                Cost("mat_wood", 12), Cost("mat_plank", 12), Cost("mat_nails", 12), Cost("mat_rope", 4));
            AssertRow("watchtower", 4,
                Cost("mat_stone", 10), Cost("mat_clay", 8), Cost("mat_nails", 4));
        }

        [Test]
        public void WindowWall_GateAndNoiseTrap_KeepTheirGlassWireAndRope()
        {
            AssertRow("window_wall", 1,
                Cost("mat_wood", 3), Cost("mat_plank", 4), Cost("mat_nails", 2), Cost("mat_glass", 1));
            AssertRow("gate_small", 1,
                Cost("mat_wood", 4), Cost("mat_plank", 3), Cost("mat_nails", 4), Cost("mat_rope", 2));
            AssertRow("gate_small", 2, Cost("mat_scrap_metal", 4), Cost("mat_nails", 3), Cost("mat_wire", 1));
            AssertRow("gate_large", 1,
                Cost("mat_wood", 4), Cost("mat_plank", 4), Cost("mat_nails", 6), Cost("mat_rope", 2));
            AssertRow("noise_trap", 2,
                Cost("mat_scrap_metal", 3), Cost("mat_wire", 2), Cost("mat_glass", 1));
        }

        [Test]
        public void BarbedWire_AndWallPlate_StartAtTheirRealTier()
        {
            Assert.That(BuildCatalog.Get("barbed_wire").CostByTier[1].Length, Is.EqualTo(0));
            AssertRow("barbed_wire", 2, Cost("mat_scrap_metal", 3), Cost("mat_wire", 4));
            // Wire and BarbedWire share mat_wire, so this row is one line of seven (3 + 4).
            AssertRow("barbed_wire", 3, Cost("mat_wire", 7));
            AssertRow("wall_plate", 2, Cost("mat_scrap_metal", 4), Cost("mat_nails", 4));
            AssertRow("wall_plate", 3, Cost("mat_metal_sheet", 6), Cost("mat_nails", 4));
            AssertRow("wall_plate", 4, Cost("mat_stone", 6), Cost("mat_nails", 2));
        }

        [Test]
        public void StationAndStorageCosts_AreThePlannedLists()
        {
            AssertRow("campfire", 1, Cost("mat_plank", 4), Cost("mat_wood", 2));
            AssertRow("workbench", 1, Cost("mat_plank", 6), Cost("mat_nails", 8));
            AssertRow("forge", 1, Cost("mat_clay", 8), Cost("mat_scrap_metal", 6), Cost("mat_nails", 4));
            AssertRow("sewing_table", 1,
                Cost("mat_plank", 6), Cost("mat_nails", 4), Cost("mat_rope", 2));
            AssertRow("chem_bench", 1, Cost("mat_plank", 6), Cost("mat_glass", 4), Cost("mat_nails", 2));
            AssertRow("sawhorse", 1, Cost("mat_plank", 4), Cost("mat_nails", 4));
            AssertRow("ammo_press", 1,
                Cost("mat_scrap_metal", 8), Cost("mat_metal_sheet", 4), Cost("mat_nails", 4));
            AssertRow("cooking_stove", 1, Cost("mat_scrap_metal", 6), Cost("mat_clay", 4));
            AssertRow("storage_crate", 1, Cost("mat_plank", 6), Cost("mat_nails", 6));
            AssertRow("storage_shelf", 1, Cost("mat_plank", 8), Cost("mat_nails", 6));
            AssertRow("locker", 2,
                Cost("mat_scrap_metal", 4), Cost("mat_metal_sheet", 4), Cost("mat_nails", 4));
            AssertRow("stash", 1, Cost("mat_plank", 4), Cost("mat_rope", 2));
            AssertRow("claim_flag", 1, Cost("mat_wood", 2), Cost("mat_rope", 2));
        }

        [Test]
        public void SingleTierStations_DoNotInventHigherTierCosts()
        {
            foreach (var id in new[] { "campfire", "stash", "noise_trap" })
            {
                var def = BuildCatalog.Get(id);
                for (var tier = def.MaxTier + 1; tier <= 4; tier++)
                {
                    Assert.That(def.CostByTier[tier].Length, Is.EqualTo(0), id + " tier " + tier);
                }
            }
        }
    }
}
