// Pure host-contract tests: the Stealth witness-kind table, police upgrade, act identity and the save-side
// stable keys / clock rebase. All of this runs under `dotnet test` (the lab project links Core/Wanted and
// this folder), so the mapping cannot drift from the host without a red test.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class WitnessMappingTests
    {
        [TestCase(WitnessMapping.Theft, CrimeKind.ContainerTheft)]
        [TestCase(WitnessMapping.Pickpocket, CrimeKind.Pickpocket)]
        [TestCase(WitnessMapping.Burglary, CrimeKind.ContainerTheft)]
        [TestCase(WitnessMapping.Trespass, CrimeKind.Trespass)]
        [TestCase(WitnessMapping.Assassination, CrimeKind.Murder)]
        [TestCase(WitnessMapping.Knockout, CrimeKind.Knockout)]
        [TestCase(WitnessMapping.Vandalism, CrimeKind.Vandalism)]
        [TestCase(WitnessMapping.Assault, CrimeKind.Assault)]
        [TestCase(WitnessMapping.Murder, CrimeKind.Murder)]
        [TestCase(WitnessMapping.VehicleTheft, CrimeKind.VehicleTheft)]
        [TestCase(WitnessMapping.PoliceVehicleTheft, CrimeKind.PoliceVehicleTheft)]
        [TestCase(-1, CrimeKind.None)]
        [TestCase(99, CrimeKind.None)]
        public void Map_WitnessKindToCrime(int witnessKind, CrimeKind expected)
        {
            Assert.AreEqual(expected, WitnessMapping.Map(witnessKind));
        }

        [Test]
        public void WithPoliceVictim_UpgradesOnlyAssaultAndMurder()
        {
            Assert.AreEqual(CrimeKind.AssaultPolice, WitnessMapping.WithPoliceVictim(CrimeKind.Assault, true));
            Assert.AreEqual(CrimeKind.KillPolice, WitnessMapping.WithPoliceVictim(CrimeKind.Murder, true));
            Assert.AreEqual(CrimeKind.Pickpocket, WitnessMapping.WithPoliceVictim(CrimeKind.Pickpocket, true));
            Assert.AreEqual(CrimeKind.Vandalism, WitnessMapping.WithPoliceVictim(CrimeKind.Vandalism, true));
            Assert.AreEqual(CrimeKind.VehicleTheft, WitnessMapping.WithPoliceVictim(CrimeKind.VehicleTheft, true));
            Assert.AreEqual(CrimeKind.Assault, WitnessMapping.WithPoliceVictim(CrimeKind.Assault, false));
            Assert.AreEqual(CrimeKind.Murder, WitnessMapping.WithPoliceVictim(CrimeKind.Murder, false));
        }

        [Test]
        public void DeriveActId_IsDeterministicAndNonZero()
        {
            uint first = WitnessMapping.DeriveActId(10L, 20L, WitnessMapping.Assault, 4.02f);
            uint second = WitnessMapping.DeriveActId(10L, 20L, WitnessMapping.Assault, 4.02f);
            Assert.AreEqual(first, second);
            Assert.AreNotEqual(0u, first);
        }

        [Test]
        public void DeriveActId_SeparatesTimeBucketsAndVictims()
        {
            uint bucket1 = WitnessMapping.DeriveActId(10L, 20L, WitnessMapping.Assault, 4.00f);
            uint bucket2 = WitnessMapping.DeriveActId(10L, 20L, WitnessMapping.Assault, 4.30f);
            uint otherVictim = WitnessMapping.DeriveActId(10L, 21L, WitnessMapping.Assault, 4.00f);
            uint otherKind = WitnessMapping.DeriveActId(10L, 20L, WitnessMapping.Murder, 4.00f);

            Assert.AreNotEqual(bucket1, bucket2);
            Assert.AreNotEqual(bucket1, otherVictim);
            Assert.AreNotEqual(bucket1, otherKind);
        }

        [Test]
        public void SeedFromKey_IsStableAndSeparatesKeys()
        {
            Assert.AreEqual(WitnessMapping.SeedFromKey(12345L), WitnessMapping.SeedFromKey(12345L));
            Assert.AreNotEqual(WitnessMapping.SeedFromKey(12345L), WitnessMapping.SeedFromKey(12346L));
        }

        [Test]
        public void UnitKeys_AreStableAndAvoidThePlayerConstantAndPersonShape()
        {
            long key = WantedKeys.UnitKey("6f1c2a9b4d8e4f0aa1b2c3d4e5f60718");
            Assert.AreEqual(key, WantedKeys.UnitKey("6f1c2a9b4d8e4f0aa1b2c3d4e5f60718"));
            Assert.AreNotEqual(WantedKeys.PlayerUnit, key);
            Assert.AreNotEqual(0L, key);
            Assert.IsFalse(WantedKeys.IsPersonKey(key));
            Assert.IsTrue(key < (1L << 32));
        }

        [Test]
        public void PersonKeys_RoundTripThroughTheStableHelpers()
        {
            const long person = (1L << 32) | 4242L;
            Assert.IsTrue(WantedKeys.IsPersonKey(person));
            Assert.AreEqual(4242, WantedKeys.PersonIdOf(person));
            Assert.IsFalse(WantedKeys.IsPersonKey(WantedKeys.PlayerUnit));
        }

        [Test]
        public void VehicleKeys_AreRecognisedAndDistinctFromOtherKinds()
        {
            const long vehicle = (3L << 32) | 777L;
            Assert.IsTrue(WantedKeys.IsVehicleKey(vehicle));
            Assert.IsFalse(WantedKeys.IsPersonKey(vehicle));
            Assert.IsFalse(WantedKeys.IsHouseKey(vehicle));
            Assert.IsFalse(WantedKeys.IsVehicleKey(WantedKeys.PlayerUnit));
            Assert.IsFalse(WantedKeys.IsVehicleKey((1L << 32) | 777L));
        }

        [Test]
        public void SnapshotClock_ShiftsOnlyLiveTimestamps()
        {
            var snapshot = new WantedSnapshot(WantedTuning.CreateDefault())
            {
                LastNow = 100f,
                PerpCount = 1,
                GroupCount = 1,
                ReportCount = 1
            };
            snapshot.Perpetrators[0].ArrivalAt = 130f;
            snapshot.Perpetrators[0].MemoryExpiry = 0f;
            snapshot.Groups[0].GraceUntil = 110f;
            snapshot.Reports[0].CompleteAt = 108f;

            WantedSnapshotClock.Shift(snapshot, 10f);

            Assert.AreEqual(10f, snapshot.LastNow);
            Assert.AreEqual(40f, snapshot.Perpetrators[0].ArrivalAt);
            Assert.AreEqual(0f, snapshot.Perpetrators[0].MemoryExpiry);
            Assert.AreEqual(20f, snapshot.Groups[0].GraceUntil);
            Assert.AreEqual(18f, snapshot.Reports[0].CompleteAt);
        }

        [Test]
        public void SnapshotClock_ClampsCursorToWhatTheLedgerCanHold()
        {
            var snapshot = new WantedSnapshot(WantedTuning.CreateDefault()) { Cursor = 900u };
            WantedSnapshotClock.ClampCursor(snapshot, 12u);
            Assert.AreEqual(12u, snapshot.Cursor);

            WantedSnapshotClock.ClampCursor(snapshot, 40u);
            Assert.AreEqual(12u, snapshot.Cursor);
        }
    }
}
