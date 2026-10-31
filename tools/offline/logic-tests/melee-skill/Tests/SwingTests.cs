using NUnit.Framework;
using Zombera.Combat;

namespace Zombera.Logic.MeleeSkill
{
    /// <summary>
    /// Per-unit swing ownership and the ordered hit list. Both are pure: every clock method takes
    /// <c>now</c>, and the profile stores fixed-size hit data.
    /// </summary>
    [TestFixture]
    public sealed class SwingTests
    {
        // ---------- CombatSwingClock ----------

        [Test]
        public void Clock_BeginSwingReturnsTheDocumentedTimeline()
        {
            var clock = new CombatSwingClock();

            Assert.That(clock.TryBeginSwing(5, 10f, 2f, 0.9f, out var ticket), Is.True);
            Assert.That(ticket.UnitKey, Is.EqualTo(5));
            Approx.Equal(10f, ticket.StartedAt);
            Approx.Equal(12f, ticket.EndsAt);
            Approx.Equal(10.9f, ticket.HitAt);
            Approx.Equal(2f, ticket.SwingSeconds);
        }

        [Test]
        public void Clock_RejectsNonPositiveSwingDuration()
        {
            var clock = new CombatSwingClock();

            Assert.That(clock.TryBeginSwing(1, 0f, 0f, 0.2f, out _), Is.False);
            Assert.That(clock.TryBeginSwing(1, 0f, -1f, 0.2f, out _), Is.False);
            Assert.That(clock.IsSwinging(1, 0f), Is.False);
        }

        [Test]
        public void Clock_ClampsTheHitOffsetIntoSwingBounds()
        {
            var clock = new CombatSwingClock();

            Assert.That(clock.TryBeginSwing(1, 4f, 2f, 99f, out var late), Is.True);
            Approx.Equal(6f, late.HitAt, "a hit can never be scheduled past the swing");

            clock.Clear(1);
            Assert.That(clock.TryBeginSwing(1, 4f, 2f, -3f, out var early), Is.True);
            Approx.Equal(4f, early.HitAt, "a hit cannot land before the swing starts");
        }

        [Test]
        public void Clock_RejectsASecondSwingUntilTheFirstEnds()
        {
            var clock = new CombatSwingClock();
            Assert.That(clock.TryBeginSwing(7, 0f, 1f, 0.4f, out var first), Is.True);

            Assert.That(clock.TryBeginSwing(7, 0.5f, 1f, 0.4f, out var rejected), Is.False);
            Assert.That(rejected.UnitKey, Is.EqualTo(0), "a refused begin leaves the ticket default");
            Assert.That(clock.IsSwinging(7, 0.5f), Is.True, "the first swing still owns the unit");

            Assert.That(clock.TryBeginSwing(7, 1f, 1f, 0.4f, out var second), Is.True);
            Approx.Equal(2f, second.EndsAt);
            Approx.Equal(1.4f, second.HitAt);
        }

        [Test]
        public void Clock_SwingEndsExactlyAtItsEndTimestamp()
        {
            var clock = new CombatSwingClock();
            Assert.That(clock.TryBeginSwing(3, 5f, 1.5f, 0.3f, out _), Is.True);

            Assert.That(clock.IsSwinging(3, 6.4999f), Is.True);
            Assert.That(clock.IsSwinging(3, 6.5f), Is.False);
            Assert.That(clock.IsSwinging(3, 7f), Is.False);
        }

        [Test]
        public void Clock_ClearEndsTheSwingImmediately()
        {
            var clock = new CombatSwingClock();
            clock.TryBeginSwing(2, 0f, 5f, 0.5f, out _);
            clock.Clear(2);

            Assert.That(clock.IsSwinging(2, 0.1f), Is.False);
            Assert.That(clock.TryBeginSwing(2, 0.1f, 1f, 0.5f, out _), Is.True);
        }

        [Test]
        public void Clock_UnitsOwnIndependentWindows()
        {
            var clock = new CombatSwingClock();
            Assert.That(clock.TryBeginSwing(1, 0f, 2f, 0.5f, out _), Is.True);
            Assert.That(clock.TryBeginSwing(2, 0.5f, 2f, 0.5f, out _), Is.True);

            clock.Clear(1);
            Assert.That(clock.IsSwinging(1, 0.6f), Is.False);
            Assert.That(clock.IsSwinging(2, 0.6f), Is.True);
        }

        // ---------- CombatSwingProfile ----------

        [Test]
        public void Profile_SingleHitClampsSwingAndFraction()
        {
            var zeroSwing = new CombatSwingProfile(0f, 0.45f, CombatAttackStyle.SwordSlash);
            Approx.Equal(0.01f, zeroSwing.SwingSeconds);
            Assert.That(zeroSwing.HitCount, Is.EqualTo(1));

            var negativeSwing = new CombatSwingProfile(-4f, 0.45f, CombatAttackStyle.SwordSlash);
            Approx.Equal(0.01f, negativeSwing.SwingSeconds);

            var lowFraction = new CombatSwingProfile(0.5f, -1f, CombatAttackStyle.SwordSlash);
            Approx.Equal(0f, lowFraction.HitFraction);

            var highFraction = new CombatSwingProfile(0.5f, 2f, CombatAttackStyle.SwordSlash);
            Approx.Equal(1f, highFraction.HitFraction);
        }

        [Test]
        public void Profile_SingleHitContactIsSwingTimesFraction()
        {
            var profile = new CombatSwingProfile(0.5f, 0.4f, CombatAttackStyle.SwordSlash);

            Approx.Equal(0.2f, profile.HitAtSeconds);
            Approx.Equal(0.2f, profile.HitAtSecondsFor(0));
            Approx.Equal(0f, profile.HitAtSecondsFor(1));
            Approx.Equal(0f, profile.HitAtSecondsFor(-1));
            Assert.That(profile.Style, Is.EqualTo(CombatAttackStyle.SwordSlash));
        }

        [Test]
        public void Profile_OrderedListKeepsStrictlyIncreasingHits()
        {
            var profile = new CombatSwingProfile(
                2f, CombatAttackStyle.Combo, new[] { 0.1f, 0.4f, 0.7f });

            Assert.That(profile.HitCount, Is.EqualTo(3));
            Approx.Equal(0.1f, profile.HitFractionAt(0));
            Approx.Equal(0.4f, profile.HitFractionAt(1));
            Approx.Equal(0.7f, profile.HitFractionAt(2));
            Approx.Equal(0f, profile.HitFractionAt(3));

            Approx.Equal(0.2f, profile.HitAtSeconds);
            Approx.Equal(0.8f, profile.HitAtSecondsFor(1));
            Approx.Equal(1.4f, profile.HitAtSecondsFor(2));
            Approx.Equal(0f, profile.HitAtSecondsFor(3));
        }

        [Test]
        public void Profile_OrderedListDropsNonIncreasingValues()
        {
            var profile = new CombatSwingProfile(
                1f, CombatAttackStyle.Combo, new[] { 0.5f, 0.5f, 0.4f, 0.6f });

            Assert.That(profile.HitCount, Is.EqualTo(2));
            Approx.Equal(0.5f, profile.HitFractionAt(0));
            Approx.Equal(0.6f, profile.HitFractionAt(1));
        }

        [Test]
        public void Profile_OrderedListClampsFractionsToUnitInterval()
        {
            var profile = new CombatSwingProfile(
                1f, CombatAttackStyle.Combo, new[] { -1f, 0.2f, 2f });

            Assert.That(profile.HitCount, Is.EqualTo(2));
            Approx.Equal(0.2f, profile.HitFractionAt(0));
            Approx.Equal(1f, profile.HitFractionAt(1));
        }

        [Test]
        public void Profile_EmptyOrAllInvalidListUsesTheFallbackFraction()
        {
            var cases = new[]
            {
                null,
                new float[0],
                new[] { 0f, 0f },
                new[] { -1f }
            };

            foreach (var fractions in cases)
            {
                var profile = new CombatSwingProfile(1f, CombatAttackStyle.SwordSlash, fractions);
                Assert.That(profile.HitCount, Is.EqualTo(1));
                Approx.Equal(0.45f, profile.HitFraction);
                Approx.Equal(0.45f, profile.HitAtSeconds);
            }
        }

        [Test]
        public void Profile_OrderedListKeepsAtMostFourHits()
        {
            var profile = new CombatSwingProfile(
                1f, CombatAttackStyle.Combo, new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f });

            Assert.That(profile.HitCount, Is.EqualTo(CombatSwingProfile.MaxHitCount));
            Approx.Equal(0.1f, profile.HitFractionAt(0));
            Approx.Equal(0.4f, profile.HitFractionAt(3));
            Approx.Equal(0f, profile.HitFractionAt(4));
            Approx.Equal(0f, profile.HitAtSecondsFor(4));
        }

        [Test]
        public void Profile_OrderedListClampsSwingToTenMilliseconds()
        {
            var zero = new CombatSwingProfile(0f, CombatAttackStyle.Combo, new[] { 0.1f });
            Approx.Equal(0.01f, zero.SwingSeconds);

            var negative = new CombatSwingProfile(-2f, CombatAttackStyle.Combo, new[] { 0.1f });
            Approx.Equal(0.01f, negative.SwingSeconds);
        }
    }
}
