using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters.DirectControl;

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectControlTargetingTests
    {
        private const float Tolerance = 0.0001f;
        private static readonly Vector3 Origin = Vector3.zero;
        private static readonly Vector3 Forward = new(0f, 0f, 1f);

        private static Vector3 InCone(float degrees, float distance)
        {
            var radians = degrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(radians) * distance, 0f, Mathf.Cos(radians) * distance);
        }

        [Test]
        public void PickTarget_NullList_ReturnsMinusOne()
        {
            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, null, 3f, 70f), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_EmptyList_ReturnsMinusOne()
        {
            IReadOnlyList<Vector3> candidates = Array.Empty<Vector3>();

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_TargetDeadAhead_ReturnsItsIndex()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 0f, 2f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_TargetBehind_ReturnsMinusOne()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 0f, -2f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_TargetBeyondReach_ReturnsMinusOne()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 0f, 3.001f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_TargetExactlyAtReach_IsIncluded()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 0f, 3f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_TargetExactlyAtConeEdge_IsIncluded()
        {
            IReadOnlyList<Vector3> candidates = new[] { InCone(35f, 2f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_TargetJustOutsideCone_IsRejected()
        {
            IReadOnlyList<Vector3> candidates = new[] { InCone(35.5f, 2f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_PrefersSmallerAngleOverCloserDistance()
        {
            IReadOnlyList<Vector3> candidates = new[]
            {
                InCone(5f, 3f),
                InCone(10f, 0.5f)
            };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_EqualAngle_PrefersCloserDistance()
        {
            IReadOnlyList<Vector3> candidates = new[]
            {
                InCone(10f, 2f),
                InCone(10f, 1f)
            };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(1));
        }

        [Test]
        public void PickTarget_DegenerateForward_UsesWorldForward()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 0f, 1f) };

            Assert.That(
                DirectControlTargeting.PickTarget(Origin, Vector3.zero, candidates, 3f, 70f),
                Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_CandidateOnOrigin_IsDeadAhead()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 0f, 0f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_WideCone_AcceptsNinetyDegrees()
        {
            IReadOnlyList<Vector3> candidates = new[] { InCone(90f, 1f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 180f), Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_WideCone_StillRejectsStraightBehind()
        {
            IReadOnlyList<Vector3> candidates = new[] { InCone(180f, 1f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 180f), Is.EqualTo(-1));
        }

        [Test]
        public void PickTarget_VerticalOffsetIsIgnored()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 25f, 2f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 3f, 70f), Is.EqualTo(0));
        }

        [Test]
        public void PickTarget_ZeroReach_RejectsEvenAnOriginTarget()
        {
            IReadOnlyList<Vector3> candidates = new[] { new Vector3(0f, 0f, 0.5f) };

            Assert.That(DirectControlTargeting.PickTarget(Origin, Forward, candidates, 0f, 70f), Is.EqualTo(-1));
        }

        [Test]
        public void EffectiveReach_ConfiguredBelowCombatRange_KeepsConfigured()
        {
            Assert.That(DirectControlTargeting.EffectiveReach(1f, 1.4f), Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void EffectiveReach_ConfiguredAboveCombatRange_ClampsToCombatRange()
        {
            Assert.That(DirectControlTargeting.EffectiveReach(2f, 1.4f), Is.EqualTo(1.4f).Within(Tolerance));
        }

        [Test]
        public void EffectiveReach_EqualValues_ReturnsThatValue()
        {
            Assert.That(DirectControlTargeting.EffectiveReach(1.4f, 1.4f), Is.EqualTo(1.4f).Within(Tolerance));
        }

        [Test]
        public void EffectiveReach_UnknownCombatRange_KeepsConfigured()
        {
            Assert.That(DirectControlTargeting.EffectiveReach(2f, 0f), Is.EqualTo(2f).Within(Tolerance));
        }

        [Test]
        public void EffectiveReach_NegativeCombatRange_KeepsConfigured()
        {
            Assert.That(DirectControlTargeting.EffectiveReach(2f, -1f), Is.EqualTo(2f).Within(Tolerance));
        }

        [Test]
        public void EffectiveReach_NegativeConfigured_ClampsToZero()
        {
            Assert.That(DirectControlTargeting.EffectiveReach(-1f, 1.4f), Is.EqualTo(0f).Within(Tolerance));
        }
    }
}
