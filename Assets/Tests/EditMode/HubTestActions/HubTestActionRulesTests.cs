using System;
using NUnit.Framework;
using Zombera.Editor;

namespace Zombera.Tests.HubTestActions
{
    public sealed class HubTestActionRulesTests
    {
        [Test]
        public void GateReason_PlayingWithManagerAndPlayingState_Allows()
        {
            Assert.That(HubTestActionRules.GateReason(true, true, "Playing"), Is.Null);
        }

        [Test]
        public void GateReason_NotPlaying_AsksForPlayMode()
        {
            Assert.That(
                HubTestActionRules.GateReason(false, true, "Playing"),
                Is.EqualTo("Enter Play mode"));
        }

        [Test]
        public void GateReason_MissingManager_ReportsIt()
        {
            Assert.That(
                HubTestActionRules.GateReason(true, false, "Playing"),
                Is.EqualTo("GameManager missing"));
        }

        [Test]
        public void GateReason_NonPlayingState_NamesStateAndWait()
        {
            var reason = HubTestActionRules.GateReason(true, true, "LoadingWorld");

            Assert.That(reason, Does.Contain("LoadingWorld"));
            Assert.That(reason, Does.Contain("wait for Playing"));
        }

        [Test]
        public void GateReason_UnknownState_ReportsUnknown()
        {
            Assert.That(
                HubTestActionRules.GateReason(true, true, null),
                Does.Contain("unknown"));
        }

        [Test]
        public void RingOffset_IsDeterministic()
        {
            var first = HubTestActionRules.RingOffset(3, 10, 4f, 8f);
            var second = HubTestActionRules.RingOffset(3, 10, 4f, 8f);

            Assert.That(first, Is.EqualTo(second));
        }

        [Test]
        public void RingOffset_StaysBetweenMinAndMaxRadius()
        {
            for (var i = 0; i < 10; i++)
            {
                var offset = HubTestActionRules.RingOffset(i, 10, 4f, 8f);
                var radius = Math.Sqrt(offset.x * offset.x + offset.z * offset.z);

                Assert.That(radius, Is.GreaterThanOrEqualTo(4f - 0.001f));
                Assert.That(radius, Is.LessThanOrEqualTo(8f + 0.001f));
            }
        }

        [Test]
        public void RingOffset_AlternatesInnerAndOuterRadius()
        {
            var first = HubTestActionRules.RingOffset(0, 10, 4f, 8f);
            var second = HubTestActionRules.RingOffset(1, 10, 4f, 8f);

            Assert.That(Math.Sqrt(first.x * first.x + first.z * first.z), Is.EqualTo(4f).Within(0.001f));
            Assert.That(Math.Sqrt(second.x * second.x + second.z * second.z), Is.EqualTo(8f).Within(0.001f));
        }

        [Test]
        public void RingOffset_CountOne_LandsOnInnerRadiusAtZeroAngle()
        {
            var offset = HubTestActionRules.RingOffset(0, 1, 4f, 8f);

            Assert.That(offset.x, Is.EqualTo(4f).Within(0.001f));
            Assert.That(offset.z, Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void PickGunIds_DedupesSortsAndCaps()
        {
            var ids = HubTestActionRules.PickGunIds(
                new[] { "c", "a", "c", "b", "d" },
                3);

            Assert.That(ids, Is.EqualTo(new[] { "a", "b", "c" }));
        }

        [Test]
        public void PickGunIds_FiltersEmptyAndWhitespace()
        {
            var ids = HubTestActionRules.PickGunIds(
                new[] { "", " ", null, "glock", "rifle" },
                4);

            Assert.That(ids, Is.EqualTo(new[] { "glock", "rifle" }));
        }

        [Test]
        public void PickGunIds_NullInputOrZeroCap_ReturnsEmpty()
        {
            Assert.That(HubTestActionRules.PickGunIds(null, 4), Is.Empty);
            Assert.That(HubTestActionRules.PickGunIds(new[] { "glock" }, 0), Is.Empty);
        }

        [Test]
        public void TargetReserve_KeepsHigherCurrent()
        {
            Assert.That(HubTestActionRules.TargetReserve(500, 120), Is.EqualTo(500));
        }

        [Test]
        public void TargetReserve_UsesFloorWhenCurrentIsLower()
        {
            Assert.That(HubTestActionRules.TargetReserve(5, 120), Is.EqualTo(120));
        }

        [Test]
        public void TargetReserve_ClampsNegativeInputsToZero()
        {
            Assert.That(HubTestActionRules.TargetReserve(-3, -9), Is.EqualTo(0));
        }

        [Test]
        public void FormatResult_UsesPrefixAndQuotesSpacedValues()
        {
            var line = HubTestActionRules.FormatResult(
                "spawn-zombies",
                ("reason", "no player"));

            Assert.That(line, Is.EqualTo("[HubTestActions] spawn-zombies reason=\"no player\""));
        }

        [Test]
        public void AddHours_RollsIntoNextDay()
        {
            var rolled = HubTestActionRules.AddHours(3, 22f, 3f);

            Assert.That(rolled.day, Is.EqualTo(4));
            Assert.That(rolled.hour, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void AddHours_NoRollover_KeepsDay()
        {
            var rolled = HubTestActionRules.AddHours(2, 6f, 3f);

            Assert.That(rolled.day, Is.EqualTo(2));
            Assert.That(rolled.hour, Is.EqualTo(9f).Within(0.001f));
        }

        [Test]
        public void AddHours_RollsBackwards()
        {
            var rolled = HubTestActionRules.AddHours(3, 1f, -2f);

            Assert.That(rolled.day, Is.EqualTo(2));
            Assert.That(rolled.hour, Is.EqualTo(23f).Within(0.001f));
        }

        [Test]
        public void AddHours_ClampsDayToOne()
        {
            var rolled = HubTestActionRules.AddHours(1, 0f, -3f);

            Assert.That(rolled.day, Is.EqualTo(1));
            Assert.That(rolled.hour, Is.EqualTo(21f).Within(0.001f));
        }

        [Test]
        public void ClampWantedStars_AddsDelta()
        {
            Assert.That(HubTestActionRules.ClampWantedStars(2, 1, 5), Is.EqualTo(3));
        }

        [Test]
        public void ClampWantedStars_ClampsToMaxAndZero()
        {
            Assert.That(HubTestActionRules.ClampWantedStars(5, 1, 5), Is.EqualTo(5));
            Assert.That(HubTestActionRules.ClampWantedStars(0, -1, 5), Is.EqualTo(0));
            Assert.That(HubTestActionRules.ClampWantedStars(7, 0, 5), Is.EqualTo(5));
        }

        [Test]
        public void NearestIndex_PicksSmallestWithinRadius()
        {
            var distances = new[] { 9f, 4f, 16f };

            Assert.That(HubTestActionRules.NearestIndex(distances, 25f), Is.EqualTo(1));
        }

        [Test]
        public void NearestIndex_ReturnsMinusOneWhenNothingQualifies()
        {
            Assert.That(HubTestActionRules.NearestIndex(new[] { 9f, 4f }, 3f), Is.EqualTo(-1));
            Assert.That(HubTestActionRules.NearestIndex(null, 100f), Is.EqualTo(-1));
        }

        [Test]
        public void SpawnCandidate_IsDeterministic()
        {
            var first = HubTestActionRules.SpawnCandidate(17);
            var second = HubTestActionRules.SpawnCandidate(17);

            Assert.That(first, Is.EqualTo(second));
        }

        [Test]
        public void SpawnCandidate_AttemptZeroIsRadiusSix()
        {
            var offset = HubTestActionRules.SpawnCandidate(0);
            var radius = Math.Sqrt(offset.x * offset.x + offset.z * offset.z);

            Assert.That(radius, Is.EqualTo(6f).Within(0.001f));
        }

        [Test]
        public void SpawnCandidate_AttemptTwelveIsRadiusTen()
        {
            var offset = HubTestActionRules.SpawnCandidate(12);
            var radius = Math.Sqrt(offset.x * offset.x + offset.z * offset.z);

            Assert.That(radius, Is.EqualTo(10f).Within(0.001f));
        }

        [Test]
        public void SpawnCandidate_AttemptFiftyNineIsRadiusTwentyFour()
        {
            var offset = HubTestActionRules.SpawnCandidate(59);
            var radius = Math.Sqrt(offset.x * offset.x + offset.z * offset.z);

            Assert.That(radius, Is.EqualTo(24f).Within(0.001f));
        }

        [Test]
        public void SpawnCandidate_AttemptBeyondLastClampsToCandidateFiftyNine()
        {
            var last = HubTestActionRules.SpawnCandidate(59);
            var beyond = HubTestActionRules.SpawnCandidate(60);

            Assert.That(beyond, Is.EqualTo(last));
        }
    }
}
