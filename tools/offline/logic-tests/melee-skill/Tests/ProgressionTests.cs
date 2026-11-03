using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Logic.MeleeSkill
{
    /// <summary>
    /// PLAN §3 shared eased curve and §8b geometric XP cost: round(339 × 1.072^(L−1)), the documented
    /// cumulative table, and the eight-target anti-farm ring.
    /// </summary>
    [TestFixture]
    public sealed class ProgressionTests
    {
        // ---------- SkillProgressionCurve ----------

        [Test]
        public void Curve_Normalize_MapsLevelsOneToHundredAndClampsOutside()
        {
            Assert.That(SkillProgressionCurve.Normalize(1f), Is.EqualTo(0f));
            Assert.That(SkillProgressionCurve.Normalize(100f), Is.EqualTo(1f));
            Assert.That(SkillProgressionCurve.Normalize(50.5f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(SkillProgressionCurve.Normalize(0f), Is.EqualTo(0f));
            Assert.That(SkillProgressionCurve.Normalize(-100f), Is.EqualTo(0f));
            Assert.That(SkillProgressionCurve.Normalize(101f), Is.EqualTo(1f));
            Assert.That(SkillProgressionCurve.Normalize(float.PositiveInfinity), Is.EqualTo(1f));
        }

        [Test]
        public void Curve_Eased_HasDocumentedEndpointsAndTwoThirdsMidpoint()
        {
            // Curve doc: Eased(1)=0, Eased(100)=1, and log2(3) puts exactly 2/3 at the 50.5 midpoint.
            Approx.Equal(0f, SkillProgressionCurve.Eased(1f));
            Approx.Equal(1f, SkillProgressionCurve.Eased(100f));
            Approx.Equal(2f / 3f, SkillProgressionCurve.Eased(50.5f));
            Approx.Equal(0f, SkillProgressionCurve.Eased(0f));
            Approx.Equal(1f, SkillProgressionCurve.Eased(101f));
            Approx.Equal(1f, SkillProgressionCurve.Eased(1000f));
        }

        [Test]
        public void Curve_Eased_IsMonotonicAndFrontLoaded()
        {
            var previous = -1f;
            for (var level = 1; level <= 100; level++)
            {
                var eased = SkillProgressionCurve.Eased(level);
                Assert.That(eased, Is.GreaterThanOrEqualTo(previous), "level " + level);
                Assert.That(eased, Is.InRange(0f, 1f));
                previous = eased;
            }

            // Front-loaded: more than half of the curve is banked by the halfway level.
            Assert.That(SkillProgressionCurve.Eased(50f), Is.GreaterThan(0.5f));
            // PLAN §3: Eased(50) = .6613.
            Approx.Equal(0.661314f, SkillProgressionCurve.Eased(50f));
        }

        // ---------- SkillXpCost ----------
        // PLAN §8b, 2026-11-03: XpToNext(L) = round(339 × 1.072^(L−1)) for L 1..99, 0 at 100+.

        [TestCase(1, 339)]
        [TestCase(10, 634)]
        [TestCase(25, 1798)]
        [TestCase(50, 10227)]
        [TestCase(75, 58159)]
        [TestCase(99, 308524)]
        [TestCase(100, 0)]
        [TestCase(101, 0)]
        [TestCase(0, 339)]
        [TestCase(-25, 339)]
        public void XpToNext_MatchesDocumentedCurveAndStopsAtMaxLevel(int level, int expected)
        {
            Assert.That(SkillXpCost.XpToNext(level), Is.EqualTo(expected));
        }

        [TestCase(1, 0)]
        [TestCase(10, 4095)]
        [TestCase(25, 20269)]
        [TestCase(50, 137332)]
        [TestCase(75, 803051)]
        [TestCase(100, 4588871)]
        [TestCase(101, 4588871)]
        [TestCase(0, 0)]
        [TestCase(-10, 0)]
        public void CumulativeXp_MatchesDocumentedLevelTableAndClampsAtMax(int level, int expected)
        {
            Assert.That(SkillXpCost.CumulativeXp(level), Is.EqualTo(expected));
        }

        [Test]
        public void CumulativeXp_IsTheSumOfEachLevelsCost()
        {
            var running = 0;
            for (var level = 1; level < SkillXpCost.MaxLevel; level++)
            {
                running += SkillXpCost.XpToNext(level);
                Assert.That(SkillXpCost.CumulativeXp(level + 1), Is.EqualTo(running), "reaching " + (level + 1));
            }

            Assert.That(SkillXpCost.CumulativeXp(100) - SkillXpCost.CumulativeXp(99),
                Is.EqualTo(SkillXpCost.XpToNext(99)));
            Assert.That(SkillXpCost.XpToNext(100), Is.EqualTo(0), "max level has no next cost");
        }

        [TestCase(10, 3f, 1365)]
        [TestCase(25, 3f, 6756)]
        [TestCase(50, 3f, 45777)]
        [TestCase(75, 3f, 267684)]
        [TestCase(100, 3f, 1529624)]
        [TestCase(1, 3f, 0)]
        public void HitsToReach_MatchesDocumentedPureHitTable(int level, float xpPerHit, int expected)
        {
            Assert.That(SkillXpCost.HitsToReach(level, xpPerHit), Is.EqualTo(expected));
        }

        [Test]
        public void HitsToReach_NonPositiveHitValueIsZeroRatherThanDivideByZero()
        {
            Assert.That(SkillXpCost.HitsToReach(100, 0f), Is.EqualTo(0));
            Assert.That(SkillXpCost.HitsToReach(100, -3f), Is.EqualTo(0));
        }

        // ---------- TargetXpFalloff ----------

        [Test]
        public void Falloff_FirstFiveHitsPayDocumentedSharesAndLaterHitsPayNothing()
        {
            var ring = new TargetXpFalloff();
            var expected = new[] { 1f, 0.6f, 0.3f, 0.1f, 0f, 0f, 0f };
            for (var hit = 0; hit < expected.Length; hit++)
            {
                Approx.Equal(expected[hit], ring.NextMultiplier(7, hit), "hit " + (hit + 1));
            }
        }

        [Test]
        public void Falloff_NinetyNinePercentOfIdleDoesNotReset()
        {
            var ring = new TargetXpFalloff();
            Approx.Equal(1f, ring.NextMultiplier(1, 0f));
            Approx.Equal(0.6f, ring.NextMultiplier(1, 10f));
            Approx.Equal(0.3f, ring.NextMultiplier(1, 69.999f));
        }

        [Test]
        public void Falloff_ExactlySixtySecondsIdleResetsTheCount()
        {
            var ring = new TargetXpFalloff();
            Approx.Equal(1f, ring.NextMultiplier(1, 0f));
            Approx.Equal(0.6f, ring.NextMultiplier(1, 30f));
            // PLAN §3: an entry resets after 60 s idle; exactly 60 s is idle.
            Approx.Equal(1f, ring.NextMultiplier(1, 90f));
            Approx.Equal(0.6f, ring.NextMultiplier(1, 91f));
        }

        [Test]
        public void Falloff_TracksEachTargetIndependently()
        {
            var ring = new TargetXpFalloff();
            Approx.Equal(1f, ring.NextMultiplier(11, 0f));
            Approx.Equal(1f, ring.NextMultiplier(22, 0f));
            Approx.Equal(0.6f, ring.NextMultiplier(11, 1f));
            Approx.Equal(0.6f, ring.NextMultiplier(22, 1f));
            Approx.Equal(0.3f, ring.NextMultiplier(11, 2f));
        }

        [Test]
        public void Falloff_NinthDistinctTargetEvictsTheLeastRecentlyUsedEntry()
        {
            var ring = new TargetXpFalloff();
            for (var target = 1; target <= 8; target++)
            {
                Approx.Equal(1f, ring.NextMultiplier(target, target), "target " + target);
            }

            // target 1 is the oldest by last-hit time, so the ninth target evicts it.
            Approx.Equal(1f, ring.NextMultiplier(9, 20f));
            Approx.Equal(1f, ring.NextMultiplier(1, 21f), "evicted target starts over");
            Approx.Equal(0.6f, ring.NextMultiplier(8, 21f), "the newest target survived");
        }

        [Test]
        public void Falloff_FullRingEvictsTheOldestHitNotTheOldestInserted()
        {
            var ring = new TargetXpFalloff();
            for (var target = 1; target <= 8; target++)
            {
                ring.NextMultiplier(target, target);
            }

            // Re-hit target 1 so it becomes the most recent; target 2 is now the least recent.
            Approx.Equal(0.6f, ring.NextMultiplier(1, 20f));
            Approx.Equal(1f, ring.NextMultiplier(9, 21f));
            Approx.Equal(0.3f, ring.NextMultiplier(1, 22f), "target 1 survived");
            Approx.Equal(1f, ring.NextMultiplier(2, 22f), "target 2 was evicted");
        }

        [Test]
        public void Falloff_ResetForgetsEveryTarget()
        {
            var ring = new TargetXpFalloff();
            ring.NextMultiplier(1, 0f);
            ring.NextMultiplier(1, 1f);
            ring.NextMultiplier(2, 2f);
            ring.Reset();
            Approx.Equal(1f, ring.NextMultiplier(1, 3f));
            Approx.Equal(1f, ring.NextMultiplier(2, 3f));
        }
    }
}
