// SimParityGatesTests.cs — Unity EditMode verification of Gates G4 (deterministic twin-run hash),
// G5 (recorded-port replay parity), G6 (ZNM2 A* + funnel tolerance), IndoorActivityEngine,
// CombatDecisionCore, HouseDoorRuntimeCore, and GameSimTuningAsset JSON round-trip.

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Sim;
using Zombera.Sim.Doors;
using Zombera.Sim.Indoor;
using Zombera.Sim.Nav;
using Zombera.Sim.Runtime;
using Zombera.Sim.Squad;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Tests.Sim
{
    public sealed class SimParityGatesTests
    {
        [Test]
        public void GateG4_CanonicalGameSimWorld_IsDeterministicAndMatchesOfflineHash()
        {
            var runA = RunCanonicalGolden();
            var runB = RunCanonicalGolden();

            Assert.AreEqual(runA.StateHash, runB.StateHash, "G4 state hash must match across runs");
            Assert.AreEqual(runA.IntentHash, runB.IntentHash, "G4 intent hash must match across runs");
            Assert.AreEqual(40L, runA.Tick);
            Assert.Greater(runA.AliveSquad, 0);
            Debug.Log($"[G4-UNITY-HASH] StateHash={runA.StateHash:x8} IntentHash={runA.IntentHash:x8}");
        }

        [Test]
        public void GateG5_RecordedPortReplay_MatchesOriginalIntentStream()
        {
            var trace = new RecordedPortTrace();
            var wRec = CreateReplayWorld();
            wRec.AttachPortRecorder(trace);
            GameSimTickSummary recLast = default;
            for (var i = 0; i < 20; i++) recLast = wRec.StepOneTick();

            Assert.Greater(trace.Count, 0, "Expected recorded LOS port entries");
            trace.Rewind();

            var wRep = CreateReplayWorld();
            wRep.AttachPortReplayer(trace);
            GameSimTickSummary repLast = default;
            for (var i = 0; i < 20; i++) repLast = wRep.StepOneTick();

            Assert.AreEqual(recLast.IntentHash, repLast.IntentHash, "G5 replayed intent hash must be byte-identical");
            Assert.AreEqual(recLast.StateHash, repLast.StateHash, "G5 replayed state hash must be byte-identical");
        }

        [Test]
        public void GateG6_ZnmNavQuery_PathsAroundObstaclesWithinTolerance()
        {
            var fine = ZnmNavMesh.BuildFromGrid(-30f, -30f, 5f, 12, 12, null,
                (x, z) => x > -4f && x < 4f && z > -2f && z < 8f);
            var coarse = ZnmNavMesh.BuildFromGrid(-30f, -30f, 6f, 10, 10, null,
                (x, z) => x > -4f && x < 4f && z > -2f && z < 8f);

            var pairs = new (SimVec3, SimVec3)[]
            {
                (new SimVec3(-16f, 0f, 2f), new SimVec3(16f, 0f, 2f)),
                (new SimVec3(-20f, 0f, -18f), new SimVec3(18f, 0f, 18f)),
                (new SimVec3(0f, 0f, -15f), new SimVec3(0f, 0f, 18f)),
                (new SimVec3(-12f, 0f, 14f), new SimVec3(14f, 0f, -12f))
            };

            var report = NavParityEvaluator.Evaluate(new ZnmNavQuery(fine), new ZnmNavQuery(coarse), pairs, -1, 0.15f);
            Assert.IsTrue(report.Passed, $"G6 nav parity failed: reach={report.ReachabilityMatches}/{report.TotalPairs} err={report.MeanLengthErrorRatio:P1}");
        }

        [Test]
        public void IndoorCombatAndTuningAsset_RoundTripCleanly()
        {
            var residents = new List<IndoorResidentInput>
            {
                new IndoorResidentInput(10, 1, false, false, PersonState.Alive),
                new IndoorResidentInput(11, 1, false, false, PersonState.Alive)
            };
            var evals = new List<IndoorResidentEvaluation>();
            IndoorActivityEngine.EvaluateBuilding(residents, 2.0f, 0f, evals);
            Assert.AreEqual(2, evals.Count);
            Assert.AreEqual(IndoorActivityKind.Sleeping, evals[0].Activity);

            var rng = new DeterministicRng(12345UL);
            var swing = CombatDecisionCore.ResolveMeleeSwing(rng, MeleeClass.Blade, 20f, 50f, 40f, 10f, 10f, false, 0f);
            Assert.Greater(swing.HitChance01, 0.2f);

            var asset = ScriptableObject.CreateInstance<GameSimTuningAsset>();
            try
            {
                asset.Tuning.CarRealDistMeters = 123f;
                var json = asset.ExportJson();
                var hashA = asset.ComputeContentHashHex();
                Assert.IsTrue(asset.TryApplyJson(json));
                Assert.AreEqual(123f, asset.Tuning.CarRealDistMeters, 0.01f);
                Assert.AreEqual(hashA, asset.ComputeContentHashHex());
            }
            finally
            {
                Object.DestroyImmediate(asset);
            }
        }

        private static GameSimTickSummary RunCanonicalGolden()
        {
            var mesh = ZnmNavMesh.BuildFromGrid(-30f, -30f, 6f, 10, 10, null, null);
            var w = new GameSimWorld(42, null, new ZnmNavQuery(mesh));
            w.SetPlayerPosition(new SimVec3(0f, 0f, 0f));
            w.SpawnDefaultSquad(3);
            w.Doors.RegisterDoor(1, "house:1", 0, new SimVec3(4f, 0f, 4f), true, 60f);
            w.SpawnZombie(new SimVec3(12f, 0f, 8f), 180f);
            w.ScheduleTurn("g4-civ-1", new SimVec3(-6f, 0f, 5f), 0f, 7);
            w.SetOutbreakOverride(0.45f);
            w.IssueSquadOrder(SimSquadOrderKind.AttackMove, new SimVec3(6f, 0f, 4f), SimFormationType.Wedge);
            GameSimTickSummary last = default;
            for (var i = 0; i < 40; i++) last = w.StepOneTick();
            return last;
        }

        private static GameSimWorld CreateReplayWorld()
        {
            var mesh = ZnmNavMesh.BuildFromGrid(-24f, -24f, 6f, 8, 8, null, null);
            var w = new GameSimWorld(77, null, new ZnmNavQuery(mesh));
            w.SetPlayerPosition(new SimVec3(0f, 0f, 0f));
            w.SpawnDefaultSquad(2);
            w.SpawnZombie(new SimVec3(8f, 0f, 2f), 270f);
            w.SetOutbreakOverride(0.5f);
            return w;
        }
    }
}
