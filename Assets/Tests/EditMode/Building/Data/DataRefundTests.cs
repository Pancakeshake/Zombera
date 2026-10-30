// Refund and repair arithmetic: rounding per material and the 10% cancel boundary.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataRefundTests
    {
        private static ItemCost Cost(string itemId, int count) => new ItemCost(itemId, count);

        [Test]
        public void DeconstructWall_RefundsHalfRoundedDown_ExactToInt()
        {
            var refund = DeconstructRefund.Compute(BuildCatalog.Get("wall"), 1);

            DataTestAssert.Costs(
                new[] { Cost("mat_log", 2), Cost("mat_wood_plank", 3), Cost("mat_nails", 3) },
                refund);
        }

        [Test]
        public void DeconstructFoundationTierTwo_AndClaimFlag_AreExact()
        {
            DataTestAssert.Costs(
                new[] { Cost("mat_scrap_metal", 2), Cost("mat_wood_plank", 2) },
                DeconstructRefund.Compute(BuildCatalog.Get("foundation"), 2));

            DataTestAssert.Costs(
                new[] { Cost("mat_log", 1), Cost("mat_rope", 1) },
                DeconstructRefund.Compute(BuildCatalog.Get("claim_flag"), 1));
        }

        [Test]
        public void DeconstructWatchtowerTierOne_RefundsFourLines()
        {
            DataTestAssert.Costs(
                new[]
                {
                    Cost("mat_log", 6), Cost("mat_wood_plank", 6),
                    Cost("mat_nails", 6), Cost("mat_rope", 2)
                },
                DeconstructRefund.Compute(BuildCatalog.Get("watchtower"), 1));
        }

        [Test]
        public void Deconstruct_DropsMaterialsWhoseHalfIsBelowOne()
        {
            // window_wall T1: 4 glass -> 0, so the glass line disappears.
            DataTestAssert.Costs(
                new[] { Cost("mat_log", 1), Cost("mat_wood_plank", 2), Cost("mat_nails", 1) },
                DeconstructRefund.Compute(BuildCatalog.Get("window_wall"), 1));
        }

        [Test]
        public void Deconstruct_EmptyOrNullCost_IsEmpty()
        {
            Assert.That(DeconstructRefund.FromCost(null, 0.5f), Is.Empty);
            Assert.That(DeconstructRefund.FromCost(new ItemCost[0], 0.5f), Is.Empty);
            Assert.That(DeconstructRefund.FromCost(new[] { Cost("mat_log", 4) }, -1f), Is.Empty);
        }

        [Test]
        public void Cancel_BelowTenPercent_RefundsEverything()
        {
            var reserved = BuildCatalog.Get("wall").CostAt(1);

            DataTestAssert.Costs(reserved, CancelRefund.Compute(reserved, 0f));
            DataTestAssert.Costs(reserved, CancelRefund.Compute(reserved, 0.0999f));
        }

        [Test]
        public void Cancel_AtExactlyTenPercent_RefundsHalfRoundedDown()
        {
            var refund = CancelRefund.Compute(BuildCatalog.Get("wall").CostAt(1), CancelRefund.FullRefundProgressThreshold);

            DataTestAssert.Costs(
                new[] { Cost("mat_log", 2), Cost("mat_wood_plank", 3), Cost("mat_nails", 3) },
                refund);
        }

        [Test]
        public void Cancel_LateProgress_RefundsHalfRoundedDown()
        {
            var refund = CancelRefund.Compute(BuildCatalog.Get("watchtower").CostAt(1), 0.5f);

            DataTestAssert.Costs(
                new[]
                {
                    Cost("mat_log", 6), Cost("mat_wood_plank", 6),
                    Cost("mat_nails", 6), Cost("mat_rope", 2)
                },
                refund);
        }

        [Test]
        public void Cancel_NullOrEmptyReservation_IsEmpty()
        {
            Assert.That(CancelRefund.Compute(null, 0f), Is.Empty);
            Assert.That(CancelRefund.Compute(new ItemCost[0], 0f), Is.Empty);
        }

        [Test]
        public void Repair_WallHalfMissing_RoundsEachMaterialUp()
        {
            // wall T1 cost 4/6/6; missing 0.5 * 50% = 0.25 -> 1 / 1.5 / 1.5 -> 1 / 2 / 2.
            var bill = RepairCost.FromMissingFraction(BuildCatalog.Get("wall"), 1, 0.5f);

            DataTestAssert.Costs(
                new[] { Cost("mat_log", 1), Cost("mat_wood_plank", 2), Cost("mat_nails", 2) },
                bill);
        }

        [Test]
        public void Repair_FullyMissing_CostsHalfTheFullRow()
        {
            DataTestAssert.Costs(
                new[] { Cost("mat_log", 2), Cost("mat_wood_plank", 3), Cost("mat_nails", 3) },
                RepairCost.FromMissingFraction(BuildCatalog.Get("wall"), 1, 1f));
        }

        [Test]
        public void Repair_TinyDamage_StillCostsOneOfEachMaterial()
        {
            DataTestAssert.Costs(
                new[] { Cost("mat_log", 1), Cost("mat_wood_plank", 1), Cost("mat_nails", 1) },
                RepairCost.FromMissingFraction(BuildCatalog.Get("wall"), 1, 0.001f));
        }

        [Test]
        public void Repair_FullOrOverfullHp_IsFree()
        {
            var wall = BuildCatalog.Get("wall");

            Assert.That(RepairCost.FromHp(wall, 1, wall.MaxHpAt(1)), Is.Empty);
            Assert.That(RepairCost.FromHp(wall, 1, wall.MaxHpAt(1) + 100f), Is.Empty);
            Assert.That(RepairCost.FromMissingFraction(wall, 1, -0.5f), Is.Empty);
        }

        [Test]
        public void Repair_FromHp_UsesTheMissingFraction()
        {
            var wall = BuildCatalog.Get("wall");

            DataTestAssert.Costs(
                new[] { Cost("mat_log", 1), Cost("mat_wood_plank", 2), Cost("mat_nails", 2) },
                RepairCost.FromHp(wall, 1, 150f));
        }

        [Test]
        public void RepairMinutes_AreMissingFractionTimesHalfBuildMinutes()
        {
            var wall = BuildCatalog.Get("wall");

            DataTestAssert.Near(7.5f, RepairCost.Minutes(wall, 1, 0.5f));
            DataTestAssert.Near(7.5f, RepairCost.MinutesFromHp(wall, 1, 150f));
            DataTestAssert.Near(0f, RepairCost.Minutes(wall, 1, 0f));
            DataTestAssert.Near(30f, RepairCost.Minutes(BuildCatalog.Get("watchtower"), 1, 0.25f));
        }
    }
}
