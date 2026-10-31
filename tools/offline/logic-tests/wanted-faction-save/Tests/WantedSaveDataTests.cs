// WantedSaveData: snapshot -> save payload -> snapshot must lose nothing (including 64-bit keys that the
// payload carries as low/high int pairs), and a missing or malformed payload must stay safe to load.
using NUnit.Framework;
using Zombera.Wanted;
using Zombera.Wanted.Host;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class WantedSaveDataTests
    {
        private const long LargeKey = 0x0123456789ABCDEF;

        [Test]
        public void ActIdsPerGroup_MirrorsTheWantedCoreLimit()
        {
            Assert.AreEqual(WantedLimits.GroupActs, WantedSaveData.ActIdsPerGroup);
        }

        [Test]
        public void ReadFromThenToSnapshot_KeepsEveryFieldAndLongKey()
        {
            var tuning = WantedTuning.CreateDefault();
            var source = OneOfEverything(tuning);
            var payload = new WantedSaveData();

            payload.ReadFrom(source, 314, 7, 2);
            var restored = payload.ToSnapshot(tuning);

            Assert.IsTrue(payload.hasData);
            Assert.AreEqual(314, payload.perceptionHostInstanceId);
            Assert.AreEqual(7, payload.sessionId);
            Assert.AreEqual(2, payload.worldGeneration);

            Assert.AreEqual(source.Cursor, restored.Cursor);
            Assert.AreEqual(source.LastNow, restored.LastNow);
            Assert.AreEqual(source.LedgerGapRecords, restored.LedgerGapRecords);
            Assert.AreEqual(source.GapEventEmitted, restored.GapEventEmitted);
            Assert.AreEqual(source.RejectedItems, restored.RejectedItems);
            Assert.AreEqual(1, restored.PerpCount);
            Assert.AreEqual(1, restored.GroupCount);
            Assert.AreEqual(1, restored.ReportCount);

            var perp = restored.Perpetrators[0];
            Assert.AreEqual(long.MinValue, perp.Key);
            Assert.AreEqual(37, perp.Heat);
            Assert.AreEqual(3, perp.Stars);
            Assert.AreEqual(WantedPhase.Pursuit, perp.Phase);
            Assert.AreEqual(-12.5f, perp.KnownX, 0.0001f);
            Assert.AreEqual(44.25f, perp.KnownZ, 0.0001f);
            Assert.IsTrue(perp.HasKnown);
            Assert.AreEqual(9.5f, perp.ArrivalAt, 0.0001f);
            Assert.AreEqual(4, perp.PackageStars);
            Assert.AreEqual(2, perp.Cars);
            Assert.AreEqual(6, perp.Officers);
            Assert.IsTrue(perp.ArmedResponse);
            Assert.AreEqual((int)PolicePresence.Gone, perp.Presence);
            Assert.AreEqual(1.5f, perp.SearchStart, 0.0001f);
            Assert.AreEqual(2.5f, perp.SearchUntil, 0.0001f);
            Assert.AreEqual(3.5f, perp.CooldownAt, 0.0001f);
            Assert.AreEqual(2, perp.CooldownEntryStars);
            Assert.AreEqual(4.5f, perp.WaveAt, 0.0001f);
            Assert.AreEqual(3, perp.MemoryStars);
            Assert.AreEqual(5.5f, perp.MemoryExpiry, 0.0001f);

            var group = restored.Groups[0];
            Assert.AreEqual(-1L, group.TargetKey);
            Assert.AreEqual(CrimeKind.Murder, group.Crime);
            Assert.AreEqual(long.MaxValue, group.VictimKey);
            Assert.AreEqual(11.25f, group.LastActTime, 0.0001f);
            Assert.AreEqual(3, group.ActCount);
            Assert.AreEqual(3, group.StoredActs);
            Assert.AreEqual(15, group.ExtraHeat);
            Assert.AreEqual(10, group.ExtraApplied);
            Assert.IsTrue(group.Reported);
            Assert.IsTrue(group.Closed);
            Assert.IsFalse(group.GraceActive);
            Assert.AreEqual(6.75f, group.GraceUntil, 0.0001f);
            Assert.AreEqual(42, group.HouseIdAtOpen);
            CollectionAssert.AreEqual(new[] { 101u, 202u, 303u }, FirstActs(group.ActIds, 3));

            var report = restored.Reports[0];
            Assert.AreEqual(uint.MaxValue, report.Sequence);
            Assert.AreEqual(LargeKey, report.ObserverKey);
            Assert.AreEqual(-LargeKey, report.TargetKey);
            Assert.AreEqual(CrimeKind.KillPolice, report.Crime);
            Assert.AreEqual(ReportPath.Phone, report.Path);
            Assert.AreEqual(2, report.GroupIndex);
            Assert.AreEqual(8.5f, report.CompleteAt, 0.0001f);
            Assert.AreEqual(-3.5f, report.CrimeX, 0.0001f);
            Assert.AreEqual(19.5f, report.CrimeZ, 0.0001f);
            Assert.IsTrue(report.Started);
        }

        [Test]
        public void ReadFromNull_StoresNoSnapshotData()
        {
            var payload = new WantedSaveData();

            payload.ReadFrom(null, 11, 4, 3);
            var restored = payload.ToSnapshot(WantedTuning.CreateDefault());

            Assert.IsFalse(payload.hasData);
            Assert.AreEqual(11, payload.perceptionHostInstanceId);
            Assert.AreEqual(4, payload.sessionId);
            Assert.AreEqual(3, payload.worldGeneration);
            Assert.AreEqual(0, restored.PerpCount);
            Assert.AreEqual(0, restored.GroupCount);
            Assert.AreEqual(0, restored.ReportCount);
        }

        [Test]
        public void ToSnapshot_EmptyDefaultPayload_IsSafe()
        {
            var restored = new WantedSaveData().ToSnapshot(WantedTuning.CreateDefault());

            Assert.AreEqual(0, restored.PerpCount);
            Assert.AreEqual(0, restored.GroupCount);
            Assert.AreEqual(0, restored.ReportCount);
            Assert.IsNotNull(restored.Perpetrators);
            Assert.IsNotNull(restored.Groups);
            Assert.IsNotNull(restored.Reports);
        }

        [Test]
        public void ToSnapshot_GroupWithNoFlatActArray_LoadsZeroActsWithoutThrowing()
        {
            var payload = new WantedSaveData
            {
                hasData = true,
                groupCount = 1,
                groups = new[]
                {
                    new WantedGroupSnapshot
                    {
                        Crime = CrimeKind.Assault,
                        StoredActs = 2,
                        ActIds = null
                    }
                },
                groupActIds = null
            };

            var restored = payload.ToSnapshot(WantedTuning.CreateDefault());

            Assert.AreEqual(1, restored.GroupCount);
            Assert.AreEqual(2, restored.Groups[0].StoredActs);
            Assert.AreEqual(WantedSaveData.ActIdsPerGroup, restored.Groups[0].ActIds.Length);
            CollectionAssert.AreEqual(new uint[WantedSaveData.ActIdsPerGroup], restored.Groups[0].ActIds);
        }

        [Test]
        public void GroupActsAreCappedAtTheFixedCapacity()
        {
            var tuning = WantedTuning.CreateDefault();
            var acts = new uint[40];
            for (var i = 0; i < acts.Length; i++) acts[i] = (uint)(i + 1);

            var source = new WantedSnapshot(tuning)
            {
                GroupCount = 1,
                Groups = new[]
                {
                    new WantedGroupSnapshot
                    {
                        TargetKey = 5,
                        Crime = CrimeKind.Assault,
                        ActCount = 40,
                        StoredActs = 40,
                        ActIds = acts
                    }
                },
                PerpCount = 0,
                ReportCount = 0
            };

            var payload = new WantedSaveData();
            payload.ReadFrom(source, 1, 1, 1);

            Assert.AreEqual(WantedSaveData.ActIdsPerGroup, payload.groupActIds.Length);

            var restored = payload.ToSnapshot(tuning);
            Assert.AreEqual(WantedSaveData.ActIdsPerGroup, restored.Groups[0].ActIds.Length);
            CollectionAssert.AreEqual(new uint[] { 1, 2, 32 }, new[]
            {
                restored.Groups[0].ActIds[0],
                restored.Groups[0].ActIds[1],
                restored.Groups[0].ActIds[31]
            });
        }

        // Intent: the DTO is what a save file deserialises into, and the payload explicitly guards a null
        // groups array later in ToSnapshot ("if (groups == null || groups.Length == 0) return snapshot;").
        // A missing array must therefore be safe, not a NullReferenceException.
        [Test]
        [Category("KnownBug")]
        public void ToSnapshot_NullArrays_AreSafe()
        {
            var payload = new WantedSaveData
            {
                hasData = true,
                perpetrators = null,
                groups = null,
                reports = null
            };

            Assert.DoesNotThrow(() => payload.ToSnapshot(WantedTuning.CreateDefault()));
        }

        private static WantedSnapshot OneOfEverything(WantedTuning tuning)
        {
            var snapshot = new WantedSnapshot(tuning)
            {
                Cursor = 9001,
                LastNow = 123.25f,
                LedgerGapRecords = 5,
                GapEventEmitted = true,
                RejectedItems = 6,
                PerpCount = 1,
                GroupCount = 1,
                ReportCount = 1
            };

            snapshot.Perpetrators[0] = new WantedPerpSnapshot
            {
                Key = long.MinValue,
                Heat = 37,
                Stars = 3,
                Phase = WantedPhase.Pursuit,
                KnownX = -12.5f,
                KnownZ = 44.25f,
                HasKnown = true,
                ArrivalAt = 9.5f,
                PackageStars = 4,
                Cars = 2,
                Officers = 6,
                ArmedResponse = true,
                Presence = (int)PolicePresence.Gone,
                SearchStart = 1.5f,
                SearchUntil = 2.5f,
                CooldownAt = 3.5f,
                CooldownEntryStars = 2,
                WaveAt = 4.5f,
                MemoryStars = 3,
                MemoryExpiry = 5.5f
            };

            snapshot.Groups[0] = new WantedGroupSnapshot
            {
                TargetKey = -1L,
                Crime = CrimeKind.Murder,
                VictimKey = long.MaxValue,
                LastActTime = 11.25f,
                ActCount = 3,
                StoredActs = 3,
                ExtraHeat = 15,
                ExtraApplied = 10,
                Reported = true,
                Closed = true,
                GraceActive = false,
                GraceUntil = 6.75f,
                HouseIdAtOpen = 42,
                ActIds = new[] { 101u, 202u, 303u }
            };

            snapshot.Reports[0] = new WantedReportSnapshot
            {
                Sequence = uint.MaxValue,
                ObserverKey = LargeKey,
                TargetKey = -LargeKey,
                Crime = CrimeKind.KillPolice,
                Path = ReportPath.Phone,
                GroupIndex = 2,
                CompleteAt = 8.5f,
                CrimeX = -3.5f,
                CrimeZ = 19.5f,
                Started = true
            };

            return snapshot;
        }

        private static uint[] FirstActs(uint[] acts, int count)
        {
            var first = new uint[count];
            for (var i = 0; i < count; i++) first[i] = acts[i];
            return first;
        }
    }
}
