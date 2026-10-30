// RaidTargetRules: nearest/alive/inside-radius selection, hp-fraction tie-break, §7A.3 timeout.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class RaidsTargetRulesTests
    {
        private readonly RaidTuning _tuning = RaidTuning.CreateDefault();
        private static readonly Vec3 Origin = Vec3.Zero;
        private static readonly Vec3 BaseCentre = Vec3.Zero;

        [Test]
        public void PickTarget_ChoosesNearestAliveCandidateInsideRadius()
        {
            var candidates = new[]
            {
                new RaidTargetCandidate(7, new Vec3(5f, 0f, 0f), 100f, 100f, false),
                new RaidTargetCandidate(3, new Vec3(8f, 0f, 0f), 100f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(7));
        }

        [Test]
        public void PickTarget_SkipsBrokenCandidateEvenWhenItIsNearest()
        {
            var candidates = new[]
            {
                new RaidTargetCandidate(1, new Vec3(1f, 0f, 0f), 0f, 100f, true),
                new RaidTargetCandidate(2, new Vec3(4f, 0f, 0f), 100f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(2));
        }

        [Test]
        public void PickTarget_ReturnsMinusOne_WhenTheOnlyAliveCandidateIsOutsideRadius()
        {
            var candidates = new[]
            {
                new RaidTargetCandidate(1, new Vec3(20f, 0f, 0f), 100f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_TieOnDistance_PrefersLowerHpFraction_OneFifthOverFourFifths()
        {
            // Both are exactly 10 m from `from`: the 20/100 wall is finished before the 80/100 wall.
            var candidates = new[]
            {
                new RaidTargetCandidate(1, new Vec3(10f, 0f, 0f), 80f, 100f, false),
                new RaidTargetCandidate(2, new Vec3(-10f, 0f, 0f), 20f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(2));
        }

        [Test]
        public void PickTarget_TieOnDistanceAndFraction_KeepsTheFirstCandidate()
        {
            var candidates = new[]
            {
                new RaidTargetCandidate(4, new Vec3(10f, 0f, 0f), 50f, 100f, false),
                new RaidTargetCandidate(9, new Vec3(-10f, 0f, 0f), 50f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(4));
        }

        [Test]
        public void PickTarget_ReturnsMinusOne_ForAnEmptyList()
        {
            Assert.That(
                RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, ReadOnlySpan<RaidTargetCandidate>.Empty),
                Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_ReturnsMinusOne_WhenEveryCandidateIsBroken()
        {
            var candidates = new[]
            {
                new RaidTargetCandidate(1, new Vec3(1f, 0f, 0f), 0f, 100f, true),
                new RaidTargetCandidate(2, new Vec3(2f, 0f, 0f), 0f, 100f, true)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_ReturnsMinusOne_WhenEveryCandidateIsOutsideRadius()
        {
            var candidates = new[]
            {
                new RaidTargetCandidate(1, new Vec3(11f, 0f, 0f), 50f, 100f, false),
                new RaidTargetCandidate(2, new Vec3(0f, 0f, -11f), 50f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_IgnoresY_DistanceIsMeasuredInXZ()
        {
            // Candidate 1 has Y=100 but the same XZ distance; candidate 2 wins on hp fraction only
            // because the Y term is ignored (otherwise 1 would be ~100 m away and automatically lose).
            var candidates = new[]
            {
                new RaidTargetCandidate(1, new Vec3(10f, 100f, 0f), 100f, 100f, false),
                new RaidTargetCandidate(2, new Vec3(-10f, 0f, 0f), 50f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(Origin, BaseCentre, 10f, candidates), Is.EqualTo(2));
        }

        [Test]
        public void PickTarget_RadiusIsMeasuredFromBaseCentre_NotFromTheRaider()
        {
            var from = new Vec3(100f, 0f, 0f);
            var candidates = new[]
            {
                new RaidTargetCandidate(6, new Vec3(9f, 0f, 0f), 100f, 100f, false)
            };

            Assert.That(RaidTargetRules.PickTarget(from, BaseCentre, 10f, candidates), Is.EqualTo(6));
        }

        [Test]
        public void ShouldGiveUp_AtTwoGameHours_7200Seconds_IsTrue()
        {
            Assert.That(RaidTargetRules.ShouldGiveUp(7200f, _tuning), Is.True);
        }

        [Test]
        public void ShouldGiveUp_OneSecondBeforeTwoHours_IsFalse()
        {
            Assert.That(RaidTargetRules.ShouldGiveUp(7199f, _tuning), Is.False);
        }

        [Test]
        public void ShouldGiveUp_NegativeProgress_IsFalse()
        {
            Assert.That(RaidTargetRules.ShouldGiveUp(-1f, _tuning), Is.False);
        }

        [Test]
        public void IsAtWall_TrueOnlyWhenTheLastCornerIsInsideTheFootprint()
        {
            Assert.That(RaidTargetRules.IsAtWall(true), Is.True);
            Assert.That(RaidTargetRules.IsAtWall(false), Is.False);
        }
    }
}
