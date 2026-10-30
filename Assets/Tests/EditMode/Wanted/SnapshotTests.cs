// Snapshot round-trip, stop-result commands and the zero-allocation tick guarantee.
using System;
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class SnapshotTests
    {
        [Test]
        public void Snapshot_RoundTripIsEqual()
        {
            WantedHarness h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetObserver(2);
            h.World.SetPerpetrator(100, x: 3f, z: 4f, houseId: 5);
            h.World.SetCity(0f, 10, true, 0f, 0f);
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(2, 200, CrimeKind.Assault, 0f, actId: 1u, seed: 2, sequence: 2u);
            h.Witness(1, 300, CrimeKind.Trespass, 0f, actId: 1u, seed: 2, sequence: 3u);
            h.World.SetPerpetrator(300, x: 1f, z: 1f, houseId: 9);
            h.System.Tick(0f);

            var first = new WantedSnapshot(h.Tuning);
            h.System.Capture(first);

            var restored = new WantedSystem(h.Tuning, h.Source, h.World);
            restored.Restore(first);
            h.System.TryGetStatus(100, out WantedStatus before);
            restored.TryGetStatus(100, out WantedStatus after);
            Assert.AreEqual(before.ArrivalRemaining, after.ArrivalRemaining, 0.0001f);
            Assert.AreEqual(before.PendingReports, after.PendingReports);
            var second = new WantedSnapshot(h.Tuning);
            restored.Capture(second);

            AssertSnapshotsEqual(first, second);
        }

        [Test]
        public void ApplyStopResult_SetsStarsAndHeatAndCanClear()
        {
            WantedHarness h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Murder, 0f, actId: 1u, police: true, sequence: 1u);
            h.System.Tick(0f);
            Assert.AreEqual(3, h.System.GetStars(100));

            var reduced = new StopResult();
            reduced.NewStars = 1;
            h.System.ApplyStopResult(100, in reduced);
            Assert.AreEqual(1, h.System.GetStars(100));
            Assert.AreEqual(10, h.System.GetHeat(100));

            var cleared = new StopResult();
            cleared.NewStars = 0;
            h.System.ApplyStopResult(100, in cleared);
            Assert.AreEqual(WantedPhase.Clean, h.System.GetPhase(100));
            Assert.AreEqual(0, h.System.GetHeat(100));
            Assert.IsTrue(h.System.TryGetStatus(100, out WantedStatus status));
            Assert.AreEqual(0, status.MemoryStars);

            h.System.RemovePerpetrator(100);
            Assert.IsFalse(h.System.TryGetStatus(100, out status));
        }

        [Test]
        public void ApplyStopResult_StartPursuitEntersPursuit()
        {
            WantedHarness h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Knockout, 0f, actId: 1u, police: true, sequence: 1u);
            h.System.Tick(0f);

            var flee = new StopResult();
            flee.NewStars = 2;
            flee.StartPursuit = true;
            h.System.ApplyStopResult(100, in flee);

            Assert.AreEqual(WantedPhase.Pursuit, h.System.GetPhase(100));
            Assert.AreEqual(2, h.System.GetStars(100));
        }

        [Test]
        public void Tick_DoesNotAllocate()
        {
            WantedHarness h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetObserver(2);
            h.World.SetPerpetrator(100, x: 0f, z: 0f);
            h.World.SetCity(0f, 10, true, 0f, 0f);
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Knockout, 0f, actId: 1u, police: true, sequence: 2u);
            h.Witness(2, 100, CrimeKind.Assault, 0f, actId: 5u, seed: 2, sequence: 3u);
            h.System.Tick(0f);

            for (int i = 0; i < 4000; i++)
            {
                h.System.Tick(i * 0.1f);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++)
            {
                h.System.Tick(400f + i * 0.1f);
            }
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.AreEqual(0L, delta);
        }

        private static void AssertSnapshotsEqual(WantedSnapshot a, WantedSnapshot b)
        {
            Assert.AreEqual(a.Cursor, b.Cursor);
            Assert.AreEqual(a.LastNow, b.LastNow);
            Assert.AreEqual(a.LedgerGapRecords, b.LedgerGapRecords);
            Assert.AreEqual(a.GapEventEmitted, b.GapEventEmitted);
            Assert.AreEqual(a.RejectedItems, b.RejectedItems);
            Assert.AreEqual(a.PerpCount, b.PerpCount);
            Assert.AreEqual(a.GroupCount, b.GroupCount);
            Assert.AreEqual(a.ReportCount, b.ReportCount);

            for (int i = 0; i < a.PerpCount; i++)
            {
                AssertPerpetratorEqual(a.Perpetrators[i], b.Perpetrators[i]);
            }
            for (int i = 0; i < a.GroupCount; i++)
            {
                AssertGroupEqual(a.Groups[i], b.Groups[i]);
            }
            for (int i = 0; i < a.ReportCount; i++)
            {
                AssertReportEqual(a.Reports[i], b.Reports[i]);
            }
        }

        private static void AssertPerpetratorEqual(WantedPerpSnapshot a, WantedPerpSnapshot b)
        {
            Assert.AreEqual(a.Key, b.Key);
            Assert.AreEqual(a.Heat, b.Heat);
            Assert.AreEqual(a.Stars, b.Stars);
            Assert.AreEqual(a.Phase, b.Phase);
            Assert.AreEqual(a.KnownX, b.KnownX);
            Assert.AreEqual(a.KnownZ, b.KnownZ);
            Assert.AreEqual(a.HasKnown, b.HasKnown);
            Assert.AreEqual(a.ArrivalAt, b.ArrivalAt);
            Assert.AreEqual(a.PackageStars, b.PackageStars);
            Assert.AreEqual(a.Cars, b.Cars);
            Assert.AreEqual(a.Officers, b.Officers);
            Assert.AreEqual(a.ArmedResponse, b.ArmedResponse);
            Assert.AreEqual(a.Presence, b.Presence);
            Assert.AreEqual(a.SearchStart, b.SearchStart);
            Assert.AreEqual(a.SearchUntil, b.SearchUntil);
            Assert.AreEqual(a.CooldownAt, b.CooldownAt);
            Assert.AreEqual(a.CooldownEntryStars, b.CooldownEntryStars);
            Assert.AreEqual(a.WaveAt, b.WaveAt);
            Assert.AreEqual(a.MemoryStars, b.MemoryStars);
            Assert.AreEqual(a.MemoryExpiry, b.MemoryExpiry);
        }

        private static void AssertGroupEqual(WantedGroupSnapshot a, WantedGroupSnapshot b)
        {
            Assert.AreEqual(a.TargetKey, b.TargetKey);
            Assert.AreEqual(a.Crime, b.Crime);
            Assert.AreEqual(a.VictimKey, b.VictimKey);
            Assert.AreEqual(a.LastActTime, b.LastActTime);
            Assert.AreEqual(a.ActCount, b.ActCount);
            Assert.AreEqual(a.StoredActs, b.StoredActs);
            Assert.AreEqual(a.ExtraHeat, b.ExtraHeat);
            Assert.AreEqual(a.ExtraApplied, b.ExtraApplied);
            Assert.AreEqual(a.Reported, b.Reported);
            Assert.AreEqual(a.Closed, b.Closed);
            Assert.AreEqual(a.GraceActive, b.GraceActive);
            Assert.AreEqual(a.GraceUntil, b.GraceUntil);
            Assert.AreEqual(a.HouseIdAtOpen, b.HouseIdAtOpen);
            for (int i = 0; i < a.StoredActs; i++)
            {
                Assert.AreEqual(a.ActIds[i], b.ActIds[i]);
            }
        }

        private static void AssertReportEqual(WantedReportSnapshot a, WantedReportSnapshot b)
        {
            Assert.AreEqual(a.Sequence, b.Sequence);
            Assert.AreEqual(a.ObserverKey, b.ObserverKey);
            Assert.AreEqual(a.TargetKey, b.TargetKey);
            Assert.AreEqual(a.Crime, b.Crime);
            Assert.AreEqual(a.Path, b.Path);
            Assert.AreEqual(a.GroupIndex, b.GroupIndex);
            Assert.AreEqual(a.CompleteAt, b.CompleteAt);
            Assert.AreEqual(a.CrimeX, b.CrimeX);
            Assert.AreEqual(a.CrimeZ, b.CrimeZ);
            Assert.AreEqual(a.Started, b.Started);
        }
    }
}
