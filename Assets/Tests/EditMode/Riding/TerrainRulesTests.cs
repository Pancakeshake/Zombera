// TerrainRules tests: block order, inclusive limits and the linear slope/water speed falloff.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class TerrainRulesTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();

        [Test]
        public void NoGround_BlocksBeforeEveryOtherFeature()
        {
            var sample = new TerrainSample
            {
                GroundKnown = false,
                InsideBuilding = true,
                ObstacleBlocked = true,
                TreeBlocked = true,
                WaterDepth = 5f,
                SlopeDegrees = 90f
            };

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            AssertBlocked(verdict, BlockReason.NoGround);
        }

        [Test]
        public void Building_BlocksBeforeObstacleTreeWaterAndSlope()
        {
            var sample = AllBlocking();
            sample.InsideBuilding = true;

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            AssertBlocked(verdict, BlockReason.Building);
        }

        [Test]
        public void Obstacle_BlocksBeforeTreeWaterAndSlope()
        {
            var sample = AllBlocking();

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            AssertBlocked(verdict, BlockReason.Obstacle);
        }

        [Test]
        public void Tree_BlocksBeforeWaterAndSlope()
        {
            var sample = AllBlocking();
            sample.ObstacleBlocked = false;

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            AssertBlocked(verdict, BlockReason.Tree);
        }

        [Test]
        public void Water_BlocksBeforeSlope()
        {
            var sample = AllBlocking();
            sample.ObstacleBlocked = false;
            sample.TreeBlocked = false;

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            AssertBlocked(verdict, BlockReason.Water);
        }

        [Test]
        public void SlopeJustOverTheLimit_Blocks()
        {
            var sample = Ground(38.001f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            AssertBlocked(verdict, BlockReason.Slope);
        }

        [Test]
        public void SlopeExactlyOnTheLimit_IsAllowedAtTheMinimumMultiplier()
        {
            var sample = Ground(38f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.Blocked, Is.False);
            Assert.That(verdict.Reason, Is.EqualTo(BlockReason.None));
            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(0.35f).Within(1e-5f));
        }

        [Test]
        public void SlopeAtTheSlowFrom_KeepsFullSpeed()
        {
            var sample = Ground(20f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void SlopeBelowTheSlowFrom_KeepsFullSpeed()
        {
            var sample = Ground(19.9f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void SlopeMidway_InterpolatesLinearly()
        {
            var sample = Ground(29f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(0.675f).Within(1e-5f));
        }

        [Test]
        public void NegativeSlope_UsesTheAbsoluteAngle()
        {
            var sample = Ground(-29f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(0.675f).Within(1e-5f));
        }

        [Test]
        public void WaterExactlyOnTheLimit_IsAllowedAtTheMinimumMultiplier()
        {
            var sample = Ground(0f, 1.2f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.Blocked, Is.False);
            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(0.4f).Within(1e-5f));
        }

        [Test]
        public void WaterJustOverTheLimit_Blocks()
        {
            var sample = Ground(0f, 1.2001f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            AssertBlocked(verdict, BlockReason.Water);
        }

        [Test]
        public void WaterAtTheSlowFrom_KeepsFullSpeed()
        {
            var sample = Ground(0f, 0.5f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void WaterMidway_InterpolatesLinearly()
        {
            var sample = Ground(0f, 0.85f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(0.7f).Within(1e-5f));
        }

        [Test]
        public void NegativeWaterDepth_IsTreatedAsDry()
        {
            var sample = Ground(0f, -2f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void SlopeAndWaterMultipliers_Multiply()
        {
            var sample = Ground(29f, 0.85f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(0.675f * 0.7f).Within(1e-5f));
        }

        [Test]
        public void OpenGround_IsFullSpeedAndUnblocked()
        {
            var sample = Ground(0f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, _tuning);

            Assert.That(verdict.Blocked, Is.False);
            Assert.That(verdict.Reason, Is.EqualTo(BlockReason.None));
            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(1f));
        }

        [Test]
        public void NullTuning_BlocksAsNoGround()
        {
            var sample = Ground(0f, 0f);

            var verdict = TerrainRules.Evaluate(in sample, null);

            AssertBlocked(verdict, BlockReason.NoGround);
        }

        private static TerrainSample Ground(float slopeDegrees, float waterDepth)
        {
            return new TerrainSample
            {
                GroundKnown = true,
                SlopeDegrees = slopeDegrees,
                WaterDepth = waterDepth
            };
        }

        private static TerrainSample AllBlocking()
        {
            return new TerrainSample
            {
                GroundKnown = true,
                InsideBuilding = false,
                ObstacleBlocked = true,
                TreeBlocked = true,
                WaterDepth = 5f,
                SlopeDegrees = 90f
            };
        }

        private static void AssertBlocked(TerrainVerdict verdict, BlockReason reason)
        {
            Assert.That(verdict.Blocked, Is.True);
            Assert.That(verdict.Reason, Is.EqualTo(reason));
            Assert.That(verdict.SpeedMultiplier, Is.EqualTo(0f));
        }
    }
}
