using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The walk-by-default locomotion contract: seeded 1.2–1.5 m/s walking, a smooth speed ramp,
    ///     a run gait that only fires while <c>IsFleeing</c> is set, and the animator cadence clamp.
    /// </summary>
    [TestFixture]
    public sealed class CivilianLocomotionTests
    {
        private const float Epsilon = 0.01f;

        private static SidewalkGraph StraightGraph()
        {
            return SidewalkGraphBuilder.Build(
                new[] { CrowdTestData.StraightRoad(1, 4f, 200f) }, 2f, 10f);
        }

        private static CivilianWalkSettings WalkSettings()
        {
            var settings = CrowdTestData.WalkSettings(1.2f);
            settings.SpeedMaxMetersPerSecond = 1.5f;
            settings.RunSpeedMinMetersPerSecond = 3.0f;
            settings.RunSpeedMaxMetersPerSecond = 3.8f;
            settings.AccelerationSeconds = 0.5f;
            return settings;
        }

        private static CivilianWalker NewWalker(int seed, CivilianWalkSettings settings)
        {
            return new CivilianWalker(StraightGraph(), 0, 0, 1, settings, new System.Random(seed), null);
        }

        private static CrowdSimulationSettings SimulationSettings()
        {
            return new CrowdSimulationSettings
            {
                MaxCivilians = 3,
                SpawnMinDistanceMeters = 5f,
                SpawnMaxDistanceMeters = 20f,
                DespawnDistanceMeters = 120f,
                AboveTargetLeaveDistanceMeters = 70f,
                SpawnIntervalSeconds = 0.1f,
                PrefabCount = 1,
                Walk = WalkSettings()
            };
        }

        [Test]
        public void WalkCruiseSpeedIsSeededInsideTheWalkRange()
        {
            var settings = WalkSettings();
            var seen = new HashSet<float>();
            for (var seed = 0; seed < 40; seed++)
            {
                var walker = NewWalker(seed, settings);
                Assert.That(walker.CruiseSpeedMetersPerSecond, Is.InRange(1.2f, 1.5f));
                Assert.AreEqual(CivilianGait.Walk, walker.Gait);
                Assert.IsFalse(walker.IsFleeing);
                seen.Add(walker.CruiseSpeedMetersPerSecond);
            }

            Assert.That(seen.Count, Is.GreaterThan(5), "the per-person seed must spread the cruise speed");
        }

        [Test]
        public void SpeedRampsUpAndDownInsteadOfSnapping()
        {
            var settings = WalkSettings();
            settings.SpeedMinMetersPerSecond = 1.4f;
            settings.SpeedMaxMetersPerSecond = 1.4f;
            var walker = NewWalker(3, settings);

            walker.Tick(1f / 30f);
            Assert.That(walker.SpeedMetersPerSecond, Is.LessThan(0.2f), "the first frame must not jump to cruise");

            Tick(walker, 30, 1f / 30f);
            Assert.AreEqual(1.4f, walker.SpeedMetersPerSecond, Epsilon);

            walker.SetFleeing(true);
            walker.Tick(1f / 30f);
            Assert.That(walker.SpeedMetersPerSecond, Is.LessThan(2f), "walk-to-run must ramp, not snap");
            Assert.AreEqual(CivilianGait.Run, walker.Gait);

            Tick(walker, 30, 1f / 30f);
            Assert.That(walker.SpeedMetersPerSecond, Is.InRange(3.0f - Epsilon, 3.8f + Epsilon));

            walker.SetFleeing(false);
            Tick(walker, 30, 1f / 30f);
            Assert.AreEqual(CivilianGait.Walk, walker.Gait);
            Assert.AreEqual(1.4f, walker.SpeedMetersPerSecond, Epsilon);
        }

        [Test]
        public void FleeingUsesTheRunRangeAndOnlyWhileTheFlagIsSet()
        {
            var settings = WalkSettings();
            var walker = NewWalker(5, settings);

            walker.SetFleeing(true);
            Assert.AreEqual(CivilianGait.Run, walker.Gait);
            Assert.That(walker.CruiseSpeedMetersPerSecond, Is.InRange(3.0f, 3.8f));

            walker.SetFleeing(false);
            Assert.AreEqual(CivilianGait.Walk, walker.Gait);
            Assert.That(walker.CruiseSpeedMetersPerSecond, Is.InRange(1.2f, 1.5f));
        }

        [Test]
        public void PausedWalkerIdlesAtZeroSpeed()
        {
            var settings = WalkSettings();
            settings.IdlePauseChancePerSecond = 1f;
            var walker = NewWalker(9, settings);

            walker.Tick(1.01f);

            Assert.IsTrue(walker.IsPaused);
            Assert.AreEqual(CivilianGait.Idle, walker.Gait);
            Assert.AreEqual(0f, walker.SpeedMetersPerSecond, 0.0001f);
            Assert.AreEqual(0f, walker.CruiseSpeedMetersPerSecond, 0.0001f);
        }

        [Test]
        public void SimulationSetFleeingTogglesTheRunGaitAndBack()
        {
            var simulation = new CrowdSimulation(StraightGraph(), SimulationSettings(), 23, _ => 0f);
            for (var tick = 0; tick < 20; tick++)
                simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);

            Assert.That(simulation.ActiveCount, Is.GreaterThan(0));
            var civilian = simulation.Civilians[0];

            Assert.IsTrue(simulation.SetFleeing(civilian.Id, true));
            Assert.IsTrue(civilian.IsFleeing);
            Assert.AreEqual(CivilianGait.Run, civilian.Gait);
            Assert.That(civilian.CruiseSpeedMetersPerSecond, Is.InRange(3.0f, 3.8f));

            for (var tick = 0; tick < 30; tick++)
                simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);
            Assert.AreEqual(CivilianGait.Run, civilian.Gait);
            Assert.That(civilian.SpeedMetersPerSecond, Is.InRange(3.0f - Epsilon, 3.8f + Epsilon));

            Assert.IsTrue(simulation.SetFleeing(civilian.Id, false));
            Assert.AreEqual(CivilianGait.Walk, civilian.Gait);
            for (var tick = 0; tick < 30; tick++)
                simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);
            Assert.That(civilian.SpeedMetersPerSecond, Is.InRange(1.2f - Epsilon, 1.5f + Epsilon));
            Assert.IsFalse(simulation.SetFleeing(-1, true));
        }

        [Test]
        public void AnimSpeedStaysInsideItsClampForEveryGait()
        {
            Assert.AreEqual(1f, CivilianLocomotion.AnimSpeed(CivilianGait.Idle, 0f, 1.4f, 3.4f), 0.0001f);

            var gaits = new[] { CivilianGait.Walk, CivilianGait.Run };
            var clipSpeeds = new[] { 1.4f, 3.4f, 0f };
            for (var g = 0; g < gaits.Length; g++)
            {
                for (var c = 0; c < clipSpeeds.Length; c++)
                {
                    var speed = CivilianLocomotion.AnimSpeed(gaits[g], 5f, clipSpeeds[c], clipSpeeds[c]);
                    Assert.AreEqual(CivilianLocomotion.MaximumAnimSpeed, speed, 0.0001f);

                    speed = CivilianLocomotion.AnimSpeed(gaits[g], 0f, clipSpeeds[c], clipSpeeds[c]);
                    Assert.AreEqual(CivilianLocomotion.MinimumAnimSpeed, speed, 0.0001f);
                }
            }

            Assert.AreEqual(1f, CivilianLocomotion.AnimSpeed(CivilianGait.Walk, 1.4f, 1.4f, 3.4f), 0.0001f);
            Assert.AreEqual(1f, CivilianLocomotion.AnimSpeed(CivilianGait.Run, 3.4f, 1.4f, 3.4f), 0.0001f);
        }

        private static void Tick(CivilianWalker walker, int ticks, float deltaTime)
        {
            for (var i = 0; i < ticks; i++) walker.Tick(deltaTime);
        }
    }
}
