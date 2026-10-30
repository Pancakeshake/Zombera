// BuildPieceDef tier guards and upgrade deltas, using a synthetic def so catalogue data is not involved.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataBuildPieceDefTests
    {
        private static BuildPieceDef MakeDef(int minTier, int maxTier)
        {
            var costs = new ItemCost[BuildPieceDef.TierSlots][];
            var minutes = new float[BuildPieceDef.TierSlots];
            var maxHp = new float[BuildPieceDef.TierSlots];
            var materials = new MaterialClass[BuildPieceDef.TierSlots];
            for (var tier = 1; tier < BuildPieceDef.TierSlots; tier++)
            {
                costs[tier] = Array.Empty<ItemCost>();
            }

            for (var tier = minTier; tier <= maxTier; tier++)
            {
                costs[tier] = new[] { new ItemCost(BuildItemIds.Log, tier) };
                minutes[tier] = tier * 10f;
                maxHp[tier] = tier * 100f;
                materials[tier] = BuildTierTable.MaterialClassForTier(tier);
            }

            return new BuildPieceDef(
                "test_piece",
                BuildCategory.Structure,
                minTier,
                maxTier,
                new Vec3(1f, 1f, 1f),
                SnapKind.Free15,
                Array.Empty<string>(),
                costs,
                minutes,
                maxHp,
                materials,
                1,
                null,
                null,
                0f,
                OccluderProfile.Blocking);
        }

        [Test]
        public void TryGetTier_SupportedTier_ReturnsThatRow()
        {
            var def = MakeDef(1, 4);

            Assert.That(def.TryGetTier(3, out var info), Is.True);
            Assert.That(info.Tier, Is.EqualTo(3));
            DataTestAssert.Near(300f, info.MaxHp);
            DataTestAssert.Near(30f, info.BuildMinutes);
            Assert.That(info.Cost[0].Count, Is.EqualTo(3));
            Assert.That(info.MaterialClass, Is.EqualTo(MaterialClass.SheetMetal));
        }

        [TestCase(0)]
        [TestCase(5)]
        [TestCase(-1)]
        public void TryGetTier_OutsideRange_ReturnsFalseAndDefault(int tier)
        {
            var def = MakeDef(1, 4);

            Assert.That(def.TryGetTier(tier, out var info), Is.False);
            Assert.That(info.Cost, Is.Null);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void TryGetTier_TierBelowMin_IsUnsupported(int tier)
        {
            var def = MakeDef(3, 4);

            Assert.That(def.TryGetTier(tier, out _), Is.False);
            Assert.That(def.TryGetTier(3, out _), Is.True);
        }

        [Test]
        public void MaxHpAt_UnsupportedTier_Throws()
        {
            var def = MakeDef(2, 3);

            Assert.Throws<ArgumentOutOfRangeException>(() => def.MaxHpAt(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => def.MaxHpAt(4));
        }

        [Test]
        public void UpgradeMinutes_IsTheDeltaBetweenTiers()
        {
            var def = MakeDef(1, 4);

            DataTestAssert.Near(10f, def.UpgradeMinutes(1, 2));
            DataTestAssert.Near(20f, def.UpgradeMinutes(2, 4));
        }

        [Test]
        public void UpgradeMinutes_BackwardsOrSameTier_Throws()
        {
            var def = MakeDef(1, 4);

            Assert.Throws<ArgumentOutOfRangeException>(() => def.UpgradeMinutes(2, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => def.UpgradeMinutes(3, 1));
        }

        [Test]
        public void TierArrays_AreIndexedOneToFour_WithAnEmptySlotZero()
        {
            var def = MakeDef(1, 4);

            Assert.That(def.CostByTier.Length, Is.EqualTo(5));
            Assert.That(def.CostByTier[0].Length, Is.EqualTo(0));
            Assert.That(def.BuildMinutesByTier.Length, Is.EqualTo(5));
            Assert.That(def.MaxHpByTier.Length, Is.EqualTo(5));
            Assert.That(def.MaterialClassByTier.Length, Is.EqualTo(5));
            Assert.That(def.TierCount, Is.EqualTo(4));
        }

        [Test]
        public void Constructor_RejectsInvalidTierRange()
        {
            var costs = new ItemCost[BuildPieceDef.TierSlots][];
            for (var tier = 0; tier < costs.Length; tier++)
            {
                costs[tier] = Array.Empty<ItemCost>();
            }

            costs[1] = new[] { new ItemCost(BuildItemIds.Log, 1) };
            var minutes = new float[BuildPieceDef.TierSlots];
            minutes[1] = 10f;
            var maxHp = new float[BuildPieceDef.TierSlots];
            maxHp[1] = 100f;
            var materials = new MaterialClass[BuildPieceDef.TierSlots];

            Assert.Throws<ArgumentOutOfRangeException>(() => new BuildPieceDef(
                "bad", BuildCategory.Structure, 2, 1, new Vec3(1f, 1f, 1f), SnapKind.Free15,
                Array.Empty<string>(), costs, minutes, maxHp, materials, 1, null, null, 0f, OccluderProfile.Blocking));
        }

        [Test]
        public void Constructor_RejectsCostOnUnavailableTier()
        {
            var costs = new ItemCost[BuildPieceDef.TierSlots][];
            for (var tier = 0; tier < costs.Length; tier++)
            {
                costs[tier] = Array.Empty<ItemCost>();
            }

            costs[1] = new[] { new ItemCost(BuildItemIds.Log, 1) };
            var minutes = new float[BuildPieceDef.TierSlots];
            minutes[2] = 10f;
            var maxHp = new float[BuildPieceDef.TierSlots];
            maxHp[2] = 100f;

            Assert.Throws<ArgumentException>(() => new BuildPieceDef(
                "bad", BuildCategory.Structure, 2, 2, new Vec3(1f, 1f, 1f), SnapKind.Free15,
                Array.Empty<string>(), costs, minutes, maxHp, new MaterialClass[BuildPieceDef.TierSlots],
                1, null, null, 0f, OccluderProfile.Blocking));
        }

        [Test]
        public void Constructor_RejectsNullIdAndWrongArrayLength()
        {
            var good = MakeDef(1, 1);

            Assert.Throws<ArgumentException>(() => new BuildPieceDef(
                null, BuildCategory.Structure, 1, 1, new Vec3(1f, 1f, 1f), SnapKind.Free15,
                Array.Empty<string>(), good.CostByTier, good.BuildMinutesByTier, good.MaxHpByTier,
                good.MaterialClassByTier, 1, null, null, 0f, OccluderProfile.Blocking));

            Assert.Throws<ArgumentException>(() => new BuildPieceDef(
                "bad", BuildCategory.Structure, 1, 1, new Vec3(1f, 1f, 1f), SnapKind.Free15,
                Array.Empty<string>(), new ItemCost[4][], new float[4], new float[4],
                new MaterialClass[4], 1, null, null, 0f, OccluderProfile.Blocking));
        }

        [Test]
        public void Constructor_RejectsZeroWorkersAndNegativeNoise()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                var def = MakeDef(1, 1);
                new BuildPieceDef(
                    "bad", BuildCategory.Structure, 1, 1, def.FootprintMeters, def.SnapKind,
                    def.Sockets, def.CostByTier, def.BuildMinutesByTier, def.MaxHpByTier,
                    def.MaterialClassByTier, 0, null, null, 0f, def.Occluder);
            });

            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                var def = MakeDef(1, 1);
                new BuildPieceDef(
                    "bad", BuildCategory.Structure, 1, 1, def.FootprintMeters, def.SnapKind,
                    def.Sockets, def.CostByTier, def.BuildMinutesByTier, def.MaxHpByTier,
                    def.MaterialClassByTier, 1, null, null, -1f, def.Occluder);
            });
        }

        [Test]
        public void Constructor_CopiesSocketsAndCostRows()
        {
            var sockets = new[] { BuildSocketIds.Left };
            var costs = BuildCosts();
            var def = new BuildPieceDef(
                "copied", BuildCategory.Structure, 1, 1, new Vec3(1f, 1f, 1f), SnapKind.Socket,
                sockets, costs, BuildMinutes(), BuildHp(), BuildMaterials(), 1, null, null, 0f,
                OccluderProfile.Blocking);
            sockets[0] = "mutated";
            costs[1][0] = new ItemCost("mutated", 99);

            Assert.That(def.Sockets[0], Is.EqualTo(BuildSocketIds.Left));
            Assert.That(def.CostByTier[1][0].ItemId, Is.EqualTo(BuildItemIds.Log));
        }

        private static ItemCost[][] BuildCosts()
        {
            var costs = new ItemCost[BuildPieceDef.TierSlots][];
            for (var tier = 0; tier < costs.Length; tier++)
            {
                costs[tier] = Array.Empty<ItemCost>();
            }

            costs[1] = new[] { new ItemCost(BuildItemIds.Log, 1) };
            return costs;
        }

        private static float[] BuildMinutes()
        {
            var values = new float[BuildPieceDef.TierSlots];
            values[1] = 10f;
            return values;
        }

        private static float[] BuildHp()
        {
            var values = new float[BuildPieceDef.TierSlots];
            values[1] = 100f;
            return values;
        }

        private static MaterialClass[] BuildMaterials()
        {
            var values = new MaterialClass[BuildPieceDef.TierSlots];
            values[1] = MaterialClass.Wood;
            return values;
        }
    }
}
