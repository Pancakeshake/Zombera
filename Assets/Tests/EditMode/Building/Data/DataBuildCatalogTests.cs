// Catalogue shape: ids, categories, lookup, footprints and metadata from PLAN §4.1/§4.3.
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataBuildCatalogTests
    {
        private static readonly string[] ExpectedIds =
        {
            "claim_flag", "foundation", "floor", "wall", "half_wall", "doorway", "window_wall",
            "gate_small", "gate_large", "stairs", "roof_panel", "watchtower", "barricade_planks",
            "barricade_sandbag", "spike_trap", "barbed_wire", "noise_trap", "wall_plate",
            "window_boards", "door_barricade", "campfire", "fireplace", "workbench", "forge", "sewing_table",
            "chem_bench", "sawhorse", "ammo_press", "cooking_stove", "storage_crate", "storage_shelf",
            "locker", "stash", "farm_plot", "rain_barrel", "rain_tank", "generator"
        };

        [Test]
        public void Count_IsTheThirtySevenPlannedPieces()
        {
            Assert.That(BuildCatalog.Count, Is.EqualTo(37));
            Assert.That(BuildCatalog.All.Count, Is.EqualTo(37));
            Assert.That(BuildCatalog.AllIds.Count, Is.EqualTo(37));
        }

        [Test]
        public void AllIds_MatchThePlannedSetExactlyAndAreUnique()
        {
            var seen = new HashSet<string>();
            foreach (var id in BuildCatalog.AllIds)
            {
                Assert.That(seen.Add(id), Is.True, "duplicate id " + id);
            }

            var expected = new HashSet<string>(ExpectedIds);
            Assert.That(seen.SetEquals(expected), Is.True);
        }

        [Test]
        public void EveryId_IsLowerSnakeCaseAndResolvesByStringAndIndex()
        {
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                Assert.That(Regex.IsMatch(def.Id, "^[a-z][a-z0-9_]*$"), Is.True, "bad id " + def.Id);
                Assert.That(BuildCatalog.Get(def.Id), Is.SameAs(def));
                Assert.That(BuildCatalog.TryGet(def.Id, out var found), Is.True);
                Assert.That(found, Is.SameAs(def));
                Assert.That(BuildCatalog.AllIds[i], Is.EqualTo(def.Id));
            }
        }

        [Test]
        public void TryGet_UnknownOrNull_IsFalse_AndIndexerThrows()
        {
            Assert.That(BuildCatalog.TryGet("nope", out _), Is.False);
            Assert.That(BuildCatalog.TryGet(null, out _), Is.False);
            Assert.Throws<KeyNotFoundException>(() => _ = BuildCatalog.Get("nope"));
        }

        [Test]
        public void InstanceIndexers_ResolveByIdAndOrdinal()
        {
            Assert.That(BuildCatalog.Default, Is.SameAs(BuildCatalog.Instance));
            Assert.That(BuildCatalog.Instance["wall"], Is.SameAs(BuildCatalog.Get("wall")));
            Assert.That(BuildCatalog.Instance[0], Is.SameAs(BuildCatalog.All[0]));
            Assert.That(BuildCatalog.Get(0), Is.SameAs(BuildCatalog.All[0]));
            Assert.Throws<KeyNotFoundException>(() => _ = BuildCatalog.Instance["nope"]);
        }

        [Test]
        public void CategoryCounts_MatchThePlannedRows()
        {
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Structure).Count, Is.EqualTo(11));
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Barricade).Count, Is.EqualTo(2));
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Trap).Count, Is.EqualTo(3));
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Fortify).Count, Is.EqualTo(3));
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Station).Count, Is.EqualTo(10));
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Storage).Count, Is.EqualTo(6));
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Claim).Count, Is.EqualTo(1));
            Assert.That(BuildCatalog.GetByCategory(BuildCategory.Farm).Count, Is.EqualTo(1));

            var total = 0;
            for (var category = BuildCategory.Structure; category <= BuildCategory.Farm; category++)
            {
                total += BuildCatalog.GetByCategory(category).Count;
            }

            Assert.That(total, Is.EqualTo(BuildCatalog.Count));
        }

        [TestCase("wall", 3f, 0.25f)]
        [TestCase("gate_small", 3f, 0.25f)]
        [TestCase("window_boards", 1.2f, 0.1f)]
        [TestCase("watchtower", 3f, 3f)]
        [TestCase("stash", 1f, 1f)]
        [TestCase("ammo_press", 1.6f, 1f)]
        [TestCase("campfire", 0.8f, 0.8f)]
        public void FootprintXZ_MatchesTheTable(string id, float x, float z)
        {
            var def = BuildCatalog.Get(id);

            DataTestAssert.Near(x, def.FootprintMeters.X);
            DataTestAssert.Near(z, def.FootprintMeters.Z);
            Assert.That(def.FootprintMeters.Y, Is.GreaterThan(0f));
        }

        [TestCase("foundation", 1, 4)]
        [TestCase("floor", 1, 3)]
        [TestCase("barbed_wire", 2, 3)]
        [TestCase("noise_trap", 2, 2)]
        [TestCase("locker", 2, 3)]
        [TestCase("wall_plate", 2, 4)]
        [TestCase("claim_flag", 1, 1)]
        [TestCase("workbench", 1, 3)]
        public void TierRange_MatchesTheTable(string id, int minTier, int maxTier)
        {
            Assert.That(BuildCatalog.Get(id).MinTier, Is.EqualTo(minTier));
            Assert.That(BuildCatalog.Get(id).MaxTier, Is.EqualTo(maxTier));
        }

        [TestCase("wall", SnapKind.Socket)]
        [TestCase("gate_large", SnapKind.Grid3m)]
        [TestCase("barricade_planks", SnapKind.Free15)]
        [TestCase("wall_plate", SnapKind.HouseFace)]
        [TestCase("window_boards", SnapKind.HouseOpening)]
        [TestCase("door_barricade", SnapKind.HouseOpening)]
        [TestCase("claim_flag", SnapKind.Free15)]
        public void SnapKind_MatchesTheTable(string id, SnapKind expected)
        {
            Assert.That(BuildCatalog.Get(id).SnapKind, Is.EqualTo(expected));
        }

        [TestCase("wall", 2)]
        [TestCase("watchtower", 4)]
        [TestCase("barricade_planks", 1)]
        [TestCase("workbench", 1)]
        [TestCase("foundation", 2)]
        public void MaxWorkers_MatchesTheTable(string id, int expected)
        {
            Assert.That(BuildCatalog.Get(id).MaxWorkers, Is.EqualTo(expected));
        }

        [TestCase("floor", 10f)]
        [TestCase("wall", 15f)]
        [TestCase("watchtower", 15f)]
        [TestCase("workbench", 15f)]
        [TestCase("campfire", 10f)]
        [TestCase("foundation", 15f)]
        public void NoiseRadius_MatchesTheTable(string id, float expected)
        {
            DataTestAssert.Near(expected, BuildCatalog.Get(id).NoiseRadiusMeters);
        }

        [Test]
        public void SocketPieces_CarrySockets_AndOtherPiecesDoNot()
        {
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                if (def.SnapKind == SnapKind.Socket)
                {
                    Assert.That(def.Sockets.Length, Is.GreaterThan(0), def.Id + " needs socket ids");
                }
                else
                {
                    Assert.That(def.Sockets.Length, Is.EqualTo(0), def.Id + " should not claim sockets");
                }
            }
        }

        [Test]
        public void StationIds_AreExactlyCraftingsEight()
        {
            var expected = new HashSet<string>
            {
                "workbench", "campfire", "cooking_stove", "forge",
                "sewing_table", "chem_bench", "sawhorse", "ammo_press"
            };
            var actual = new HashSet<string>();
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                if (def.StationTypeId == null)
                {
                    // B3's `generator` is a Station row deliberately WITHOUT a station type (approved
                    // farming/generator rows): it places and builds but registers with Crafting as nothing.
                    Assert.That(
                        def.Id == "generator" || def.Category != BuildCategory.Station,
                        Is.True,
                        def.Id + " is a station without a type id");
                    continue;
                }

                Assert.That(BuildItemIds.IsCraftingStation(def.StationTypeId), Is.True, def.Id);
                actual.Add(def.StationTypeId);
                Assert.That(BuildCatalog.TryGetByStationType(def.StationTypeId, out _), Is.True);
            }

            Assert.That(actual.SetEquals(expected), Is.True);
            Assert.That(actual.Count, Is.EqualTo(8), "eight distinct station types");
            Assert.That(BuildCatalog.TryGetByStationType("campfire", out var primary), Is.True);
            Assert.That(primary, Is.SameAs(BuildCatalog.Get("campfire")), "campfire must stay the primary piece");
        }

        [Test]
        public void ContainerIds_AreTheFourPendingStorageTypes()
        {
            var expected = new HashSet<string> { "crate_small", "shelf_wide", "locker_tall", "stash_hidden" };
            var actual = new HashSet<string>();
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                if (def.ContainerTypeId == null)
                {
                    // The B3 rain barrels/tank are Storage rows deliberately WITHOUT a container: they hold
                    // water for farming later, not Inventory stacks. ConstructionWorkHost skips container
                    // creation for them, and the placement validator never reads ContainerTypeId.
                    Assert.That(
                        def.Id == "rain_barrel" || def.Id == "rain_tank" ||
                        def.Category != BuildCategory.Storage,
                        Is.True,
                        def.Id + " is storage without a container type");
                    continue;
                }

                Assert.That(BuildItemIds.IsContainerType(def.ContainerTypeId), Is.True, def.Id);
                Assert.That(actual.Add(def.ContainerTypeId), Is.True);
                Assert.That(BuildCatalog.TryGetByContainerType(def.ContainerTypeId, out var indexed), Is.True);
                Assert.That(indexed, Is.SameAs(def));
            }

            Assert.That(actual.SetEquals(expected), Is.True);
            Assert.That(BuildCatalog.TryGetByContainerType("nope", out _), Is.False);
            Assert.That(BuildCatalog.TryGetByStationType("nope", out _), Is.False);
        }
    }
}
