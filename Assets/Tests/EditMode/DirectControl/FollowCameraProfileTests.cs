// Scope: offline tests for follow-camera profile clamping.

#region

using NUnit.Framework;
using Zombera.Characters;

#endregion

namespace Zombera.Tests.DirectControl
{
    public sealed class FollowCameraProfileTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void Constructor_ClampsBelowMinimums()
        {
            var profile = new FollowCameraProfile(0f, -1f, 0f);

            Assert.That(profile.Distance, Is.EqualTo(0.01f).Within(Tolerance));
            Assert.That(profile.SmoothSpeed, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(profile.FocusSmoothTime, Is.EqualTo(0.01f).Within(Tolerance));
        }

        [Test]
        public void Constructor_NaN_ClampsToMinimums()
        {
            var profile = new FollowCameraProfile(float.NaN, float.NaN, float.NaN);

            Assert.That(profile.Distance, Is.EqualTo(0.01f).Within(Tolerance));
            Assert.That(profile.SmoothSpeed, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(profile.FocusSmoothTime, Is.EqualTo(0.01f).Within(Tolerance));
        }

        [Test]
        public void Constructor_NormalValues_PassThrough()
        {
            var profile = new FollowCameraProfile(9f, 6f, 0.2f);

            Assert.That(profile.Distance, Is.EqualTo(9f).Within(Tolerance));
            Assert.That(profile.SmoothSpeed, Is.EqualTo(6f).Within(Tolerance));
            Assert.That(profile.FocusSmoothTime, Is.EqualTo(0.2f).Within(Tolerance));
        }
    }
}
