using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The pure contract behind <c>CivilianSnapshot</c>: a bound civilian's speed, gait and fleeing flag
    ///     as the crowd simulation leaves them after a tick, so a stride-based footstep poller can trust
    ///     them. The anonymous and paused branches are the ones the snapshot relies on. No scene is needed.
    /// </summary>
    [TestFixture]
    public sealed class CivilianSfxAccessorTests
    {
        private const float TickSeconds = 1f / 30f;

        private static SidewalkGraph BuildGraph()
        {
            var points = new List<Vector2>();
            for (var x = 0f; x <= 100f; x += 10f) points.Add(new Vector2(x, 0f));
            var road = CrowdTestData.Road(1, 10f, points.ToArray());
            return SidewalkGraphBuilder.Build(new[] { road }, CrowdTestData.SidewalkWidthMeters,
                CrowdTestData.CornerLinkRadiusMeters);
        }

        private static CrowdSimulationSettings Settings(float pauseChancePerSecond = 0f)
        {
            var walk = CrowdTestData.WalkSettings();
            walk.IdlePauseChancePerSecond = pauseChancePerSecond;
            return new CrowdSimulationSettings
            {
                MaxCivilians = 3,
                SpawnMinDistanceMeters = 5f,
                SpawnMaxDistanceMeters = 20f,
                DespawnDistanceMeters = 120f,
                AboveTargetLeaveDistanceMeters = 70f,
                SpawnIntervalSeconds = 0.1f,
                PrefabCount = 1,
                Walk = walk
            };
        }

        private static CrowdSimulation NewSimulation(float pauseChancePerSecond = 0f)
        {
            return new CrowdSimulation(BuildGraph(), Settings(pauseChancePerSecond), 17, _ => 0f);
        }

        private static void Step(CrowdSimulation simulation, float seconds)
        {
            var ticks = Mathf.RoundToInt(seconds / TickSeconds);
            for (var tick = 0; tick < ticks; tick++)
                simulation.Step(TickSeconds, new Vector2(50f, 0f), true, 0f);
        }

        [Test]
        public void SnapshotState_WalkingCivilianReportsMovingWalkGaitAndNoFlee()
        {
            var simulation = NewSimulation();
            Step(simulation, 20f * TickSeconds);

            Assert.That(simulation.ActiveCount, Is.GreaterThan(0), "fixture must spawn a civilian");
            var civilian = simulation.Civilians[0];
            var id = civilian.Id;

            Assert.That(civilian.Id, Is.GreaterThan(0), "the snapshot keys its loop on this id");
            Assert.That(civilian.PersonId, Is.EqualTo(-1), "an anonymous civilian has no population identity");
            Assert.That(civilian.SpeedMetersPerSecond, Is.GreaterThan(0.1f), "walking must report a ground speed");
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Walk));
            Assert.That(civilian.IsFleeing, Is.False);

            Step(simulation, 1f);
            Assert.That(civilian.Id, Is.EqualTo(id), "the id must survive later ticks, not just the current frame");
            Assert.That(civilian.SpeedMetersPerSecond, Is.GreaterThan(0.1f));
        }

        [Test]
        public void SnapshotState_PausedCivilianReportsIdleGaitAndZeroSpeed()
        {
            var simulation = NewSimulation(1f);
            Step(simulation, 1.2f);

            Assert.That(simulation.ActiveCount, Is.GreaterThan(0), "fixture must spawn a civilian");
            var civilian = simulation.Civilians[0];

            Assert.That(civilian.IsPaused, Is.True, "pause chance 1/s must pause on the first whole second");
            Assert.That(civilian.SpeedMetersPerSecond, Is.EqualTo(0f), "a paused stride must not feed the footstep distance");
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Idle));
            Assert.That(civilian.IsFleeing, Is.False);
        }

        [Test]
        public void SnapshotState_FleeingCivilianReportsRunGaitAndASpeedAboveWalk()
        {
            var simulation = NewSimulation();
            Step(simulation, 20f * TickSeconds);

            var civilian = simulation.Civilians[0];
            Assert.That(simulation.SetFleeing(civilian.Id, true), Is.True, "the civilian must be active");
            Step(simulation, 1f);

            Assert.That(civilian.IsFleeing, Is.True);
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Run));
            Assert.That(civilian.SpeedMetersPerSecond, Is.GreaterThan(1.05f),
                "the run gait must raise the snapshot's speed above the 1 m/s walk fixture");
        }
    }
}
