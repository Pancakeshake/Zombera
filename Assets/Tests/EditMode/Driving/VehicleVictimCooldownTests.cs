// VehicleVictimCooldown tests: expiry, independent keys, refresh and fixed-capacity eviction.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleVictimCooldownTests
    {
        [Test]
        public void Mark_CoolsUntilTheWindowEnds()
        {
            var cooldown = new VehicleVictimCooldown();

            cooldown.Mark(7, 10f, 1f);

            Assert.That(cooldown.IsCooling(7, 10.5f), Is.True);
            Assert.That(cooldown.IsCooling(7, 11f), Is.False);
            Assert.That(cooldown.IsCooling(7, 11.1f), Is.False);
        }

        [Test]
        public void DifferentKeys_AreIndependent()
        {
            var cooldown = new VehicleVictimCooldown();

            cooldown.Mark(1, 0f, 1f);

            Assert.That(cooldown.IsCooling(1, 0.2f), Is.True);
            Assert.That(cooldown.IsCooling(2, 0.2f), Is.False);
            Assert.That(cooldown.Count, Is.EqualTo(1));
        }

        [Test]
        public void ReMarkingARefreshesTheExpiry()
        {
            var cooldown = new VehicleVictimCooldown();

            cooldown.Mark(3, 0f, 1f);
            cooldown.Mark(3, 0.9f, 1f);

            Assert.That(cooldown.IsCooling(3, 1.5f), Is.True);
            Assert.That(cooldown.Count, Is.EqualTo(1));
        }

        [Test]
        public void FullTable_EvictsTheEarliestExpiry()
        {
            var cooldown = new VehicleVictimCooldown();
            for (var i = 0; i < VehicleVictimCooldown.Capacity; i++)
            {
                cooldown.Mark(i, 0f, 1f + i);
            }

            cooldown.Mark(99, 0.5f, 5f);

            Assert.That(cooldown.Count, Is.EqualTo(VehicleVictimCooldown.Capacity));
            Assert.That(cooldown.IsCooling(0, 0.6f), Is.False);
            Assert.That(cooldown.IsCooling(1, 0.6f), Is.True);
            Assert.That(cooldown.IsCooling(99, 0.6f), Is.True);
        }

        [Test]
        public void ExpiredSlot_IsReusedBeforeALiveOne()
        {
            var cooldown = new VehicleVictimCooldown();
            for (var i = 0; i < VehicleVictimCooldown.Capacity; i++)
            {
                cooldown.Mark(i, 0f, 1f);
            }

            cooldown.Mark(50, 2f, 3f);

            Assert.That(cooldown.IsCooling(0, 2.1f), Is.False);
            Assert.That(cooldown.IsCooling(50, 2.1f), Is.True);
        }

        [Test]
        public void NonPositiveDuration_IsIgnored()
        {
            var cooldown = new VehicleVictimCooldown();

            cooldown.Mark(4, 0f, 0f);
            cooldown.Mark(4, 0f, -1f);

            Assert.That(cooldown.Count, Is.EqualTo(0));
            Assert.That(cooldown.IsCooling(4, 0f), Is.False);
        }

        [Test]
        public void Clear_ForgetsEveryKey()
        {
            var cooldown = new VehicleVictimCooldown();
            cooldown.Mark(1, 0f, 5f);
            cooldown.Mark(2, 0f, 5f);

            cooldown.Clear();

            Assert.That(cooldown.Count, Is.EqualTo(0));
            Assert.That(cooldown.IsCooling(1, 0f), Is.False);
            Assert.That(cooldown.IsCooling(2, 0f), Is.False);
        }
    }
}
