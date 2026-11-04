using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleRestorePlannerTests
    {
        private static readonly HashSet<string> Known = new(StringComparer.Ordinal) { "Sedan", "Black_Jeep" };

        [Test]
        public void ExactNameAndHome_ClaimsParkedWithoutRebuild()
        {
            var entry = Parked("ParkedCar_D1_1", 10f, 20f, 10.4f, 20f);
            var parked = new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) };

            var plan = Run(new[] { entry }, parked);

            Assert.AreEqual(1, plan.RestoredCount);
            Assert.AreEqual(0, plan.RebuiltCount);
            Assert.AreEqual(VehicleRestoreAction.ClaimParked, plan.Decisions[0].Action);
            Assert.AreEqual(0, plan.Decisions[0].ParkedIndex);
            Assert.IsFalse(plan.Decisions[0].Rebuilt);
        }

        [Test]
        public void MovedParkedCar_ClaimsNearestByName_AndCountsRebuilt()
        {
            var entry = Parked("ParkedCar_D1_1", 55f, 0f, 101.5f, 0f);
            var parked = new[]
            {
                new ParkedCarRef("ParkedCar_D1_1", 0f, 0f),
                new ParkedCarRef("ParkedCar_D1_1", 100f, 0f)
            };

            var plan = Run(new[] { entry }, parked);

            Assert.AreEqual(1, plan.Decisions.Count(d => d.Action == VehicleRestoreAction.ClaimParked));
            Assert.AreEqual(1, plan.RestoredCount);
            Assert.AreEqual(1, plan.RebuiltCount);
            Assert.AreEqual(1, plan.Decisions[0].ParkedIndex);
            Assert.IsTrue(plan.Decisions[0].Rebuilt);
            Assert.AreEqual(55f, plan.Decisions[0].Entry.X);
            Assert.AreEqual(0f, plan.Decisions[0].Entry.Z);
        }

        [Test]
        public void RemovedName_RespawnsFromKnownModel_AndClaimsNoParkedCar()
        {
            var entry = Parked("ParkedCar_Gone", 5f, 6f, 5f, 6f);
            var parked = new[] { new ParkedCarRef("ParkedCar_Other", 50f, 50f) };

            var plan = Run(new[] { entry }, parked);

            Assert.AreEqual(VehicleRestoreAction.SpawnFromModel, plan.Decisions[0].Action);
            Assert.AreEqual(1, plan.RespawnedCount);
            Assert.AreEqual(0, plan.Decisions.Count(d => d.Action == VehicleRestoreAction.ClaimParked));
            Assert.AreEqual(-1, plan.Decisions[0].ParkedIndex);
        }

        [Test]
        public void UnknownModel_IsKeptUnresolved_AndResolvesWhenTheModelReturns()
        {
            var entry = Parked("ParkedCar_Gone", 5f, 6f, 5f, 6f, "Mystery");
            var plan = Run(new[] { entry }, Array.Empty<ParkedCarRef>());

            Assert.AreEqual(1, plan.UnresolvedCount);
            Assert.AreEqual(0, plan.RestoredCount);
            Assert.AreEqual(VehicleRestoreAction.Unresolved, plan.Decisions[0].Action);

            var kept = plan.Unresolved[0].Clone();
            var later = Run(new[] { kept }, Array.Empty<ParkedCarRef>(), known: new HashSet<string> { "Mystery" });

            Assert.AreEqual(VehicleRestoreAction.SpawnFromModel, later.Decisions[0].Action);
            Assert.AreEqual(1, later.RestoredCount);
            Assert.AreEqual(0, later.UnresolvedCount);
        }

        [Test]
        public void EntryFromAnotherWorld_StaysUnresolved_AcrossSaves_ThenAppliesAtHome()
        {
            var entry = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            entry.WorldSeed = 11;
            var parked = new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) };

            var inB = Run(new[] { entry }, parked, currentSeed: 12);
            Assert.AreEqual(1, inB.UnresolvedCount);
            Assert.AreEqual(VehicleRestoreAction.Unresolved, inB.Decisions[0].Action);

            var savedInB = inB.Unresolved[0].Clone();
            Assert.AreEqual(11, savedInB.WorldSeed);

            var stillB = Run(new[] { savedInB.Clone() }, parked, currentSeed: 12);
            Assert.AreEqual(1, stillB.UnresolvedCount);
            Assert.AreEqual(0, stillB.RestoredCount);

            var backHome = Run(new[] { savedInB.Clone() }, parked, currentSeed: 11);
            Assert.AreEqual(VehicleRestoreAction.ClaimParked, backHome.Decisions[0].Action);
            Assert.AreEqual(1, backHome.RestoredCount);
        }

        [Test]
        public void MixedPayload_AppliesMatchingWorld_AndKeepsTheOthers()
        {
            var home = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            home.WorldSeed = 12;
            var foreign = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            foreign.WorldSeed = 11;
            var parked = new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) };

            var plan = Run(new[] { home, foreign }, parked, currentSeed: 12);

            Assert.AreEqual(VehicleRestoreAction.ClaimParked, plan.Decisions[0].Action);
            Assert.AreEqual(VehicleRestoreAction.Unresolved, plan.Decisions[1].Action);
            Assert.AreEqual(1, plan.RestoredCount);
            Assert.AreEqual(1, plan.UnresolvedCount);
        }

        [Test]
        public void SeedZeroOnEitherSide_IsUnknownAndApplies()
        {
            var unknownEntry = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            unknownEntry.WorldSeed = 0;
            var knownEntry = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            knownEntry.WorldSeed = 11;
            var parked = new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) };

            var unknownEntryPlan = Run(new[] { unknownEntry }, parked, currentSeed: 12);
            Assert.AreEqual(VehicleRestoreAction.ClaimParked, unknownEntryPlan.Decisions[0].Action);

            var unknownWorldPlan = Run(new[] { knownEntry }, parked, currentSeed: 0);
            Assert.AreEqual(VehicleRestoreAction.ClaimParked, unknownWorldPlan.Decisions[0].Action);
        }

        [Test]
        public void TwoEntriesForOneParkedCar_OneClaimOneDropped()
        {
            var first = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            var second = Parked("ParkedCar_D1_1", 12f, 22f, 10f, 20f);
            var parked = new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) };

            var plan = Run(new[] { first, second }, parked);

            Assert.AreEqual(1, plan.Decisions.Count(d => d.Action == VehicleRestoreAction.ClaimParked));
            Assert.AreEqual(1, plan.Decisions.Count(d => d.Action == VehicleRestoreAction.Dropped));
            Assert.AreEqual(1, plan.RestoredCount);
            Assert.AreEqual(1, plan.DroppedCount);
        }

        [Test]
        public void PlanningTheSameDataTwice_IsDeterministic()
        {
            var entries = new[]
            {
                Parked("ParkedCar_D1_1", 10f, 20f, 10.5f, 20f),
                Traffic("Sedan", 30f, 40f),
                Parked("ParkedCar_Gone", 50f, 60f, 50f, 60f)
            };
            var parked = new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) };

            var first = Run(entries, parked);
            var second = Run(entries, parked);

            CollectionAssert.AreEqual(
                first.Decisions.Select(d => d.Action).ToArray(),
                second.Decisions.Select(d => d.Action).ToArray());
            Assert.AreEqual(first.RestoredCount, second.RestoredCount);
            Assert.AreEqual(first.RebuiltCount, second.RebuiltCount);
            Assert.AreEqual(first.RespawnedCount, second.RespawnedCount);
            Assert.AreEqual(first.DroppedCount, second.DroppedCount);
        }

        [Test]
        public void AlreadyRestoredEntry_UpdatesInsteadOfSpawningASecondCar()
        {
            var entry = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            var first = Run(new[] { entry }, new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) });
            Assert.AreEqual(VehicleRestoreAction.ClaimParked, first.Decisions[0].Action);

            var restored = entry.Clone();
            var second = Run(new[] { entry.Clone() }, Array.Empty<ParkedCarRef>());
            Assert.AreEqual(VehicleRestoreAction.SpawnFromModel, second.Decisions[0].Action);

            var operations = VehicleRestoreApplication.Resolve(second, new[] { restored }, 1f);

            Assert.AreEqual(VehicleRestoreOperationKind.UpdateExisting, operations[0].Kind);
            Assert.AreEqual(0, operations[0].ExistingIndex);
            Assert.AreEqual(0, operations.Count(o => o.Kind == VehicleRestoreOperationKind.SpawnFromModel));
        }

        [Test]
        public void TrafficEntry_ClaimsNoParkedCar()
        {
            var entry = Traffic("Sedan", 5f, 6f);
            var parked = new[] { new ParkedCarRef("ParkedCar_D1_1", 5f, 6f) };

            var plan = Run(new[] { entry }, parked);

            Assert.AreEqual(VehicleRestoreAction.SpawnFromModel, plan.Decisions[0].Action);
            Assert.AreEqual(0, plan.Decisions.Count(d => d.Action == VehicleRestoreAction.ClaimParked));
            Assert.AreEqual(0, plan.RespawnedCount);
        }

        private static VehicleRestorePlan Run(
            IReadOnlyList<VehicleRestoreRecord> entries,
            IReadOnlyList<ParkedCarRef> parked,
            int currentSeed = 7,
            IReadOnlyCollection<string> known = null)
        {
            return VehicleRestorePlanner.Plan(entries, currentSeed, parked, known ?? Known, 1f);
        }

        private static VehicleRestoreRecord Parked(
            string sourceName,
            float x,
            float z,
            float homeX,
            float homeZ,
            string modelKey = "Sedan")
        {
            return new VehicleRestoreRecord
            {
                Kind = VehicleRestoreKinds.Parked,
                SourceName = sourceName,
                ModelKey = modelKey,
                HomeX = homeX,
                HomeZ = homeZ,
                X = x,
                Z = z,
                Yaw = 0.5f,
                Health = 80f
            };
        }

        private static VehicleRestoreRecord Traffic(string modelKey, float x, float z)
        {
            return new VehicleRestoreRecord
            {
                Kind = VehicleRestoreKinds.Traffic,
                ModelKey = modelKey,
                X = x,
                Z = z,
                Yaw = 1.25f,
                Health = 42f
            };
        }

    }
}
