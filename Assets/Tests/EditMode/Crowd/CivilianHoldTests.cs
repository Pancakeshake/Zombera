using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Social;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The hold / release / detach seam of the pure crowd: a held civilian stops and faces the speaker,
    ///     is exempt from every retirement path, and ends in exactly one release — explicit or the safety
    ///     timeout. Holding nothing must leave the baseline behaviour untouched.
    /// </summary>
    [TestFixture]
    public sealed class CivilianHoldTests
    {
        private const float Dt = 1f / 30f;
        private static readonly Vector2 Focus = new(50f, 0f);

        private static SidewalkGraph BuildGraph()
        {
            var points = new List<Vector2>();
            for (var x = 0f; x <= 100f; x += 10f) points.Add(new Vector2(x, 0f));
            var road = CrowdTestData.Road(1, 10f, points.ToArray());
            return SidewalkGraphBuilder.Build(new[] { road }, CrowdTestData.SidewalkWidthMeters,
                CrowdTestData.CornerLinkRadiusMeters);
        }

        private static CrowdSimulationSettings Settings(int maxCivilians = 6, int maxHeld = 4,
            float holdTimeout = 120f, float aboveTargetLeave = 70f)
        {
            return new CrowdSimulationSettings
            {
                MaxCivilians = maxCivilians,
                SpawnMinDistanceMeters = 5f,
                SpawnMaxDistanceMeters = 20f,
                DespawnDistanceMeters = 120f,
                AboveTargetLeaveDistanceMeters = aboveTargetLeave,
                SpawnIntervalSeconds = 0.05f,
                PrefabCount = 1,
                MaxHeld = maxHeld,
                HoldSafetyTimeoutSeconds = holdTimeout,
                Walk = CrowdTestData.WalkSettings()
            };
        }

        private static CrowdSimulation NewSimulation(CrowdSimulationSettings settings, int seed)
        {
            return new CrowdSimulation(BuildGraph(), settings, seed, _ => 0f);
        }

        private static void Step(CrowdSimulation simulation, int ticks, float progress = 0f,
            Vector2? focus = null)
        {
            var position = focus ?? Focus;
            for (var tick = 0; tick < ticks; tick++) simulation.Step(Dt, position, true, progress);
        }

        private static void Fill(CrowdSimulation simulation, int target)
        {
            for (var tick = 0; tick < 1200 && simulation.ActiveCount < target; tick++)
                simulation.Step(Dt, Focus, true, 0f);
            Assert.That(simulation.ActiveCount, Is.EqualTo(target), "the crowd did not fill");
        }

        private static Vector3 EastOf(Vector3 position) => new(position.x + 10f, position.y, position.z);

        [Test]
        public void TryHoldStopsTheCivilianAtOnceAndRejectsUnknownAndDoubleHolds()
        {
            var simulation = NewSimulation(Settings(), 3);
            Fill(simulation, 3);
            var civilian = simulation.Civilians[0];
            var startPosition = civilian.Position;

            Assert.That(simulation.TryHold(civilian.Id, EastOf(startPosition)), Is.True);

            Assert.That(civilian.IsHeld, Is.True);
            Assert.That(civilian.SpeedMetersPerSecond, Is.EqualTo(0f));
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Idle));
            Assert.That(simulation.HeldCount, Is.EqualTo(1));

            Assert.That(simulation.TryHold(civilian.Id, EastOf(startPosition)), Is.False, "already held");
            Assert.That(simulation.TryHold(987654, EastOf(startPosition)), Is.False, "unknown id");

            Step(simulation, 12);
            Assert.That(Vector3.Distance(civilian.Position, startPosition), Is.LessThan(0.001f),
                "a held civilian must not move");
            Assert.That(civilian.SpeedMetersPerSecond, Is.EqualTo(0f));
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Idle));
        }

        [Test]
        public void HoldTurnsToFaceTheSpeakerSmoothly()
        {
            var simulation = NewSimulation(Settings(), 5);
            Fill(simulation, 2);
            var civilian = simulation.Civilians[0];

            // The sidewalk runs along +X, so the walker starts facing east (90°); north is a 90° turn.
            var north = new Vector3(civilian.Position.x, civilian.Position.y, civilian.Position.z + 10f);
            Assert.That(simulation.TryHold(civilian.Id, north), Is.True);
            Step(simulation, 3);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(civilian.HeadingDegrees, 0f)), Is.GreaterThan(1f),
                "the turn is smoothed, not a snap");

            Step(simulation, 12);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(civilian.HeadingDegrees, 0f)), Is.LessThan(2f),
                "180 degrees take 0.3 s, so 90 degrees are done inside 0.5 s");

            simulation.UpdateHoldFacing(civilian.Id, new Vector3(civilian.Position.x, civilian.Position.y,
                civilian.Position.z - 10f));
            Step(simulation, 30);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(civilian.HeadingDegrees, 180f)), Is.LessThan(2f),
                "UpdateHoldFacing turns the held civilian to the new speaker");
        }

        [Test]
        public void HoldIsCappedAtMaxHeldAndAReleaseFreesTheSlot()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 6, maxHeld: 2), 7);
            Fill(simulation, 4);

            Assert.That(simulation.TryHold(simulation.Civilians[0].Id, Vector3.zero), Is.True);
            Assert.That(simulation.TryHold(simulation.Civilians[1].Id, Vector3.zero), Is.True);
            Assert.That(simulation.TryHold(simulation.Civilians[2].Id, Vector3.zero), Is.False,
                "MaxHeld is 2");
            Assert.That(simulation.HeldCount, Is.EqualTo(2));

            Assert.That(simulation.Release(simulation.Civilians[0].Id, CivilianReleaseMode.Resume), Is.True);
            Assert.That(simulation.TryHold(simulation.Civilians[2].Id, Vector3.zero), Is.True);
            Assert.That(simulation.HeldCount, Is.EqualTo(2));
            Assert.That(simulation.Release(simulation.Civilians[0].Id, CivilianReleaseMode.Resume), Is.False,
                "a released hold cannot be released twice");
        }

        [Test]
        public void HeldCivilianIsExemptFromTheDespawnRadiusAndAboveTargetThinning()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 4), 11);
            Fill(simulation, 4);
            var held = simulation.Civilians[0];
            Assert.That(simulation.TryHold(held.Id, EastOf(held.Position)), Is.True);

            Step(simulation, 60, 0f, new Vector2(500f, 0f));
            Assert.That(simulation.ActiveCount, Is.EqualTo(1), "every ordinary civilian left the radius");
            Assert.That(simulation.TryGetCivilian(held.Id, out var survivor), Is.True);
            Assert.That(survivor.IsHeld, Is.True);

            var thinning = NewSimulation(Settings(maxCivilians: 4, aboveTargetLeave: 0f), 13);
            Fill(thinning, 4);
            var kept = thinning.Civilians[0];
            Assert.That(thinning.TryHold(kept.Id, EastOf(kept.Position)), Is.True);
            thinning.MaxCivilians = 1;
            Step(thinning, 60);

            Assert.That(thinning.TargetCount, Is.EqualTo(1));
            Assert.That(thinning.ActiveCount, Is.EqualTo(1));
            Assert.That(thinning.TryGetCivilian(kept.Id, out var thinned), Is.True);
            Assert.That(thinned.IsHeld, Is.True);
        }

        [Test]
        public void HeldCivilianSurvivesResetAndFullOutbreakUntilReleased()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 4), 17);
            Fill(simulation, 4);
            var heldA = simulation.Civilians[0];
            var heldB = simulation.Civilians[1];
            var despawned = new List<int>();
            simulation.PersonDespawned += (personId, position, alive) => despawned.Add(personId);

            Assert.That(simulation.TryHold(heldA.Id, EastOf(heldA.Position)), Is.True);
            Assert.That(simulation.TryHold(heldB.Id, EastOf(heldB.Position)), Is.True);
            simulation.Reset();

            Assert.That(simulation.ActiveCount, Is.EqualTo(2), "Reset returns only the unheld civilians");
            Assert.That(simulation.TryGetCivilian(heldA.Id, out var survivorA), Is.True);
            Assert.That(survivorA.IsHeld, Is.True);
            Assert.That(despawned, Is.Empty, "a hold is not a despawn");
            foreach (var despawn in simulation.DespawnedThisStep)
                Assert.That(despawn.CivilianId, Is.Not.EqualTo(heldA.Id).And.Not.EqualTo(heldB.Id));

            Step(simulation, 120, 1f);
            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(simulation.ActiveCount, Is.EqualTo(2), "holds survive full outbreak");
            Assert.That(simulation.HeldCount, Is.EqualTo(2));

            Step(simulation, 150, 1f);
            Assert.That(simulation.ActiveCount, Is.EqualTo(2), "still held until released");
        }

        [Test]
        public void ResumeReturnsTheCivilianToSidewalkLife()
        {
            var simulation = NewSimulation(Settings(), 19);
            Fill(simulation, 2);
            var civilian = simulation.Civilians[0];
            Assert.That(simulation.TryHold(civilian.Id, EastOf(civilian.Position)), Is.True);
            Step(simulation, 30);

            Assert.That(simulation.Release(civilian.Id, CivilianReleaseMode.Resume), Is.True);
            Assert.That(civilian.IsHeld, Is.False);
            Assert.That(civilian.IsFleeing, Is.False);
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Walk));

            Step(simulation, 30);
            Assert.That(civilian.SpeedMetersPerSecond, Is.GreaterThan(0.5f));
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Walk));
        }

        [Test]
        public void FleeReleaseRunsAwayFromTheLastSpeaker()
        {
            var simulation = NewSimulation(Settings(), 23);
            Fill(simulation, 2);
            var civilian = simulation.Civilians[0];
            var facing = EastOf(civilian.Position);
            Assert.That(simulation.TryHold(civilian.Id, facing), Is.True);
            Step(simulation, 30);

            Assert.That(simulation.Release(civilian.Id, CivilianReleaseMode.Flee), Is.True);
            Assert.That(civilian.IsFleeing, Is.True);
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Run));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(civilian.HeadingDegrees, -90f)), Is.LessThan(1f),
                "the run faces straight away from the last faceTowards");

            Step(simulation, 30);
            Assert.That(civilian.Gait, Is.EqualTo(CivilianGait.Run));
            Assert.That(civilian.SpeedMetersPerSecond, Is.GreaterThan(1.5f));
        }

        [Test]
        public void DetachRemovesTheCivilianWithoutADespawnAndFreesItsSlot()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 3), 29);
            Fill(simulation, 3);
            var civilian = simulation.Civilians[0];
            var despawned = new List<int>();
            var spawnedBefore = simulation.SpawnedTotal;
            simulation.PersonDespawned += (id, position, alive) => despawned.Add(id);

            Assert.That(simulation.TryHold(civilian.Id, EastOf(civilian.Position)), Is.True);
            Assert.That(simulation.Release(civilian.Id, CivilianReleaseMode.Detach), Is.True);

            Assert.That(simulation.ActiveCount, Is.EqualTo(2));
            Assert.That(simulation.TryGetCivilian(civilian.Id, out _), Is.False, "removed from the sim");
            Assert.That(despawned, Is.Empty, "detach is NOT a PersonDespawned");
            Assert.That(simulation.DespawnedThisStep.Count, Is.EqualTo(0));

            Fill(simulation, 3);
            Assert.That(simulation.SpawnedTotal, Is.GreaterThan(spawnedBefore), "the freed slot refilled");
            Assert.That(simulation.Release(civilian.Id, CivilianReleaseMode.Resume), Is.False);
        }

        [Test]
        public void SafetyTimeoutReleasesExactlyOnce()
        {
            var simulation = NewSimulation(Settings(holdTimeout: 1f), 31);
            Fill(simulation, 2);
            var civilian = simulation.Civilians[0];
            Assert.That(simulation.TryHold(civilian.Id, EastOf(civilian.Position)), Is.True);

            Step(simulation, 15);
            Assert.That(civilian.IsHeld, Is.True, "still inside the safety window");
            Assert.That(simulation.HoldTimeoutTotal, Is.EqualTo(0));

            Step(simulation, 45);
            Assert.That(civilian.IsHeld, Is.False);
            Assert.That(simulation.HoldTimeoutTotal, Is.EqualTo(1));
            Assert.That(simulation.HeldCount, Is.EqualTo(0));
            Assert.That(simulation.Release(civilian.Id, CivilianReleaseMode.Resume), Is.False,
                "the timeout already spent the one release");

            Step(simulation, 60);
            Assert.That(simulation.HoldTimeoutTotal, Is.EqualTo(1), "one timeout, not one per tick");
        }

        [Test]
        public void HoldingNothingReproducesTheBaselineBehaviourExactly()
        {
            var baseline = NewSimulation(Settings(holdTimeout: 120f, maxHeld: 4), 37);
            var holdSettings = Settings(holdTimeout: 0.5f, maxHeld: 0);
            var withHoldSettings = NewSimulation(holdSettings, 37);

            for (var tick = 0; tick < 300; tick++)
            {
                baseline.Step(Dt, Focus, true, 0.2f);
                withHoldSettings.Step(Dt, Focus, true, 0.2f);

                Assert.That(withHoldSettings.ActiveCount, Is.EqualTo(baseline.ActiveCount), $"tick {tick}");
                Assert.That(withHoldSettings.Civilians.Count, Is.EqualTo(baseline.Civilians.Count));
                for (var i = 0; i < baseline.Civilians.Count; i++)
                {
                    var a = baseline.Civilians[i];
                    var b = withHoldSettings.Civilians[i];
                    Assert.That(b.Id, Is.EqualTo(a.Id));
                    Assert.That(Vector3.Distance(b.Position, a.Position), Is.LessThan(0.000001f), $"tick {tick}");
                    Assert.That(b.Gait, Is.EqualTo(a.Gait));
                    Assert.That(b.HeadingDegrees, Is.EqualTo(a.HeadingDegrees).Within(0.0001f));
                    Assert.That(b.SpeedMetersPerSecond, Is.EqualTo(a.SpeedMetersPerSecond).Within(0.0001f));
                }
            }

            Assert.That(withHoldSettings.SpawnedTotal, Is.EqualTo(baseline.SpawnedTotal));
            Assert.That(withHoldSettings.ReturnedTotal, Is.EqualTo(baseline.ReturnedTotal));
            Assert.That(withHoldSettings.Rejections.ToSummary(), Is.EqualTo(baseline.Rejections.ToSummary()));
            Assert.That(withHoldSettings.HeldCount, Is.EqualTo(0));
        }

        [Test]
        public void HeldWalkerRetainsThreatWhenDialogueEnds()
        {
            var simulation = NewSimulation(Settings(), 41);
            Fill(simulation, 2);
            var civilian = simulation.Civilians[0];
            Assert.That(simulation.TryHold(civilian.Id, EastOf(civilian.Position)), Is.True);

            var policy = new CrowdThreatPolicy();
            var fight = new Vector2(civilian.Position.x + 20f, civilian.Position.z);
            policy.Report(7, fight, 10f, CrowdThreatPolicy.DefaultRadiusMeters);
            policy.Step(simulation, 10f);

            Assert.That(civilian.IsHeld, Is.True);
            Assert.That(civilian.Walker.IsThreatFleeing, Is.True);
            var presence = new CrowdTalkPresence(true, true, true, true, true, true, true, false, false,
                1f, 16f, 0f, 2.25f, civilian.Walker.IsThreatFleeing);
            Assert.That(CrowdTalkPresenceRule.TryEnd(in presence, out var reason, out _), Is.True);
            Assert.That(reason, Is.EqualTo(CrowdTalkEndReason.Danger));

            Assert.That(simulation.Release(civilian.Id, CivilianReleaseMode.Resume), Is.True);
            Assert.That(civilian.IsHeld, Is.False);
            Assert.That(civilian.Walker.IsThreatFleeing, Is.True);
        }
    }
}
