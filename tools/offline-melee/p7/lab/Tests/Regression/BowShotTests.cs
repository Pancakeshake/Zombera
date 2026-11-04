// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\BowShotTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using NUnit.Framework;
using Zombera.Combat;
using Zombera.Data;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Brief 17 proofs: the distance band picks the user-picked impact frame, the arrow leaves on release
    ///     frame 8, the pure ballistic solve lands at the impact time, and the release gate cancels invalid shots.
    /// </summary>
    [TestFixture]
    public sealed class BowShotTests
    {
        private const float Fps = 30f;
        private const float Dt = 1f / 60f;
        private const float Gravity = 9.81f;
        private const float GravityScale = 1.35f;

        [Test]
        [Category("Bow")]
        public void Bow_Bands_IncludeTheirUpperBoundary()
        {
            var tuning = BowShotTuning.Defaults;

            Assert.That(BowShotTiming.ResolveBand(5f, 10f, 25f), Is.EqualTo(BowShotBand.Close), "5 m is close");
            Assert.That(BowShotTiming.ResolveBand(10f, 10f, 25f), Is.EqualTo(BowShotBand.Close),
                "10.0 must be close (inclusive)");
            Assert.That(BowShotTiming.ResolveBand(10.01f, 10f, 25f), Is.EqualTo(BowShotBand.Medium),
                "10.01 must be medium");
            Assert.That(BowShotTiming.ResolveBand(18f, 10f, 25f), Is.EqualTo(BowShotBand.Medium), "18 m is medium");
            Assert.That(BowShotTiming.ResolveBand(25f, 10f, 25f), Is.EqualTo(BowShotBand.Medium),
                "25.0 must be medium (inclusive)");
            Assert.That(BowShotTiming.ResolveBand(25.01f, 10f, 25f), Is.EqualTo(BowShotBand.Far),
                "25.01 must be far");
            Assert.That(BowShotTiming.ResolveBand(40f, 10f, 25f), Is.EqualTo(BowShotBand.Far), "40 m is far");
            Assert.That(tuning.CloseRangeMaxMeters, Is.EqualTo(10f), "default close band");
            Assert.That(tuning.MediumRangeMaxMeters, Is.EqualTo(25f), "default medium band");
        }

        [Test]
        [Category("Bow")]
        public void Bow_ReleaseFrame_IsFrame8Of30()
        {
            var tuning = BowShotTuning.Defaults;
            const float triggerTime = 100f;

            Assert.That(tuning.ReleaseFrame, Is.EqualTo(8), "default release frame");
            Assert.That(tuning.AnimationFps, Is.EqualTo(30), "default fps");
            Assert.That(BowShotTiming.ResolveReleaseSeconds(tuning), Is.EqualTo(8f / Fps).Within(1e-6f),
                "release seconds");

            var pending = new BowShotPending();
            pending.Arm(triggerTime + BowShotTiming.ResolveReleaseSeconds(tuning));

            Assert.That(pending.IsDue(triggerTime), Is.False, "must NOT spawn at the trigger");
            Assert.That(pending.IsDue(triggerTime + 7f / Fps), Is.False, "must NOT spawn on frame 7");
            Assert.That(pending.IsDue(triggerTime + 8f / Fps), Is.True, "spawns on frame 8");
            Assert.That(pending.TryConsume(triggerTime + 8f / Fps), Is.True, "first consume fires");
            Assert.That(pending.TryConsume(triggerTime + 8f / Fps), Is.False, "second consume is idempotent");
        }

        [Test]
        [Category("Bow")]
        public void Bow_ImpactFrames_Are9_12_16_For5_18_40()
        {
            var tuning = BowShotTuning.Defaults;
            var cases = new (float Distance, int ImpactFrame)[]
            {
                (5f, 9), (18f, 12), (40f, 16)
            };

            foreach (var (distance, impactFrame) in cases)
            {
                var band = BowShotTiming.ResolveBand(distance, tuning.CloseRangeMaxMeters,
                    tuning.MediumRangeMaxMeters);
                Assert.That(BowShotTiming.ResolveImpactFrame(tuning, band), Is.EqualTo(impactFrame),
                    $"{distance} m impact frame");
                Assert.That(BowShotTiming.ResolveFlightSeconds(distance, tuning),
                    Is.EqualTo((impactFrame - 8) / Fps).Within(1e-6f), $"{distance} m flight seconds");
                Assert.That(BowShotTiming.ResolveImpactSeconds(distance, tuning),
                    Is.EqualTo(impactFrame / Fps).Within(1e-6f), $"{distance} m impact seconds");
            }
        }

        [Test]
        [Category("Bow")]
        public void Bow_BallisticSolve_LandsAtImpactTime()
        {
            var tuning = BowShotTuning.Defaults;
            var distances = new[] { 5f, 18f, 40f };

            foreach (var distance in distances)
            {
                var flight = BowShotTiming.ResolveFlightSeconds(distance, tuning);
                Assert.That(flight, Is.GreaterThan(0f));

                var speed = BowShotTiming.ResolvePlanarSpeed(distance, flight);
                var vertical = BowShotTiming.ResolveVerticalLaunchVelocity(0f, Gravity, GravityScale, flight);

                // The same semi-implicit step Projectile.Update runs under the override.
                var x = 0f;
                var y = 0f;
                var t = 0f;
                while (t < flight - 1e-6f)
                {
                    vertical += -Gravity * GravityScale * Dt;
                    x += speed * Dt;
                    y += vertical * Dt;
                    t += Dt;
                }

                var oneFrameOfTravel = speed / Fps;
                Assert.That(x, Is.EqualTo(distance).Within(oneFrameOfTravel),
                    $"{distance} m: planar landing after {t:0.0000}s");
                Assert.That(y, Is.EqualTo(0f).Within(0.15f), $"{distance} m: vertical landing");
                Assert.That(t, Is.EqualTo(flight).Within(1f / Fps),
                    $"{distance} m: integrated time vs flight");
            }
        }

        [Test]
        [Category("Bow")]
        public void Bow_ReleaseGate_CancelsDeadTargetUnequippedOrDeadOwner()
        {
            Assert.That(BowShotTiming.CanRelease(true, true, true), Is.True, "valid shot releases");
            Assert.That(BowShotTiming.CanRelease(false, true, true), Is.False, "dead target cancels");
            Assert.That(BowShotTiming.CanRelease(true, false, true), Is.False, "swapped/unequipped weapon cancels");
            Assert.That(BowShotTiming.CanRelease(true, true, false), Is.False, "dead owner cancels");

            var pending = new BowShotPending();
            pending.Arm(5f);
            pending.Cancel();
            Assert.That(pending.IsDue(10f), Is.False, "a cancelled slot never spawns");
        }

        [Test]
        [Category("Bow")]
        public void Bow_BowWeaponData_DefaultsMatchTheTable()
        {
            var data = new BowWeaponData();

            Assert.That(data.releaseFrame, Is.EqualTo(8), "releaseFrame");
            Assert.That(data.closeImpactFrame, Is.EqualTo(9), "closeImpactFrame");
            Assert.That(data.mediumImpactFrame, Is.EqualTo(12), "mediumImpactFrame");
            Assert.That(data.farImpactFrame, Is.EqualTo(16), "farImpactFrame");
            Assert.That(data.closeRangeMaxMeters, Is.EqualTo(10f), "closeRangeMaxMeters");
            Assert.That(data.mediumRangeMaxMeters, Is.EqualTo(25f), "mediumRangeMaxMeters");
            Assert.That(data.animationFps, Is.EqualTo(30), "animationFps");
        }
    }
}
