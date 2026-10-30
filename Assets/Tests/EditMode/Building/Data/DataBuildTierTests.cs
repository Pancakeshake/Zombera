// BuildTierTable: HP multipliers, monotonic tier HP, per-tier minutes and upgrade deltas.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataBuildTierTests
    {
        [TestCase(1, 1.0f)]
        [TestCase(2, 2.2f)]
        [TestCase(3, 3.4f)]
        [TestCase(4, 4.5f)]
        public void HpMultiplier_IsThePlanValue(int tier, float expected)
        {
            DataTestAssert.Near(expected, BuildTierTable.HpMultiplier(tier));
        }

        [TestCase(0)]
        [TestCase(5)]
        [TestCase(-1)]
        public void HpMultiplier_OutsideOneToFour_Throws(int tier)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BuildTierTable.HpMultiplier(tier));
        }

        [Test]
        public void TierHp_IsStrictlyMonotonicForEveryPiece()
        {
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                var previous = 0f;
                for (var tier = def.MinTier; tier <= def.MaxTier; tier++)
                {
                    var hp = def.MaxHpAt(tier);
                    Assert.That(hp, Is.GreaterThan(previous), def.Id + " tier " + tier + " HP");
                    previous = hp;
                }

                for (var tier = def.MaxTier + 1; tier <= 4; tier++)
                {
                    Assert.That(def.MaxHpByTier[tier], Is.EqualTo(0f), def.Id + " unused tier " + tier);
                }
            }
        }

        [TestCase("wall", 1, 300f)]
        [TestCase("wall", 4, 1350f)]
        [TestCase("foundation", 2, 880f)]
        [TestCase("watchtower", 4, 2700f)]
        [TestCase("floor", 2, 480f)]
        [TestCase("barbed_wire", 2, 90f)]
        [TestCase("barbed_wire", 3, 200f)]
        [TestCase("locker", 2, 160f)]
        [TestCase("locker", 3, 350f)]
        [TestCase("wall_plate", 4, 560f)]
        public void MaxHp_MatchesTheTable(string id, int tier, float expected)
        {
            DataTestAssert.Near(expected, BuildCatalog.Get(id).MaxHpAt(tier));
            DataTestAssert.Near(expected, BuildTierTable.MaxHp(BuildCatalog.Get(id), tier));
        }

        [Test]
        public void WallMinutes_ScaleWithTierHp_AndUpgradeIsTheDelta()
        {
            var wall = BuildCatalog.Get("wall");

            DataTestAssert.Near(30f, wall.BuildMinutesAt(1));
            DataTestAssert.Near(66f, wall.BuildMinutesAt(2));
            DataTestAssert.Near(102f, wall.BuildMinutesAt(3));
            DataTestAssert.Near(135f, wall.BuildMinutesAt(4));
            DataTestAssert.Near(36f, wall.UpgradeMinutes(1, 2));
            DataTestAssert.Near(36f, BuildCatalog.UpgradeMinutes("wall", 2, 3));
            DataTestAssert.Near(33f, BuildTierTable.UpgradeMinutes(wall, 3, 4));
        }

        [Test]
        public void FoundationAndWorkbench_UpgradeDeltas_AreExact()
        {
            DataTestAssert.Near(54f, BuildCatalog.UpgradeMinutes("foundation", 1, 2));
            DataTestAssert.Near(47.5f, BuildCatalog.UpgradeMinutes("workbench", 1, 2));
        }

        [Test]
        public void MinTierAboveOne_KeepsTheTableValueAtItsLowestTier()
        {
            var barbedWire = BuildCatalog.Get("barbed_wire");

            DataTestAssert.Near(12f, barbedWire.BuildMinutesAt(2), "catalogue buildMin is the lowest-tier value");
            DataTestAssert.Near(12f * (200f / 90f), barbedWire.BuildMinutesAt(3));
            DataTestAssert.Near(12f * (200f / 90f) - 12f, barbedWire.UpgradeMinutes(2, 3));
        }

        [Test]
        public void UpgradeCost_IsTheFullTargetTierRow()
        {
            var wall = BuildCatalog.Get("wall");
            var upgradeToTier3 = BuildCatalog.UpgradeCost("wall", 3);

            Assert.That(upgradeToTier3.Length, Is.EqualTo(wall.CostAt(3).Length));
            DataTestAssert.Costs(wall.CostAt(3), upgradeToTier3);
            Assert.That(BuildTierTable.UpgradeCost(wall, 2), Is.SameAs(wall.CostAt(2)));
        }

        [Test]
        public void DeconstructMinutes_IsHalfTheCurrentTierBuildMinutes()
        {
            DataTestAssert.Near(15f, BuildTierTable.DeconstructMinutes(BuildCatalog.Get("wall"), 1));
            DataTestAssert.Near(120f, BuildTierTable.DeconstructMinutes(BuildCatalog.Get("watchtower"), 1));
        }

        [Test]
        public void MaterialClass_FollowsTheTier()
        {
            Assert.That(BuildTierTable.MaterialClassForTier(1), Is.EqualTo(MaterialClass.Wood));
            Assert.That(BuildTierTable.MaterialClassForTier(2), Is.EqualTo(MaterialClass.ScrapMetal));
            Assert.That(BuildTierTable.MaterialClassForTier(3), Is.EqualTo(MaterialClass.SheetMetal));
            Assert.That(BuildTierTable.MaterialClassForTier(4), Is.EqualTo(MaterialClass.ConcreteBrick));

            var wall = BuildCatalog.Get("wall");
            Assert.That(wall.MaterialClassAt(1), Is.EqualTo(MaterialClass.Wood));
            Assert.That(wall.MaterialClassAt(4), Is.EqualTo(MaterialClass.ConcreteBrick));
            Assert.Throws<ArgumentOutOfRangeException>(() => wall.MaterialClassAt(0));
        }

        [Test]
        public void BuildMinutesForTier_GuardsDegenerateBases()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BuildTierTable.BuildMinutesForTier(0f, 300f, 660f));
            Assert.Throws<ArgumentOutOfRangeException>(() => BuildTierTable.BuildMinutesForTier(30f, 0f, 660f));
            DataTestAssert.Near(66f, BuildTierTable.BuildMinutesForTier(30f, 300f, 660f));
        }
    }
}
