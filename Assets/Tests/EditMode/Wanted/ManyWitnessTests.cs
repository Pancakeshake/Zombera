// Report dedupe and per-group caps when a crowd of street witnesses sees one act.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class ManyWitnessTests
    {
        private const long TargetKey = 100L;
        private const long VictimKey = 500L;
        private const int NonPoliceSeed = 2;

        private static WantedHarness NewHarness(int observerCount)
        {
            var h = new WantedHarness();
            for (int i = 1; i <= observerCount; i++) h.World.SetObserver(i);
            h.World.SetPerpetrator(TargetKey, x: 0f, z: 0f);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            return h;
        }

        private static void AddAssaultAct(WantedHarness h, int observerCount, uint actId, float time, long victimKey)
        {
            for (int i = 1; i <= observerCount; i++)
            {
                h.Witness(i, TargetKey, CrimeKind.Assault, time, actId: actId, victimKey: victimKey,
                    seed: NonPoliceSeed);
            }
        }

        private static int RunMurderScenario(int witnessCount, bool includeMurder)
        {
            WantedHarness h = NewHarness(witnessCount);
            AddAssaultAct(h, witnessCount, 1u, 0f, VictimKey);
            h.System.Tick(0f);
            AddAssaultAct(h, witnessCount, 2u, 0.5f, VictimKey);
            h.System.Tick(0.5f);
            if (includeMurder)
            {
                for (int i = 1; i <= witnessCount; i++)
                {
                    h.Witness(i, TargetKey, CrimeKind.Murder, 0.9f, actId: 3u, victimKey: VictimKey,
                        seed: NonPoliceSeed);
                }
                h.System.Tick(0.9f);
            }
            h.System.Tick(120f);
            Assert.AreEqual(0, h.System.RejectedItems);
            return h.System.GetHeat(TargetKey);
        }

        private static long PersonKey(int personId)
        {
            long key = (1L << 32) | (uint)personId;
            Assert.IsTrue(WantedKeys.IsPersonKey(key));
            Assert.AreEqual(personId, WantedKeys.PersonIdOf(key));
            return key;
        }

        private static void AddPersonAssaultAct(WantedHarness h, int observerCount, uint actId, float time,
            long victimKey)
        {
            for (int i = 1; i <= observerCount; i++)
            {
                h.Witness(PersonKey(5000 + i), TargetKey, CrimeKind.Assault, time, actId: actId,
                    victimKey: victimKey, seed: NonPoliceSeed);
            }
        }

        private static int RunPersonMurderScenario(int witnessCount)
        {
            var h = new WantedHarness();
            for (int i = 1; i <= witnessCount; i++) h.World.SetObserver(PersonKey(5000 + i));
            h.World.SetPerpetrator(TargetKey, x: 0f, z: 0f);
            h.World.SetCity();
            h.World.RouteMeters = 0f;

            AddPersonAssaultAct(h, witnessCount, 1u, 0f, VictimKey);
            h.System.Tick(0f);
            AddPersonAssaultAct(h, witnessCount, 2u, 0.5f, VictimKey);
            h.System.Tick(0.5f);
            for (int i = 1; i <= witnessCount; i++)
            {
                h.Witness(PersonKey(5000 + i), TargetKey, CrimeKind.Murder, 0.9f, actId: 3u,
                    victimKey: VictimKey, seed: NonPoliceSeed);
            }
            h.System.Tick(0.9f);
            h.System.Tick(120f);
            Assert.AreEqual(0, h.System.RejectedItems);
            return h.System.GetHeat(TargetKey);
        }

        private static int FleeSeed(WantedTuning tuning)
        {
            for (int seed = 1; seed < 10000; seed++)
            {
                if (WitnessReportPolicy.Choose(false, seed, 0f, tuning) == ReportPath.Flee) return seed;
            }
            Assert.Fail("No seed produced ReportPath.Flee");
            return 0;
        }

        [Test]
        public void SameObserver_RepeatedActs()
        {
            WantedHarness h = NewHarness(1);
            AddAssaultAct(h, 1, 1u, 0f, VictimKey);
            h.System.Tick(0f);
            AddAssaultAct(h, 1, 2u, 1f, VictimKey);
            h.System.Tick(1f);
            AddAssaultAct(h, 1, 3u, 2f, VictimKey);
            h.System.Tick(2f);

            Assert.AreEqual(1, h.System.PendingReportCount);
            Assert.AreEqual(0, h.System.RejectedItems);

            h.System.Tick(120f);
            Assert.AreEqual(30, h.System.GetHeat(TargetKey));
        }

        [Test]
        public void SameObserver_DifferentGroups()
        {
            WantedHarness h = NewHarness(1);
            h.Witness(1, TargetKey, CrimeKind.Assault, 0f, actId: 1u, victimKey: 600L, seed: NonPoliceSeed);
            h.Witness(1, TargetKey, CrimeKind.Assault, 1f, actId: 2u, victimKey: 700L, seed: NonPoliceSeed);

            h.System.Tick(1f);

            Assert.AreEqual(2, h.System.PendingReportCount);
        }

        [Test]
        public void Cap()
        {
            WantedHarness h = NewHarness(40);
            AddAssaultAct(h, 40, 1u, 0f, VictimKey);

            h.System.Tick(0f);
            Assert.AreEqual(8, h.System.PendingReportCount);
            Assert.AreEqual(0, h.System.RejectedItems);

            h.System.Tick(120f);
            Assert.AreEqual(20, h.System.GetHeat(TargetKey));
        }

        [Test]
        public void ManyWitnesses_MurderStillLands()
        {
            int withOneWitness = RunMurderScenario(1, includeMurder: true);
            int withFortyWitnesses = RunMurderScenario(40, includeMurder: true);
            int fortyWithoutMurder = RunMurderScenario(40, includeMurder: false);

            Assert.AreEqual(85, withOneWitness);
            Assert.AreEqual(withOneWitness, withFortyWitnesses);
            Assert.AreEqual(25, fortyWithoutMurder);
            Assert.Greater(withFortyWitnesses, fortyWithoutMurder);
        }

        [Test]
        public void Police_NotCapped()
        {
            WantedHarness h = NewHarness(9);
            AddAssaultAct(h, 8, 1u, 1f, VictimKey);
            h.Witness(9, TargetKey, CrimeKind.Assault, 1f, actId: 1u, victimKey: VictimKey, police: true);

            h.System.Tick(0f);
            Assert.AreEqual(9, h.System.PendingReportCount);
            Assert.AreEqual(0, h.System.GetHeat(TargetKey));

            h.Witness(9, TargetKey, CrimeKind.Assault, 1f, actId: 1u, victimKey: VictimKey, police: true);
            h.System.Tick(0f);
            Assert.AreEqual(9, h.System.PendingReportCount);

            h.System.Tick(1f);
            Assert.AreEqual(20, h.System.GetHeat(TargetKey));
        }

        [Test]
        public void Cancelled_FreesRoom()
        {
            WantedHarness h = NewHarness(9);
            AddAssaultAct(h, 8, 1u, 0f, VictimKey);
            h.System.Tick(0f);
            Assert.AreEqual(8, h.System.PendingReportCount);

            for (int i = 1; i <= 8; i++) h.World.SetObserver(i, alive: false);
            h.System.Tick(1f);
            Assert.AreEqual(0, h.System.PendingReportCount);

            h.Witness(9, TargetKey, CrimeKind.Assault, 1f, actId: 2u, victimKey: VictimKey, seed: NonPoliceSeed);
            h.System.Tick(1f);
            Assert.AreEqual(1, h.System.PendingReportCount);

            h.System.Tick(120f);
            Assert.AreEqual(0, h.System.RejectedItems);
            Assert.AreEqual(25, h.System.GetHeat(TargetKey));
        }

        [Test]
        public void FullCapStillCounts()
        {
            WantedHarness h = NewHarness(20);
            AddAssaultAct(h, 20, 1u, 0f, VictimKey);
            h.System.Tick(0f);
            AddAssaultAct(h, 20, 2u, 0.5f, VictimKey);
            h.System.Tick(0.5f);
            AddAssaultAct(h, 20, 3u, 1f, VictimKey);
            h.System.Tick(1f);

            h.System.Tick(120f);
            Assert.AreEqual(0, h.System.RejectedItems);
            Assert.AreEqual(30, h.System.GetHeat(TargetKey));
        }

        [Test]
        public void PersonKeyWitness_ReachesStar()
        {
            long witness = PersonKey(4242);
            var h = new WantedHarness();
            h.World.SetObserver(witness);
            h.World.SetPerpetrator(TargetKey, x: 0f, z: 0f);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(witness, TargetKey, CrimeKind.Assault, 0f, actId: 1u, victimKey: VictimKey,
                seed: NonPoliceSeed);

            h.System.Tick(120f);

            Assert.AreEqual(20, h.System.GetHeat(TargetKey));
            Assert.AreEqual(1, h.System.GetStars(TargetKey));
            Assert.AreEqual(0, h.System.RejectedItems);
        }

        [Test]
        public void FortyPersonKeyWitnesses_MurderStillEarnsHeat()
        {
            int withOneWitness = RunPersonMurderScenario(1);
            int withFortyWitnesses = RunPersonMurderScenario(40);

            Assert.AreEqual(85, withOneWitness);
            Assert.AreEqual(withOneWitness, withFortyWitnesses);
        }

        [Test]
        public void FleeReport_CloseWitness_TakesFull25Seconds()
        {
            var close = new WantedHarness();
            int seed = FleeSeed(close.Tuning);
            long closeWitness = PersonKey(7001);
            close.World.SetObserver(closeWitness, x: 0f, z: 0f);
            close.World.SetPerpetrator(TargetKey, x: 0f, z: 0f);
            close.World.SetCity();
            close.Witness(closeWitness, TargetKey, CrimeKind.Assault, 0f, actId: 1u, victimKey: VictimKey,
                seed: seed);

            close.System.Tick(0f);
            close.System.Tick(24.9f);
            Assert.AreEqual(0, close.System.GetHeat(TargetKey));
            close.System.Tick(25f);
            Assert.AreEqual(20, close.System.GetHeat(TargetKey));

            var stale = new WantedHarness();
            long staleWitness = PersonKey(7002);
            stale.World.SetObserver(staleWitness, x: 500f, z: 0f);
            stale.World.SetPerpetrator(TargetKey, x: 0f, z: 0f);
            stale.World.SetCity();
            stale.Witness(staleWitness, TargetKey, CrimeKind.Assault, 0f, actId: 1u, victimKey: VictimKey,
                seed: seed);

            stale.System.Tick(0.25f);
            Assert.AreEqual(20, stale.System.GetHeat(TargetKey));
        }
    }
}
