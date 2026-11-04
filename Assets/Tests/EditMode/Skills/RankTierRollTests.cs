// Scope: pins the §11d rank stat roll and UnitStats.ApplyRankTier against the band table.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core.Population;
using Zombera.Factions;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     RankTierRoll draws every in-band key independently inside a Banded cell, keeps other keys at 0,
    ///     leaves non-banded cells to the §9 roll, and ApplyRankTier overwrites only the in-band keys.
    /// </summary>
    [TestFixture]
    public sealed class RankTierRollTests
    {
        private const int WorldSeed = 12345;

        private static readonly FactionRank[] Ranks =
        {
            FactionRank.RankAndFile,
            FactionRank.Lieutenant,
            FactionRank.Vice,
            FactionRank.Leader
        };

        private static readonly int[] ExpectedKeys =
        {
            PersonStatKeys.Strength,
            PersonStatKeys.Constitution,
            PersonStatKeys.Agility,
            PersonStatKeys.Endurance,
            PersonStatKeys.Perception,
            PersonStatKeys.Melee,
            PersonStatKeys.Shooting,
            26, // Pistols
            27, // Rifles
            28, // Shotguns
            29, // Blades
            30, // Blunt
            PersonStatKeys.Vigilance,
            PersonStatKeys.Leadership
        };

        private readonly List<GameObject> _spawned = new();

        [SetUp]
        public void SetUp()
        {
            UnitStatCatalog.SetDefinitionsForTests(null);
        }

        [TearDown]
        public void TearDown()
        {
            UnitStatCatalog.SetDefinitionsForTests(null);
            for (var i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null)
                    UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        [Test]
        public void RollIsDeterministicAndWorldSeedDependent()
        {
            var first = RankTierRoll.Roll(7, WorldSeed, FactionTierIds.GovernmentArmy, FactionRank.Lieutenant);
            var second = RankTierRoll.Roll(7, WorldSeed, FactionTierIds.GovernmentArmy, FactionRank.Lieutenant);
            Assert.AreEqual(first, second, "same inputs must give the same block");

            var differs = false;
            for (var personId = 0; personId < 50; personId++)
            {
                var one = RankTierRoll.Roll(personId, 1, FactionTierIds.BanditThug, FactionRank.RankAndFile);
                var two = RankTierRoll.Roll(personId, 2, FactionTierIds.BanditThug, FactionRank.RankAndFile);
                if (one == two) continue;

                differs = true;
                break;
            }

            Assert.IsTrue(differs, "a different world seed must move at least one person's block");
        }

        [Test]
        public void EveryBandedCellFillsExactlyTheInBandKeys()
        {
            var bandedCells = 0;
            for (var t = 0; t < FactionTierIds.Count; t++)
            {
                var tierId = FactionTierIds.At(t);
                for (var r = 0; r < Ranks.Length; r++)
                {
                    var rank = Ranks[r];
                    if (!RankTierBands.TryGet(tierId, rank, out var min, out var max)) continue;

                    bandedCells++;
                    var cell = tierId + " " + rank;
                    for (var personId = 0; personId < 200; personId++)
                    {
                        var block = RankTierRoll.Roll(personId, WorldSeed, tierId, rank);
                        for (var key = 0; key < PersonStatKeys.SlotCount; key++)
                        {
                            var level = block[key];
                            if (IsInBand(key))
                            {
                                if (level < min || level > max)
                                    Assert.Fail($"{cell} person {personId} key {key}: {level} outside [{min}, {max}]");
                            }
                            else if (level != 0)
                            {
                                Assert.Fail($"{cell} person {personId} key {key}: {level} should be 0");
                            }
                        }
                    }
                }
            }

            Assert.Greater(bandedCells, 0, "the table must still have Banded cells");
        }

        [Test]
        public void BanditAmateurMeleeSpreadAndSpecOpsViceIsFlat()
        {
            var sawMin = false;
            var sawMax = false;
            for (var personId = 0; personId < 2000; personId++)
            {
                var block = RankTierRoll.Roll(
                    personId, WorldSeed, FactionTierIds.BanditAmateur, FactionRank.RankAndFile);
                var level = block[PersonStatKeys.Melee];
                if (level < 1 || level > 20) Assert.Fail($"person {personId}: Melee {level} outside [1, 20]");
                if (level == 1) sawMin = true;
                if (level == 20) sawMax = true;
            }

            Assert.IsTrue(sawMin, "Melee never reached the band minimum 1");
            Assert.IsTrue(sawMax, "Melee never reached the band maximum 20");

            for (var personId = 0; personId < 100; personId++)
            {
                var block = RankTierRoll.Roll(
                    personId, WorldSeed, FactionTierIds.GovernmentSpecOps, FactionRank.Vice);
                for (var i = 0; i < RankTierRoll.InBandKeyCount; i++)
                    Assert.AreEqual(100, block[RankTierRoll.InBandKey(i)], $"person {personId} index {i}");
            }
        }

        [TestCase(FactionTierIds.IronhavenResident, FactionRank.RankAndFile)]
        [TestCase(FactionTierIds.SurvivorGroup, FactionRank.RankAndFile)]
        [TestCase(FactionTierIds.BanditAmateur, FactionRank.Leader)]
        [TestCase("nope", FactionRank.RankAndFile)]
        [TestCase(null, FactionRank.RankAndFile)]
        public void NonBandedCellGivesDefault(string tierId, FactionRank rank)
        {
            Assert.AreEqual(default(PersonSkillBlock), RankTierRoll.Roll(7, WorldSeed, tierId, rank));
        }

        [Test]
        public void NegativePersonIdGivesDefaultAndZeroStrength()
        {
            Assert.AreEqual(default(PersonSkillBlock),
                RankTierRoll.Roll(-1, WorldSeed, FactionTierIds.GovernmentArmy, FactionRank.Leader));
            Assert.AreEqual(0,
                RankTierRoll.Strength(-1, WorldSeed, FactionTierIds.GovernmentArmy, FactionRank.Leader));
        }

        [Test]
        public void StrengthSumsTheBandOrThePersonRoll()
        {
            var band = RankTierRoll.Roll(42, WorldSeed, FactionTierIds.GovernmentArmy, FactionRank.Leader);
            Assert.AreEqual(SumInBand(band),
                RankTierRoll.Strength(42, WorldSeed, FactionTierIds.GovernmentArmy, FactionRank.Leader),
                "a Banded cell sums its band");

            for (var personId = 0; personId < 50; personId++)
            {
                var roll = PersonSkills.Roll(personId, WorldSeed);
                Assert.AreEqual(SumInBand(roll),
                    RankTierRoll.Strength(personId, WorldSeed, FactionTierIds.SurvivorGroup, FactionRank.RankAndFile),
                    $"person {personId}");
            }
        }

        [Test]
        public void MeleeOffsetIsIndependentOfTheBand()
        {
            for (var personId = 0; personId < 100; personId++)
            {
                var thug = RankTierRoll.Roll(
                    personId, WorldSeed, FactionTierIds.BanditThug, FactionRank.RankAndFile)[PersonStatKeys.Melee];
                var police = RankTierRoll.Roll(
                    personId, WorldSeed, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile)[PersonStatKeys.Melee];
                Assert.AreEqual(thug - 15, police - 30, $"person {personId}");
            }
        }

        [Test]
        public void InBandKeysAreTheFourteenExactKeysInOrder()
        {
            Assert.AreEqual(14, RankTierRoll.InBandKeyCount);
            Assert.AreEqual(ExpectedKeys.Length, RankTierRoll.InBandKeyCount);
            for (var i = 0; i < ExpectedKeys.Length; i++)
                Assert.AreEqual(ExpectedKeys[i], RankTierRoll.InBandKey(i), "index " + i);
        }

        [Test]
        public void ApplyRankTierOverwritesTheBandWithoutTheFiftyCap()
        {
            var stats = NewStats();
            var personRoll = PersonSkills.Roll(7, WorldSeed);
            stats.ApplyPersonBlock(personRoll);

            Assert.IsTrue(stats.ApplyRankTier(7, WorldSeed, FactionTierIds.GovernmentSpecOps, FactionRank.Vice));

            Assert.AreEqual(100, stats.GetStatLevel(UnitStatKey.Melee));
            Assert.AreEqual(100, stats.GetStatLevel(UnitStatKey.Shooting));
            Assert.AreEqual(100, stats.GetStatLevel(UnitStatKey.Strength));
            Assert.AreEqual(100, stats.GetStatLevel(UnitStatKey.Blades));
            Assert.AreEqual(100, stats.GetStatLevel(UnitStatKey.Leadership));
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Melee), 0.0001f);
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Blades), 0.0001f);
            Assert.AreEqual(personRoll[PersonStatKeys.Medical], stats.GetStatLevel(UnitStatKey.Medical),
                "a key outside the band keeps its §9 level");
        }

        [Test]
        public void ApplyRankTierLeavesAPersonRollCellAlone()
        {
            var stats = NewStats();
            stats.ApplyPersonBlock(PersonSkills.Roll(7, WorldSeed));
            var before = CaptureInBand(stats);

            Assert.IsFalse(
                stats.ApplyRankTier(7, WorldSeed, FactionTierIds.IronhavenResident, FactionRank.RankAndFile));

            for (var i = 0; i < before.Length; i++)
                Assert.AreEqual(before[i], stats.GetStatLevel((UnitStatKey)ExpectedKeys[i]), "key " + ExpectedKeys[i]);
        }

        [Test]
        public void ApplyRankTierNeverRaisesSkillLeveled()
        {
            var stats = NewStats();
            var raised = 0;
            stats.SkillLeveled += (key, previousLevel, newLevel) => raised++;

            stats.ApplyPersonBlock(PersonSkills.Roll(7, WorldSeed));
            Assert.IsTrue(stats.ApplyRankTier(7, WorldSeed, FactionTierIds.GovernmentSpecOps, FactionRank.Vice));

            Assert.AreEqual(0, raised);
        }

        private static bool IsInBand(int key)
        {
            for (var i = 0; i < ExpectedKeys.Length; i++)
                if (ExpectedKeys[i] == key)
                    return true;
            return false;
        }

        private static int SumInBand(PersonSkillBlock block)
        {
            var total = 0;
            for (var i = 0; i < ExpectedKeys.Length; i++) total += block[ExpectedKeys[i]];
            return total;
        }

        private static int[] CaptureInBand(UnitStats stats)
        {
            var levels = new int[ExpectedKeys.Length];
            for (var i = 0; i < levels.Length; i++)
                levels[i] = stats.GetStatLevel((UnitStatKey)ExpectedKeys[i]);
            return levels;
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("RankTierRollTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }
    }
}
