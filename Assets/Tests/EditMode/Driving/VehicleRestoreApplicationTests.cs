using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleRestoreApplicationTests
    {
        private static readonly HashSet<string> Known = new(StringComparer.Ordinal) { "Sedan", "Black_Jeep" };

        [Test]
        public void MatchingParkedEntry_UpdatesExistingCar()
        {
            var saved = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            var plan = Plan(new[] { saved }, Array.Empty<ParkedCarRef>());
            var existing = new[] { saved.Clone() };

            var operations = VehicleRestoreApplication.Resolve(plan, existing, 1f);

            Assert.AreEqual(VehicleRestoreOperationKind.UpdateExisting, operations[0].Kind);
            Assert.AreEqual(0, operations[0].ExistingIndex);
        }

        [Test]
        public void SameNameButHomeOutsideTolerance_DoesNotUpdateAnotherCar()
        {
            var saved = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            var existing = new[] { Parked("ParkedCar_D1_1", 80f, 90f, 80f, 90f) };
            var plan = Plan(new[] { saved }, new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) });

            var operations = VehicleRestoreApplication.Resolve(plan, existing, 1f);

            Assert.AreEqual(VehicleRestoreOperationKind.ClaimParked, operations[0].Kind);
        }

        [Test]
        public void TwoTrafficEntries_ConsumeTwoExistingCars_NotOneTwice()
        {
            var first = Traffic("Sedan", 5f, 6f);
            var second = Traffic("Sedan", 15f, 16f);
            var plan = Plan(new[] { first, second }, Array.Empty<ParkedCarRef>());
            var existing = new[] { first.Clone(), second.Clone() };

            var operations = VehicleRestoreApplication.Resolve(plan, existing, 1f);

            Assert.AreEqual(VehicleRestoreOperationKind.UpdateExisting, operations[0].Kind);
            Assert.AreEqual(VehicleRestoreOperationKind.UpdateExisting, operations[1].Kind);
            Assert.AreEqual(0, operations[0].ExistingIndex);
            Assert.AreEqual(1, operations[1].ExistingIndex);
        }

        [Test]
        public void PlanWithoutExistingCars_StillClaimsAndSpawns()
        {
            var parked = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            var traffic = Traffic("Sedan", 5f, 6f);
            var plan = Plan(
                new[] { parked, traffic },
                new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) });

            var operations = VehicleRestoreApplication.Resolve(plan, Array.Empty<VehicleRestoreRecord>(), 1f);

            Assert.AreEqual(VehicleRestoreOperationKind.ClaimParked, operations[0].Kind);
            Assert.AreEqual(VehicleRestoreOperationKind.SpawnFromModel, operations[1].Kind);
        }

        [Test]
        public void SaveRestoreSave_KeepsTheEntryIdenticalIncludingHome()
        {
            var saved = Parked("ParkedCar_D1_1", 101f, 202f, 100f, 200f);
            saved.WorldSeed = 7;
            saved.Health = 37.5f;
            saved.ArmourLevel = 0;
            saved.WasSeated = true;

            var firstPlan = Plan(new[] { saved }, new[] { new ParkedCarRef("ParkedCar_D1_1", 100f, 200f) });
            var firstOps = VehicleRestoreApplication.Resolve(firstPlan, Array.Empty<VehicleRestoreRecord>(), 1f);
            Assert.AreEqual(VehicleRestoreOperationKind.ClaimParked, firstOps[0].Kind);

            var restored = saved.Clone();

            var secondPlan = Plan(new[] { saved.Clone() }, Array.Empty<ParkedCarRef>());
            var secondOps = VehicleRestoreApplication.Resolve(secondPlan, new[] { restored }, 1f);
            Assert.AreEqual(VehicleRestoreOperationKind.UpdateExisting, secondOps[0].Kind);

            var savedAgain = secondOps[0].Decision.Entry;
            Assert.AreEqual(saved.WorldSeed, savedAgain.WorldSeed);
            Assert.AreEqual(saved.Kind, savedAgain.Kind);
            Assert.AreEqual(saved.SourceName, savedAgain.SourceName);
            Assert.AreEqual(saved.ModelKey, savedAgain.ModelKey);
            Assert.AreEqual(saved.HomeX, savedAgain.HomeX);
            Assert.AreEqual(saved.HomeZ, savedAgain.HomeZ);
            Assert.AreEqual(saved.X, savedAgain.X);
            Assert.AreEqual(saved.Y, savedAgain.Y);
            Assert.AreEqual(saved.Z, savedAgain.Z);
            Assert.AreEqual(saved.Yaw, savedAgain.Yaw);
            Assert.AreEqual(saved.Health, savedAgain.Health);
            Assert.AreEqual(saved.ArmourLevel, savedAgain.ArmourLevel);
            Assert.AreEqual(saved.WasSeated, savedAgain.WasSeated);
        }

        [Test]
        public void DroppedAndUnresolvedDecisions_StayOutOfTheCarOperations()
        {
            var first = Parked("ParkedCar_D1_1", 10f, 20f, 10f, 20f);
            var duplicate = Parked("ParkedCar_D1_1", 12f, 22f, 10f, 20f);
            var unknown = Traffic("Mystery", 1f, 2f);
            var plan = Plan(
                new[] { first, duplicate, unknown },
                new[] { new ParkedCarRef("ParkedCar_D1_1", 10f, 20f) });

            var operations = VehicleRestoreApplication.Resolve(plan, Array.Empty<VehicleRestoreRecord>(), 1f);

            Assert.AreEqual(VehicleRestoreOperationKind.ClaimParked, operations[0].Kind);
            Assert.AreEqual(VehicleRestoreOperationKind.Dropped, operations[1].Kind);
            Assert.AreEqual(VehicleRestoreOperationKind.Unresolved, operations[2].Kind);
        }

        private static VehicleRestorePlan Plan(
            IReadOnlyList<VehicleRestoreRecord> entries,
            IReadOnlyList<ParkedCarRef> parked)
        {
            return VehicleRestorePlanner.Plan(entries, 7, parked, Known, 1f);
        }

        private static VehicleRestoreRecord Parked(
            string sourceName,
            float x,
            float z,
            float homeX,
            float homeZ)
        {
            return new VehicleRestoreRecord
            {
                Kind = VehicleRestoreKinds.Parked,
                SourceName = sourceName,
                ModelKey = "Sedan",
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
