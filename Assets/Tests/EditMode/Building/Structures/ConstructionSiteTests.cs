// ConstructionSite and job-rule tests (PLAN §4.5, §6.1-§6.3).
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class ConstructionSiteTests
    {
        private sealed class RecordingPort : IConstructionMaterialPort
        {
            public int Calls;
            public ItemCost[] LastCost;
            public bool Accept = true;

            public bool TryConsume(ItemCost[] cost)
            {
                Calls++;
                LastCost = cost;
                return Accept;
            }
        }

        [Test]
        public void GhostReservesNothingAndConsumesNothing()
        {
            var port = new RecordingPort();
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, port);

            Assert.That(site.State, Is.EqualTo(StructureState.Ghost));
            Assert.That(site.Progress, Is.EqualTo(0f));
            Assert.That(site.Consumed, Is.False);
            Assert.That(site.ReservedMaterials.Length, Is.EqualTo(0));
            Assert.That(port.Calls, Is.EqualTo(0));
        }

        [Test]
        public void GhostToSiteReservesCostButDoesNotConsume()
        {
            var wall = BuildCatalog.Get("wall");
            var port = new RecordingPort();
            var site = new ConstructionSite(new StructureId(1L), wall, 1, port);

            Assert.That(site.TryBeginSite(), Is.True);

            Assert.That(site.State, Is.EqualTo(StructureState.Site));
            Assert.That(site.Consumed, Is.False);
            Assert.That(port.Calls, Is.EqualTo(0));
            DataTestAssert.Costs(wall.CostAt(1), site.ReservedMaterials);
        }

        [Test]
        public void FirstWorkTickConsumesTheReservedCostExactlyOnce()
        {
            var port = new RecordingPort();
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, port);
            site.TryBeginSite();

            Assert.That(site.AddWork(5f, 30f), Is.EqualTo(WorkTickResult.Progressed));
            Assert.That(site.State, Is.EqualTo(StructureState.Building));
            Assert.That(site.Consumed, Is.True);
            Assert.That(port.Calls, Is.EqualTo(1));

            site.AddWork(5f, 30f);
            site.AddWork(5f, 30f);
            Assert.That(port.Calls, Is.EqualTo(1));
        }

        [Test]
        public void RefusedConsumeKeepsTheJobAtSiteWithNoProgress()
        {
            var port = new RecordingPort { Accept = false };
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, port);
            site.TryBeginSite();

            Assert.That(site.AddWork(10f, 30f), Is.EqualTo(WorkTickResult.Blocked));
            Assert.That(site.State, Is.EqualTo(StructureState.Site));
            Assert.That(site.Consumed, Is.False);
            Assert.That(site.Progress, Is.EqualTo(0f));
            Assert.That(port.Calls, Is.EqualTo(1));

            port.Accept = true;
            Assert.That(site.AddWork(10f, 30f), Is.EqualTo(WorkTickResult.Progressed));
            Assert.That(port.Calls, Is.EqualTo(2));
            Assert.That(site.Progress, Is.EqualTo(1f / 3f).Within(1e-5f));
        }

        [Test]
        public void AddWorkClampsProgressAtOneAndCompletes()
        {
            var port = new RecordingPort();
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, port);
            site.TryBeginSite();

            Assert.That(site.AddWork(15f, 30f), Is.EqualTo(WorkTickResult.Progressed));
            Assert.That(site.Progress, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(site.AddWork(15f, 30f), Is.EqualTo(WorkTickResult.Completed));
            Assert.That(site.Progress, Is.EqualTo(1f));
            Assert.That(site.State, Is.EqualTo(StructureState.Complete));
            Assert.That(site.AddWork(1f, 30f), Is.EqualTo(WorkTickResult.AlreadyComplete));
        }

        [Test]
        public void WorkBeforeReservationReturnsNotStarted()
        {
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, new RecordingPort());
            Assert.That(site.AddWork(1f, 30f), Is.EqualTo(WorkTickResult.NotStarted));
        }

        [Test]
        public void InterruptKeepsProgressAndConsumedThenResumeContinues()
        {
            var port = new RecordingPort();
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, port);
            site.TryBeginSite();
            site.AddWork(12f, 30f);

            Assert.That(site.Interrupt(), Is.True);
            Assert.That(site.Progress, Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(site.Consumed, Is.True);
            Assert.That(site.IsInterrupted, Is.True);
            Assert.That(site.State, Is.EqualTo(StructureState.Building));

            Assert.That(site.AddWork(3f, 30f), Is.EqualTo(WorkTickResult.Progressed));
            Assert.That(site.Progress, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(site.IsInterrupted, Is.False);
            Assert.That(port.Calls, Is.EqualTo(1));
        }

        [Test]
        public void CancelBelowTenPercentRefundsReservedMaterialsInFull()
        {
            var wall = BuildCatalog.Get("wall");
            var site = new ConstructionSite(new StructureId(1L), wall, 1, new RecordingPort());
            site.TryBeginSite();
            site.AddWork(2.9f, 30f);

            Assert.That(site.Progress, Is.LessThan(0.10f));
            var refund = site.Cancel();

            DataTestAssert.Costs(wall.CostAt(1), refund);
            Assert.That(site.IsCancelled, Is.True);
            Assert.That(site.AddWork(1f, 30f), Is.EqualTo(WorkTickResult.Cancelled));
        }

        [Test]
        public void CancelAtExactlyTenPercentRefundsFiftyPercentRoundedDown()
        {
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, new RecordingPort());
            site.TryBeginSite();
            site.AddWork(3f, 30f);

            Assert.That(site.Progress, Is.EqualTo(0.10f));
            var refund = site.Cancel();

            DataTestAssert.Costs(
                new[]
                {
                    new ItemCost(BuildItemIds.Log, 2),
                    new ItemCost(BuildItemIds.WoodPlank, 3),
                    new ItemCost(BuildItemIds.Nails, 3)
                },
                refund);
        }

        [Test]
        public void CancelAboveTenPercentRefundsFiftyPercent()
        {
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, new RecordingPort());
            site.TryBeginSite();
            site.AddWork(15f, 30f);

            var refund = site.Cancel();

            DataTestAssert.Costs(
                new[]
                {
                    new ItemCost(BuildItemIds.Log, 2),
                    new ItemCost(BuildItemIds.WoodPlank, 3),
                    new ItemCost(BuildItemIds.Nails, 3)
                },
                refund);
        }

        [Test]
        public void CancelBeforeReservationRefundsNothing()
        {
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, new RecordingPort());
            var refund = site.Cancel();

            Assert.That(refund.Length, Is.EqualTo(0));
            Assert.That(site.TryBeginSite(), Is.False);
        }

        [Test]
        public void CancelOfCompletedJobThrows()
        {
            var site = new ConstructionSite(new StructureId(1L), BuildCatalog.Get("wall"), 1, new RecordingPort());
            site.TryBeginSite();
            site.AddWork(30f, 30f);

            Assert.Throws<InvalidOperationException>(() => site.Cancel());
        }

        [Test]
        public void DeconstructRefundIsHalfOfCurrentTierRoundedDown()
        {
            var wall = BuildCatalog.Get("wall");
            var site = new ConstructionSite(new StructureId(1L), wall, 2, new RecordingPort());

            var refund = site.ComputeDeconstructRefund();

            DataTestAssert.Costs(
                new[]
                {
                    new ItemCost(BuildItemIds.ScrapMetal, 2),
                    new ItemCost(BuildItemIds.WoodPlank, 2),
                    new ItemCost(BuildItemIds.Nails, 2)
                },
                refund);
        }

        [Test]
        public void UpgradeJobReservesTargetCostAndUsesDeltaMinutes()
        {
            var wall = BuildCatalog.Get("wall");
            var site = new ConstructionSite(
                new StructureId(1L),
                wall,
                ConstructionJobType.Upgrade,
                1,
                2,
                300f,
                new RecordingPort());

            Assert.That(site.WorkAmount, Is.EqualTo(36f).Within(1e-4f));
            site.TryBeginSite();
            DataTestAssert.Costs(wall.CostAt(2), site.ReservedMaterials);
        }

        [TestCase(ConstructionJobType.Build, 30f)]
        [TestCase(ConstructionJobType.Upgrade, 36f)]
        [TestCase(ConstructionJobType.Deconstruct, 15f)]
        public void WorkAmountRulesMatchSection61(ConstructionJobType jobType, float expected)
        {
            var wall = BuildCatalog.Get("wall");
            var work = ConstructionJobRules.WorkAmount(jobType, wall, 1, 2, 300f);
            Assert.That(work, Is.EqualTo(expected).Within(1e-4f));
        }

        [Test]
        public void RepairWorkAmountIsMissingHpTimesHalfBuildMinutes()
        {
            var wall = BuildCatalog.Get("wall");
            var work = ConstructionJobRules.WorkAmount(ConstructionJobType.Repair, wall, 1, 1, 150f);

            // missing 0.5 x 0.5 x 30 build-minutes = 7.5 game-minutes.
            Assert.That(work, Is.EqualTo(7.5f).Within(1e-4f));
        }

        [Test]
        public void RepairReserveUsesTheRepairBill()
        {
            var wall = BuildCatalog.Get("wall");
            var materials = ConstructionJobRules.ReservedMaterials(ConstructionJobType.Repair, wall, 1, 1, 150f);

            DataTestAssert.Costs(RepairCost.FromHp(wall, 1, 150f), materials);
        }

        [Test]
        public void MaxWorkerRulesMatchSection61()
        {
            var wall = BuildCatalog.Get("wall");
            var watchtower = BuildCatalog.Get("watchtower");

            Assert.That(ConstructionJobRules.MaxWorkers(ConstructionJobType.Build, watchtower), Is.EqualTo(4));
            Assert.That(ConstructionJobRules.MaxWorkers(ConstructionJobType.Upgrade, watchtower), Is.EqualTo(2));
            Assert.That(ConstructionJobRules.MaxWorkers(ConstructionJobType.Deconstruct, watchtower), Is.EqualTo(2));
            Assert.That(ConstructionJobRules.MaxWorkers(ConstructionJobType.Repair, wall), Is.EqualTo(2));
        }

        [Test]
        public void DeconstructJobReservesNothing()
        {
            var materials = ConstructionJobRules.ReservedMaterials(
                ConstructionJobType.Deconstruct,
                BuildCatalog.Get("wall"),
                1,
                1,
                300f);

            Assert.That(materials.Length, Is.EqualTo(0));
        }
    }
}
