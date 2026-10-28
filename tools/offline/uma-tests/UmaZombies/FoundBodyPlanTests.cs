// Offline tests for the pure found-body plan: determinism, 0.5 m quantisation, the 60/40 rise mix,
// death pose 1..3, yaw in [0, 360) and the wake-delay bounds. No Unity runtime is touched.

using NUnit.Framework;
using UnityEngine;
using Zombera.AI.Turning;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class FoundBodyPlanTests
    {
        [Test]
        public void Roll_IsDeterministicForSeedAndPosition()
        {
            var position = new Vector3(12.25f, 3.5f, -40.75f);

            FoundBodyPlan.Roll(4242, position, out var firstRise, out var firstPose, out var firstYaw);
            FoundBodyPlan.Roll(4242, position, out var secondRise, out var secondPose, out var secondYaw);

            Assert.That(secondRise, Is.EqualTo(firstRise));
            Assert.That(secondPose, Is.EqualTo(firstPose));
            Assert.That(secondYaw, Is.EqualTo(firstYaw));
        }

        [Test]
        public void Roll_DifferentSeeds_DoNotAllCollapseToTheSamePlan()
        {
            var position = new Vector3(1f, 0f, 1f);
            var sawRise = false;
            var sawStay = false;

            for (var seed = 0; seed < 64; seed++)
            {
                FoundBodyPlan.Roll(seed, position, out var willRise, out _, out _);
                if (willRise) sawRise = true;
                else sawStay = true;
            }

            Assert.That(sawRise && sawStay, Is.True, "64 seeds produced one rise outcome only.");
        }

        [Test]
        public void Roll_WithinTheSameHalfMetreCell_IsIdentical()
        {
            // Both positions quantise to (20.0, 1.0, -8.0): 40, 2, -16 half-metres.
            var basePosition = new Vector3(20f, 1f, -8f);
            var nudged = basePosition + new Vector3(0.2f, 0.2f, 0.2f);

            FoundBodyPlan.Roll(7, basePosition, out var baseRise, out var basePose, out var baseYaw);
            FoundBodyPlan.Roll(7, nudged, out var nudgedRise, out var nudgedPose, out var nudgedYaw);

            Assert.That(nudgedRise, Is.EqualTo(baseRise));
            Assert.That(nudgedPose, Is.EqualTo(basePose));
            Assert.That(nudgedYaw, Is.EqualTo(baseYaw));
        }

        [Test]
        public void Roll_SixtyPercentRiseOverTenThousandPositions()
        {
            const int count = 10000;
            var risen = 0;

            for (var i = 0; i < count; i++)
            {
                var position = new Vector3((i % 100) * 0.5f, 0f, (i / 100) * 0.5f);
                FoundBodyPlan.Roll(20261027, position, 0.6f, out var willRise, out _, out _);
                if (willRise) risen++;
            }

            var fraction = risen / (double)count;
            Assert.That(fraction, Is.EqualTo(0.6).Within(0.03), "rise fraction was " + fraction);
        }

        [Test]
        public void Roll_RiseFractionZero_NeverRises_One_AlwaysRises()
        {
            for (var i = 0; i < 500; i++)
            {
                var position = new Vector3(i * 0.5f, 0f, -i * 0.5f);

                FoundBodyPlan.Roll(99, position, 0f, out var never, out _, out _);
                FoundBodyPlan.Roll(99, position, 1f, out var always, out _, out _);

                Assert.That(never, Is.False, "riseFraction 0 rose at position " + position);
                Assert.That(always, Is.True, "riseFraction 1 stayed down at position " + position);
            }
        }

        [Test]
        public void Roll_PoseIsOneToThree_AndAllThreeAppear()
        {
            var seen = new int[4];

            for (var i = 0; i < 3000; i++)
            {
                var position = new Vector3(i * 1.5f, i * 0.25f, -i * 0.75f);
                FoundBodyPlan.Roll(11, position, out _, out var deathPose, out _);

                Assert.That(deathPose, Is.InRange(1, 3));
                seen[deathPose]++;
            }

            Assert.That(seen[1], Is.GreaterThan(0));
            Assert.That(seen[2], Is.GreaterThan(0));
            Assert.That(seen[3], Is.GreaterThan(0));
        }

        [Test]
        public void Roll_YawIsInZeroToThreeSixtyDegrees()
        {
            for (var i = 0; i < 3000; i++)
            {
                var position = new Vector3(-i * 0.5f, 0f, i * 2.25f);
                FoundBodyPlan.Roll(5, position, out _, out _, out var yawDegrees);

                Assert.That(yawDegrees, Is.GreaterThanOrEqualTo(0f));
                Assert.That(yawDegrees, Is.LessThan(360f));
            }
        }

        [Test]
        public void WakeDelay_StaysWithinItsBounds()
        {
            for (var i = 0; i < 10000; i++)
            {
                var position = new Vector3(i * 0.5f, 0f, (i % 250) * 0.5f);
                var delay = FoundBodyPlan.WakeDelay(12345, position, 1f, 4f);

                Assert.That(delay, Is.InRange(1f, 4f));
            }
        }

        [Test]
        public void WakeDelay_ReversedBounds_AreSwapped()
        {
            var position = new Vector3(3f, 0f, -3f);

            var delay = FoundBodyPlan.WakeDelay(1, position, 8f, 2f);

            Assert.That(delay, Is.InRange(2f, 8f));
        }

        [Test]
        public void WakeDelay_IsDeterministicForSeedAndPosition()
        {
            var position = new Vector3(-17.5f, 4f, 23.25f);

            var first = FoundBodyPlan.WakeDelay(88, position, 1f, 4f);
            var second = FoundBodyPlan.WakeDelay(88, position, 1f, 4f);

            Assert.That(second, Is.EqualTo(first));
        }
    }
}
