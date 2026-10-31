// HorseHealth and ContactDamage tests: clamping, dead-horse gating and the exposed rider share.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseHealthTests
    {
        [Test]
        public void NewHealth_StartsAtMaxAndIsAlive()
        {
            var health = new HorseHealth(300f);

            Assert.That(health.Current, Is.EqualTo(300f));
            Assert.That(health.Max, Is.EqualTo(300f));
            Assert.That(health.IsDead, Is.False);
        }

        [Test]
        public void Apply_SubtractsPositiveDamage()
        {
            var health = new HorseHealth(300f);

            health.Apply(50f);

            Assert.That(health.Current, Is.EqualTo(250f));
        }

        [Test]
        public void FatalDamage_ClampsAtZeroAndMarksDead()
        {
            var health = new HorseHealth(300f);

            health.Apply(1000f);

            Assert.That(health.Current, Is.EqualTo(0f));
            Assert.That(health.IsDead, Is.True);
        }

        [Test]
        public void Apply_WhenAlreadyDead_IsIgnored()
        {
            var health = new HorseHealth(300f);
            health.Apply(300f);

            health.Apply(10f);

            Assert.That(health.Current, Is.EqualTo(0f));
        }

        [Test]
        public void Apply_NonPositiveDamage_IsIgnored()
        {
            var health = new HorseHealth(300f);

            health.Apply(0f);
            health.Apply(-20f);

            Assert.That(health.Current, Is.EqualTo(300f));
        }

        [Test]
        public void DefaultHealth_IsDead()
        {
            var health = new HorseHealth();

            Assert.That(health.IsDead, Is.True);
            Assert.That(health.Current, Is.EqualTo(0f));
        }
    }

    public sealed class ContactDamageTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();

        [Test]
        public void Split_GivesTheHorseItsShareAndExposesTheRiderToTheRest()
        {
            ContactDamage.Split(100f, _tuning, out var horse, out var rider);

            Assert.That(horse, Is.EqualTo(70f).Within(1e-5f));
            Assert.That(rider, Is.EqualTo(30f).Within(1e-5f));
        }

        [Test]
        public void Split_NonPositiveTotal_DealsNothing()
        {
            ContactDamage.Split(0f, _tuning, out var horse, out var rider);
            Assert.That(horse, Is.EqualTo(0f));
            Assert.That(rider, Is.EqualTo(0f));

            ContactDamage.Split(-5f, _tuning, out horse, out rider);
            Assert.That(horse, Is.EqualTo(0f));
            Assert.That(rider, Is.EqualTo(0f));
        }

        [Test]
        public void Split_ClampsAShareAboveOne()
        {
            var tuning = HorseTuning.Default();
            tuning.ContactHorseShare = 1.5f;

            ContactDamage.Split(100f, tuning, out var horse, out var rider);

            Assert.That(horse, Is.EqualTo(100f));
            Assert.That(rider, Is.EqualTo(0f));
        }

        [Test]
        public void Split_ClampsAShareBelowZero()
        {
            var tuning = HorseTuning.Default();
            tuning.ContactHorseShare = -1f;

            ContactDamage.Split(100f, tuning, out var horse, out var rider);

            Assert.That(horse, Is.EqualTo(0f));
            Assert.That(rider, Is.EqualTo(100f));
        }

        [Test]
        public void Split_DeadHorse_SendsNothing()
        {
            var health = new HorseHealth(300f);
            health.Apply(300f);

            ContactDamage.Split(100f, _tuning, in health, out var horse, out var rider);

            Assert.That(horse, Is.EqualTo(0f));
            Assert.That(rider, Is.EqualTo(0f));
        }

        [Test]
        public void Split_LivingHorse_UsesTheShare()
        {
            var health = new HorseHealth(300f);

            ContactDamage.Split(100f, _tuning, in health, out var horse, out var rider);

            Assert.That(horse, Is.EqualTo(70f).Within(1e-5f));
            Assert.That(rider, Is.EqualTo(30f).Within(1e-5f));
        }
    }
}
