#region

using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.AI;

#endregion

namespace Zombera.OfflineTests
{
    /// <summary>
    ///     Offline tests for the pure player-outfit pick. No scene, no asset database and no Unity editor: pool
    ///     rows are built by hand and every random input is the seed.
    /// </summary>
    [TestFixture]
    public sealed class PlayerOutfitPickerTests
    {
        private static PlayerOutfitPoolEntry Entry(string recipeName, string slot, params string[] races)
        {
            return new PlayerOutfitPoolEntry
            {
                recipeName = recipeName,
                wardrobeSlot = slot,
                races = races,
                hidesTorso = false
            };
        }

        private static List<PlayerOutfitPoolEntry> FullPool()
        {
            return new List<PlayerOutfitPoolEntry>
            {
                Entry("White_Shirt_M_Recipe", "Chest", "HumanMale"),
                Entry("Camo_Pants_M_Recipe", "Legs", "HumanMale"),
                Entry("Camo_Boots_M_Recipe", "Feet", "HumanMale"),
                Entry("Backpack_M_Recipe", "Cape", "HumanMale"),
                Entry("Backpack_Straps_M_Recipe", "Shoulders", "HumanMale")
            };
        }

        private static List<PlayerOutfitPoolEntry> ShippedPool()
        {
            return new List<PlayerOutfitPoolEntry>
            {
                Entry("Backpack_M_Recipe", "Cape", "HumanMale"),
                Entry("Backpack_F_Recipe", "Cape", "HumanFemale"),
                Entry("Backpack_Straps_M_Recipe", "Shoulders", "HumanMale"),
                Entry("Backpack_Straps_F_Recipe", "Shoulders", "HumanFemale"),
                Entry("Camo_Boots_M_Recipe", "Feet", "HumanMale"),
                Entry("Camo_Boots_F_Recipe", "Feet", "HumanFemale"),
                Entry("Camo_Hat_M_Recipe", "Helmet", "HumanMale"),
                Entry("Camo_Hat_F_Recipe", "Helmet", "HumanFemale"),
                Entry("Camo_Pants_M_Recipe", "Legs", "HumanMale"),
                Entry("Camo_Pants_F_Recipe", "Legs", "HumanFemale"),
                Entry("Police_Hat_M_Recipe", "Helmet", "HumanMale"),
                Entry("Police_Hat_F_Recipe", "Helmet", "HumanFemale"),
                Entry("White_Shirt_M_Recipe", "Chest", "HumanMale"),
                Entry("White_Shirt_F_Recipe", "Chest", "HumanFemale"),
                Entry("Police_Shirt_F_Recipe", "Chest", "HumanFemale"),
                Entry("Swat_Vest_M_Recipe", "Chest", "HumanMale"),
                Entry("Hazmat_Suit_F_Recipe", "Chest", "HumanFemale"),
                Entry("Military_Helmet_M_Recipe", "Helmet", "HumanMale")
            };
        }

        private static string FindBackPick(List<PlayerOutfitPoolEntry> picks)
        {
            for (var i = 0; i < picks.Count; i++)
            {
                var slot = picks[i].wardrobeSlot;
                if (slot == "Cape" || slot == "Shoulders" || slot == "Back") return picks[i].recipeName;
            }

            return null;
        }

        private static List<string> Names(List<PlayerOutfitPoolEntry> picks)
        {
            var names = new List<string>(picks.Count);
            for (var i = 0; i < picks.Count; i++) names.Add(picks[i].recipeName);
            return names;
        }

        [Test]
        public void Pick_IsDeterministicForTheSameSeed()
        {
            var pool = FullPool();
            var first = new List<PlayerOutfitPoolEntry>();
            var second = new List<PlayerOutfitPoolEntry>();

            for (var seed = 0; seed < 50; seed++)
            {
                PlayerOutfitPicker.Pick(pool, "HumanMale", seed, first);
                PlayerOutfitPicker.Pick(pool, "HumanMale", seed, second);

                Assert.That(Names(second), Is.EqualTo(Names(first)), "seed " + seed);
            }
        }

        [Test]
        public void Pick_NeverPicksTwoItemsForOneSlot()
        {
            var pool = FullPool();
            var picks = new List<PlayerOutfitPoolEntry>();

            for (var seed = 0; seed < 500; seed++)
            {
                PlayerOutfitPicker.Pick(pool, "HumanMale", seed, picks);
                var slots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < picks.Count; i++)
                    Assert.That(slots.Add(picks[i].wardrobeSlot), Is.True, "duplicate slot at seed " + seed);
            }
        }

        [Test]
        public void Pick_AlwaysFillsChestLegsAndFeet()
        {
            var picks = new List<PlayerOutfitPoolEntry>();

            for (var seed = 0; seed < 200; seed++)
            {
                PlayerOutfitPicker.Pick(FullPool(), "HumanMale", seed, picks);
                var slots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < picks.Count; i++) slots.Add(picks[i].wardrobeSlot);

                Assert.That(slots.Contains("Chest"), Is.True);
                Assert.That(slots.Contains("Legs"), Is.True);
                Assert.That(slots.Contains("Feet"), Is.True);
            }
        }

        [Test]
        public void Pick_NeverWearsBackpackAndStrapsTogether()
        {
            var pool = FullPool();
            var picks = new List<PlayerOutfitPoolEntry>();

            for (var seed = 0; seed < 1000; seed++)
            {
                PlayerOutfitPicker.Pick(pool, "HumanMale", seed, picks);

                var backpack = false;
                var straps = false;
                for (var i = 0; i < picks.Count; i++)
                {
                    if (picks[i].recipeName.StartsWith("Backpack_Straps", StringComparison.Ordinal)) straps = true;
                    else if (picks[i].recipeName.StartsWith("Backpack", StringComparison.Ordinal)) backpack = true;
                }

                Assert.That(backpack && straps, Is.False, "backpack and straps both picked at seed " + seed);
            }
        }

        [Test]
        public void Pick_FiltersByRaceAndHonoursOccupiedSlots()
        {
            var pool = new List<PlayerOutfitPoolEntry>
            {
                Entry("White_Shirt_F_Recipe", "Chest", "HumanFemale"),
                Entry("Camo_Pants_F_Recipe", "Legs", "HumanFemale")
            };
            var picks = new List<PlayerOutfitPoolEntry>();

            Assert.That(PlayerOutfitPicker.Pick(pool, "HumanMale", 1, picks), Is.Zero);

            var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Chest" };
            Assert.That(PlayerOutfitPicker.Pick(pool, "HumanFemale", 1, picks, occupied), Is.EqualTo(1));
            Assert.That(picks[0].wardrobeSlot, Is.EqualTo("Legs"));
        }

        [Test]
        public void Pick_EmptyPoolReturnsNothing()
        {
            var picks = new List<PlayerOutfitPoolEntry> { Entry("stale", "Chest") };

            Assert.That(PlayerOutfitPicker.Pick(null, "HumanMale", 7, picks), Is.Zero);
            Assert.That(picks, Is.Empty);

            Assert.That(PlayerOutfitPicker.Pick(new List<PlayerOutfitPoolEntry>(), "HumanMale", 7, picks), Is.Zero);
            Assert.That(picks, Is.Empty);
        }

        [Test]
        public void Pick_AcrossThousandSeedsEveryEligibleItemIsChosen()
        {
            var pool = FullPool();
            var picks = new List<PlayerOutfitPoolEntry>();
            var chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var seed = 0; seed < 1000; seed++)
            {
                PlayerOutfitPicker.Pick(pool, "HumanMale", seed, picks);
                for (var i = 0; i < picks.Count; i++) chosen.Add(picks[i].recipeName);
            }

            for (var i = 0; i < pool.Count; i++)
                Assert.That(chosen.Contains(pool[i].recipeName), Is.True, pool[i].recipeName + " was never chosen");
        }

        [Test]
        public void Pick_ShippedPoolNeverPicksSpecialGear()
        {
            var races = new[] { "HumanMale", "HumanFemale" };
            var picks = new List<PlayerOutfitPoolEntry>();

            for (var race = 0; race < races.Length; race++)
            for (var seed = 0; seed < 2000; seed++)
            {
                PlayerOutfitPicker.Pick(ShippedPool(), races[race], seed, picks);
                for (var i = 0; i < picks.Count; i++)
                {
                    var name = picks[i].recipeName;
                    Assert.That(name.StartsWith("Police", StringComparison.Ordinal), Is.False, name + " at seed " + seed);
                    Assert.That(name.StartsWith("Swat", StringComparison.Ordinal), Is.False, name + " at seed " + seed);
                    Assert.That(name.StartsWith("Hazmat", StringComparison.Ordinal), Is.False, name + " at seed " + seed);
                    Assert.That(name.StartsWith("Military", StringComparison.Ordinal), Is.False, name + " at seed " + seed);
                    Assert.That(name.StartsWith("Camo_Hat", StringComparison.Ordinal), Is.False, name + " at seed " + seed);
                }
            }
        }

        [Test]
        public void Pick_ShippedPoolAlwaysFillsChestLegsAndFeet()
        {
            var races = new[] { "HumanMale", "HumanFemale" };
            var picks = new List<PlayerOutfitPoolEntry>();

            for (var race = 0; race < races.Length; race++)
            for (var seed = 0; seed < 2000; seed++)
            {
                PlayerOutfitPicker.Pick(ShippedPool(), races[race], seed, picks);
                var chest = 0;
                var legs = 0;
                var feet = 0;

                for (var i = 0; i < picks.Count; i++)
                {
                    if (picks[i].wardrobeSlot == "Chest") chest++;
                    else if (picks[i].wardrobeSlot == "Legs") legs++;
                    else if (picks[i].wardrobeSlot == "Feet") feet++;

                    Assert.That(Array.IndexOf(picks[i].races, races[race]), Is.GreaterThanOrEqualTo(0),
                        picks[i].recipeName + " is not " + races[race]);
                }

                Assert.That(chest, Is.EqualTo(1), "chest at " + races[race] + " seed " + seed);
                Assert.That(legs, Is.EqualTo(1), "legs at " + races[race] + " seed " + seed);
                Assert.That(feet, Is.EqualTo(1), "feet at " + races[race] + " seed " + seed);
            }
        }

        [Test]
        public void Pick_DifferentSeedsGiveDifferentOutfits()
        {
            var races = new[] { "HumanMale", "HumanFemale" };

            for (var race = 0; race < races.Length; race++)
            {
                var sawNothing = false;
                var sawBackpack = false;
                var sawStraps = false;

                for (var seed = 0; seed < 2000; seed++)
                {
                    var picks = new List<PlayerOutfitPoolEntry>();
                    PlayerOutfitPicker.Pick(ShippedPool(), races[race], seed, picks);
                    var back = FindBackPick(picks);

                    if (back == null) sawNothing = true;
                    else if (back.StartsWith("Backpack_Straps", StringComparison.Ordinal)) sawStraps = true;
                    else sawBackpack = true;
                }

                Assert.That(sawNothing, Is.True, races[race] + " never omitted the back item");
                Assert.That(sawBackpack, Is.True, races[race] + " never picked the backpack");
                Assert.That(sawStraps, Is.True, races[race] + " never picked the straps");
            }
        }
    }
}
