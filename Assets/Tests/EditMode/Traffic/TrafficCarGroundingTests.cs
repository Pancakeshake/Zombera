using NUnit.Framework;
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The four-wheel contact-plane grounding used by the traffic binding: body height on the fitted
    ///     contact plane, pitch/roll from that plane, clamping, and exponential smoothing of the pose.
    /// </summary>
    [TestFixture]
    public sealed class TrafficCarGroundingTests
    {
        private const float Wheelbase = 2.6f;
        private const float Track = 1.56f;
        private const float HalfWheelbase = Wheelbase * 0.5f;
        private const float HalfTrack = Track * 0.5f;

        private static TrafficCarGrounding.Target Target(float frontLeft, float frontRight, float rearLeft,
            float rearRight)
        {
            return TrafficCarGrounding.FromContacts(frontLeft, frontRight, rearLeft, rearRight, Wheelbase, Track);
        }

        /// <summary>World height of a local contact after the body pose has been applied.</summary>
        private static float ContactHeight(in TrafficCarGrounding.State state, float localX, float localZ)
        {
            var rotation = TrafficCarGrounding.Compose(Quaternion.identity, state);
            var offset = rotation * new Vector3(localX, 0f, localZ);
            return state.Y + offset.y;
        }

        [Test]
        public void FlatRoad_IsLevelOnTheContactHeight()
        {
            var target = Target(2f, 2f, 2f, 2f);

            Assert.IsTrue(target.IsValid);
            Assert.AreEqual(2f, target.Y, 0.0001f);
            Assert.AreEqual(0f, target.PitchDegrees, 0.0001f);
            Assert.AreEqual(0f, target.RollDegrees, 0.0001f);
        }

        [Test]
        public void CrownedRoad_LeansOntoTheContactPlaneWithinThreeCentimetres()
        {
            // Left wheels ride the crown, right wheels are further down the fall to the road edge.
            var target = Target(0.12f, 0.08f, 0.12f, 0.08f);

            Assert.AreEqual(0.10f, target.Y, 0.0001f);
            Assert.AreEqual(0f, target.PitchDegrees, 0.0001f);
            Assert.Less(target.RollDegrees, 0f);

            var state = new TrafficCarGrounding.State();
            TrafficCarGrounding.Snap(ref state, target);
            AssertContactGapsWithin(state, 0.001f);
            Assert.AreEqual(0.04f, ContactHeight(state, -HalfTrack, HalfWheelbase) -
                                   ContactHeight(state, HalfTrack, HalfWheelbase), 0.0005f);
        }

        [Test]
        public void SlopedRoad_TracksTheFiveDegreeSlope()
        {
            var rise = Wheelbase * Mathf.Sin(5f * Mathf.Deg2Rad);
            var target = Target(rise, rise, 0f, 0f);

            Assert.AreEqual(5f, target.PitchDegrees, 0.001f);
            Assert.AreEqual(rise * 0.5f, target.Y, 0.0001f);
            Assert.AreEqual(0f, target.RollDegrees, 0.0001f);

            var state = new TrafficCarGrounding.State();
            TrafficCarGrounding.Snap(ref state, target);
            Assert.AreEqual(rise, ContactHeight(state, -HalfTrack, HalfWheelbase), 0.0005f);
            Assert.AreEqual(0f, ContactHeight(state, -HalfTrack, -HalfWheelbase), 0.0005f);
        }

        [Test]
        public void OneWheelOnAKerb_RaisesTheBodyAndLeansTowardThatCorner()
        {
            // Rear-right wheel is up on the 0.15 m kerb; the other three are on the road.
            var target = Target(0f, 0f, 0f, 0.15f);

            Assert.AreEqual(0.0375f, target.Y, 0.0001f);
            Assert.AreEqual(-Mathf.Asin(0.075f / Wheelbase) * Mathf.Rad2Deg, target.PitchDegrees, 0.001f);
            Assert.AreEqual(Mathf.Asin(0.075f / Track) * Mathf.Rad2Deg, target.RollDegrees, 0.001f);
            Assert.Less(target.PitchDegrees, 0f);
            Assert.Greater(target.RollDegrees, 0f);
        }

        [Test]
        public void ExtremeContacts_ClampPitchAndRoll()
        {
            var noseDown = Target(0f, 0f, 10f, 10f);
            Assert.AreEqual(-TrafficCarGrounding.MaxPitchDegrees, noseDown.PitchDegrees, 0.0001f);

            var rightHigh = Target(0f, 10f, 0f, 10f);
            Assert.AreEqual(TrafficCarGrounding.MaxRollDegrees, rightHigh.RollDegrees, 0.0001f);
        }

        [Test]
        public void NonFiniteContact_IsRejectedInsteadOfTeleporting()
        {
            var target = Target(0f, float.NaN, 0f, 0f);

            Assert.IsFalse(target.IsValid);
            var state = new TrafficCarGrounding.State { Y = 3f, Initialized = true };
            TrafficCarGrounding.Smooth(ref state, target, 1f / 60f, 0.15f);
            Assert.AreEqual(3f, state.Y, 0.0001f);
        }

        [Test]
        public void Smoothing_ConvergesWithoutOneStepJumping()
        {
            var start = Target(0f, 0f, 0f, 0f);
            var target = Target(1f, 1f, 1f, 1f);
            var state = new TrafficCarGrounding.State();
            TrafficCarGrounding.Snap(ref state, start);

            TrafficCarGrounding.Smooth(ref state, target, 0.25f, TrafficCarGrounding.DefaultSmoothingSeconds);
            Assert.Greater(state.Y, 0f);
            Assert.Less(state.Y, target.Y);
            Assert.Less(state.Y - start.Y, 0.9f * (target.Y - start.Y));

            for (var i = 0; i < 120; i++)
                TrafficCarGrounding.Smooth(ref state, target, 1f / 60f,
                    TrafficCarGrounding.DefaultSmoothingSeconds);
            Assert.AreEqual(target.Y, state.Y, 0.001f);
            Assert.AreEqual(target.PitchDegrees, state.PitchDegrees, 0.01f);
            Assert.AreEqual(target.RollDegrees, state.RollDegrees, 0.01f);
        }

        [Test]
        public void Compose_KeepsTravelYawAndAppliesTheLean()
        {
            var halfYaw = Mathf.Atan2(1f, 1f) * 0.5f;
            var yaw = new Quaternion(0f, Mathf.Sin(halfYaw), 0f, Mathf.Cos(halfYaw));
            var level = new TrafficCarGrounding.State();
            var levelForward = TrafficCarGrounding.Compose(yaw, level) * Vector3.forward;
            Assert.AreEqual((yaw * Vector3.forward).x, levelForward.x, 0.0001f);
            Assert.AreEqual((yaw * Vector3.forward).z, levelForward.z, 0.0001f);

            var pitched = new TrafficCarGrounding.State { PitchDegrees = 5f, Initialized = true };
            var forward = TrafficCarGrounding.Compose(yaw, pitched) * Vector3.forward;
            Assert.AreEqual(Mathf.Sin(5f * Mathf.Deg2Rad), forward.y, 0.0005f);
        }

        private static void AssertContactGapsWithin(in TrafficCarGrounding.State state, float tolerance)
        {
            var heights = new[]
            {
                ContactHeight(state, -HalfTrack, HalfWheelbase),
                ContactHeight(state, HalfTrack, HalfWheelbase),
                ContactHeight(state, -HalfTrack, -HalfWheelbase),
                ContactHeight(state, HalfTrack, -HalfWheelbase)
            };
            var surfaces = new[] { 0.12f, 0.08f, 0.12f, 0.08f };
            for (var i = 0; i < heights.Length; i++)
            {
                var gap = Mathf.Abs(heights[i] - surfaces[i]);
                Assert.LessOrEqual(gap, tolerance);
            }
        }
    }
}
