// The shared stealth target pick's pure half: the front cone (+-50 deg from the attacker's facing), the
// angle-weighted score that makes the faced target beat a slightly nearer side target, and the per-frame
// memo the HUD prompt and Direct Control's key press read so they cannot disagree.
using NUnit.Framework;
using Zombera.AI.Perception.Actions;
using Zombera.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class StealthTargetScoringTests
    {
        private static readonly PVec2 Origin = new PVec2(0f, 0f);
        private static readonly PVec2 Ahead = new PVec2(0f, 2f);
        private static readonly PVec2 Behind = new PVec2(0f, -2f);
        private static readonly PVec2 Right = new PVec2(2f, 0f);

        [Test]
        public void TargetStraightAheadIsInTheCone()
        {
            Assert.That(StealthTargetScoring.IsInFrontCone(0f, Origin, Ahead), Is.True);
        }

        [Test]
        public void TargetBehindIsExcluded()
        {
            Assert.That(StealthTargetScoring.IsInFrontCone(0f, Origin, Behind), Is.False);
        }

        [Test]
        public void TargetToTheSideIsExcluded()
        {
            Assert.That(StealthTargetScoring.IsInFrontCone(0f, Origin, Right), Is.False);
        }

        [Test]
        public void ConeEdgeIsInclusiveAtFiftyDegrees()
        {
            var atFiftyDegrees = PVec2.FromYawDegrees(50f) * 2f;

            Assert.That(StealthTargetScoring.FrontConeHalfAngleDegrees, Is.EqualTo(50f));
            Assert.That(StealthTargetScoring.IsInFrontCone(0f, Origin, atFiftyDegrees, 51f), Is.True);
            Assert.That(StealthTargetScoring.IsInFrontCone(0f, Origin, atFiftyDegrees, 49f), Is.False);
        }

        [Test]
        public void ConeFollowsTheAttackersFacing()
        {
            // Facing +X: the old "ahead" point is now 90 deg to the side, the right-hand point is dead ahead.
            Assert.That(StealthTargetScoring.IsInFrontCone(90f, Origin, Ahead), Is.False);
            Assert.That(StealthTargetScoring.IsInFrontCone(90f, Origin, Right), Is.True);
        }

        [Test]
        public void ScoreGrowsWithDistanceAndWithAngle()
        {
            const float half = StealthTargetScoring.FrontConeHalfAngleDegrees;

            Assert.That(StealthTargetScoring.Score(2f, 0f, half), Is.EqualTo(2f).Within(0.0001f));
            Assert.That(StealthTargetScoring.Score(4f, 0f, half), Is.EqualTo(4f).Within(0.0001f));
            Assert.That(StealthTargetScoring.Score(2f, 25f, half), Is.EqualTo(3f).Within(0.0001f));
            Assert.That(StealthTargetScoring.Score(2f, 50f, half), Is.EqualTo(4f).Within(0.0001f));
            Assert.That(StealthTargetScoring.Score(2f, -50f, half), Is.EqualTo(4f).Within(0.0001f));
        }

        [Test]
        public void AngleWeightingPicksTheFacedTargetOverASlightlyNearerSideTarget()
        {
            const float half = StealthTargetScoring.FrontConeHalfAngleDegrees;

            // Faced: 2.0 m dead ahead. Side: 1.7 m at 40 deg off the axis, inside the cone but costs 1.8x.
            Assert.That(StealthTargetScoring.TryScore(0f, Origin, Ahead, half, out var faced), Is.True);
            Assert.That(faced, Is.EqualTo(2f).Within(0.0001f));

            var sidePoint = PVec2.FromYawDegrees(40f) * 1.7f;
            Assert.That(StealthTargetScoring.TryScore(0f, Origin, sidePoint, half, out var side), Is.True);
            Assert.That(side, Is.EqualTo(3.06f).Within(0.001f));
            Assert.That(faced, Is.LessThan(side));
        }

        [Test]
        public void TryScoreRefusesTargetsOutsideTheCone()
        {
            Assert.That(StealthTargetScoring.TryScore(0f, Origin, Behind, out var behind), Is.False);
            Assert.That(behind, Is.EqualTo(float.MaxValue));
            Assert.That(StealthTargetScoring.TryScore(0f, Origin, Right, out var side), Is.False);
            Assert.That(side, Is.EqualTo(float.MaxValue));
        }

        [Test]
        public void DegenerateTargetAtTheAttackerScoresZero()
        {
            Assert.That(StealthTargetScoring.TryScore(0f, Origin, Origin, out var score), Is.True);
            Assert.That(score, Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void NonPositiveHalfAngleRefusesEveryTarget()
        {
            Assert.That(StealthTargetScoring.IsInFrontCone(0f, Origin, Ahead, 0f), Is.False);
            Assert.That(StealthTargetScoring.TryScore(0f, Origin, Ahead, -1f, out _), Is.False);
        }
    }

    [TestFixture]
    public sealed class StealthTargetPickCacheTests
    {
        private const int KindTakedown = 0;
        private const int KindPickpocket = 1;

        [Test]
        public void SameFrameReturnsTheSamePick()
        {
            var cache = new StealthTargetPickCache<string>();
            cache.Store(7, 42, KindTakedown, "zombie");

            Assert.That(cache.TryGet(7, 42, KindTakedown, out var pick), Is.True);
            Assert.That(pick, Is.EqualTo("zombie"));
        }

        [Test]
        public void NextFrameIsNotCached()
        {
            var cache = new StealthTargetPickCache<string>();
            cache.Store(7, 42, KindTakedown, "zombie");

            Assert.That(cache.TryGet(7, 43, KindTakedown, out _), Is.False);
        }

        [Test]
        public void ACachedMissIsRememberedForTheFrame()
        {
            var cache = new StealthTargetPickCache<string>();
            cache.Store(7, 42, KindTakedown, null);

            Assert.That(cache.TryGet(7, 42, KindTakedown, out var pick), Is.True);
            Assert.That(pick, Is.Null);
        }

        [Test]
        public void AttackersAndKindsDoNotShareAnAnswer()
        {
            var cache = new StealthTargetPickCache<string>();
            cache.Store(7, 42, KindTakedown, "unit-7-takedown");
            cache.Store(8, 42, KindTakedown, "unit-8-takedown");
            cache.Store(7, 42, KindPickpocket, "unit-7-pickpocket");

            Assert.That(cache.TryGet(7, 42, KindTakedown, out var a), Is.True);
            Assert.That(cache.TryGet(8, 42, KindTakedown, out var b), Is.True);
            Assert.That(cache.TryGet(7, 42, KindPickpocket, out var c), Is.True);
            Assert.That(a, Is.EqualTo("unit-7-takedown"));
            Assert.That(b, Is.EqualTo("unit-8-takedown"));
            Assert.That(c, Is.EqualTo("unit-7-pickpocket"));
        }

        [Test]
        public void StoreReplacesTheSameKeyInPlace()
        {
            var cache = new StealthTargetPickCache<string>();
            cache.Store(7, 42, KindTakedown, "old");
            cache.Store(7, 43, KindTakedown, "new");

            Assert.That(cache.TryGet(7, 42, KindTakedown, out _), Is.False);
            Assert.That(cache.TryGet(7, 43, KindTakedown, out var pick), Is.True);
            Assert.That(pick, Is.EqualTo("new"));
        }

        [Test]
        public void ClearForgetsEverything()
        {
            var cache = new StealthTargetPickCache<string>();
            cache.Store(7, 42, KindTakedown, "zombie");
            cache.Clear();

            Assert.That(cache.TryGet(7, 42, KindTakedown, out _), Is.False);
        }

        [Test]
        public void CapacityIsBoundedAndStillStores()
        {
            var cache = new StealthTargetPickCache<int>(2);
            cache.Store(1, 5, KindTakedown, 11);
            cache.Store(2, 5, KindTakedown, 22);
            cache.Store(3, 5, KindTakedown, 33);

            Assert.That(cache.TryGet(3, 5, KindTakedown, out var pick), Is.True);
            Assert.That(pick, Is.EqualTo(33));
        }
    }
}
