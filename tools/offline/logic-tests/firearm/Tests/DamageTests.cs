// Damage math: falloff, blast geometry/dedupe, and per-shot victim aggregation.
using System;
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class FirearmDamageFalloffTests
    {
        [Test]
        public void Multiplier_IsFlatThenLinearThenZero()
        {
            Assert.That(FirearmDamageFalloff.Multiplier(0f, 10f, 30f, 0.2f), Is.EqualTo(1f));
            Assert.That(FirearmDamageFalloff.Multiplier(10f, 10f, 30f, 0.2f), Is.EqualTo(1f), "flat up to effective range");
            Assert.That(FirearmDamageFalloff.Multiplier(11f, 10f, 30f, 0.2f), Is.EqualTo(0.96f).Within(1e-5f));
            Assert.That(FirearmDamageFalloff.Multiplier(20f, 10f, 30f, 0.2f), Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(FirearmDamageFalloff.Multiplier(30f, 10f, 30f, 0.2f), Is.EqualTo(0.2f).Within(1e-5f), "minimum at max range");
            Assert.That(FirearmDamageFalloff.Multiplier(30.001f, 10f, 30f, 0.2f), Is.EqualTo(0f), "zero past max range");
        }

        [Test]
        public void Multiplier_ClampsNegativeDistanceInsideEffectiveRange()
        {
            Assert.That(FirearmDamageFalloff.Multiplier(-5f, 10f, 30f, 0.2f), Is.EqualTo(1f));
        }

        [Test]
        public void Multiplier_ClampsTheMinimumToZeroOne()
        {
            Assert.That(FirearmDamageFalloff.Multiplier(10f, 0f, 10f, -1f), Is.EqualTo(0f), "a negative minimum becomes zero");
            Assert.That(FirearmDamageFalloff.Multiplier(5f, 0f, 10f, -1f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(FirearmDamageFalloff.Multiplier(5f, 0f, 10f, 2f), Is.EqualTo(1f), "a minimum above one becomes one");
            Assert.That(FirearmDamageFalloff.Multiplier(10f, 0f, 10f, 2f), Is.EqualTo(1f));
        }

        [Test]
        public void Multiplier_ZeroLengthFalloffStillHitsZeroPastMax()
        {
            Assert.That(FirearmDamageFalloff.Multiplier(10f, 10f, 10f, 0.3f), Is.EqualTo(1f), "at the shared limit the flat rule wins");
            Assert.That(FirearmDamageFalloff.Multiplier(10.001f, 10f, 10f, 0.3f), Is.EqualTo(0f));
        }
    }

    [TestFixture]
    public sealed class ExplosiveBlastTests
    {
        [Test]
        public void FalloffMultiplier_LinearFromCentreToRadius()
        {
            Assert.That(ExplosiveBlast.FalloffMultiplier(0f, 10f, 0.2f), Is.EqualTo(1f));
            Assert.That(ExplosiveBlast.FalloffMultiplier(5f, 10f, 0.2f), Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(ExplosiveBlast.FalloffMultiplier(10f, 10f, 0.2f), Is.EqualTo(0.2f).Within(1e-5f));
            Assert.That(ExplosiveBlast.FalloffMultiplier(11f, 10f, 0.2f), Is.EqualTo(0.2f).Within(1e-5f), "clamped past the radius");
        }

        [Test]
        public void FalloffMultiplier_ClampsNegativeDistanceToTheCentre()
        {
            Assert.That(ExplosiveBlast.FalloffMultiplier(-3f, 10f, 0.2f), Is.EqualTo(1f));
        }

        [Test]
        public void FalloffMultiplier_ZeroRadiusIsInert()
        {
            Assert.That(ExplosiveBlast.FalloffMultiplier(0f, 0f, 0.2f), Is.EqualTo(0f));
            Assert.That(ExplosiveBlast.FalloffMultiplier(5f, -2f, 0.2f), Is.EqualTo(0f));
        }

        [Test]
        public void FalloffMultiplier_ClampsTheMinimumToZeroOne()
        {
            Assert.That(ExplosiveBlast.FalloffMultiplier(10f, 10f, -4f), Is.EqualTo(0f));
            Assert.That(ExplosiveBlast.FalloffMultiplier(5f, 10f, 2f), Is.EqualTo(1f));
        }

        [Test]
        public void LosCastDistance_PushesTheOriginBackAlongTheNormal()
        {
            Assert.That(ExplosiveBlast.LosCastDistance(10f, 0f), Is.EqualTo(9.95f).Within(1e-5f));
            Assert.That(ExplosiveBlast.LosCastDistance(10f, 1f), Is.EqualTo(9.85f).Within(1e-5f), "a facing wall measures closer");
            Assert.That(ExplosiveBlast.LosCastDistance(10f, -1f), Is.EqualTo(10.05f).Within(1e-5f), "a wall behind the target measures further");
            Assert.That(ExplosiveBlast.LosCastDistance(10f, 5f), Is.EqualTo(9.85f).Within(1e-5f), "alignment clamps to one");
            Assert.That(ExplosiveBlast.LosCastDistance(10f, -5f), Is.EqualTo(10.05f).Within(1e-5f));
        }

        [Test]
        public void LosCastDistance_InsideTheSkinNeedsNoCast()
        {
            Assert.That(ExplosiveBlast.LosCastDistance(0.05f, 0f), Is.EqualTo(0f));
            Assert.That(ExplosiveBlast.LosCastDistance(0.02f, 1f), Is.EqualTo(0f));
            Assert.That(ExplosiveBlast.LosCastDistance(0f, 0f), Is.EqualTo(0f));
        }

        [Test]
        public void IsBlockedByGeometry_OnlyTheFirstCountHitsMatter()
        {
            Assert.That(ExplosiveBlast.IsBlockedByGeometry(null, 5), Is.False);
            Assert.That(ExplosiveBlast.IsBlockedByGeometry(new[] { true, true }, 2), Is.False);
            Assert.That(ExplosiveBlast.IsBlockedByGeometry(new[] { true, false }, 2), Is.True);
            Assert.That(ExplosiveBlast.IsBlockedByGeometry(new[] { false, true }, 2), Is.True);
            Assert.That(ExplosiveBlast.IsBlockedByGeometry(new[] { true, false }, 1), Is.False, "the second hit is outside count");
            Assert.That(ExplosiveBlast.IsBlockedByGeometry(new[] { true, false }, 0), Is.False);
            Assert.That(ExplosiveBlast.IsBlockedByGeometry(new[] { true, false }, 99), Is.True, "count clamps to the array");
        }

        [Test]
        public void Contains_OnlyTheFirstCountEntriesMatter()
        {
            Assert.That(ExplosiveBlast.Contains(null, 2, 5), Is.False);
            Assert.That(ExplosiveBlast.Contains(new[] { 5, 9 }, 2, 9), Is.True);
            Assert.That(ExplosiveBlast.Contains(new[] { 5, 9 }, 1, 9), Is.False, "the second entry is outside count");
            Assert.That(ExplosiveBlast.Contains(new[] { 5, 9 }, 0, 5), Is.False);
            Assert.That(ExplosiveBlast.Contains(new[] { 5, 9 }, 99, 9), Is.True, "count clamps to the array");
            Assert.That(ExplosiveBlast.Contains(new[] { 5, 9 }, 2, 7), Is.False);
        }

        [Test]
        public void TryAppend_RejectsDuplicatesAndAFullBuffer()
        {
            var victims = new int[3];
            var count = 0;

            Assert.That(ExplosiveBlast.TryAppend(victims, ref count, 10), Is.True);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(victims[0], Is.EqualTo(10));
            Assert.That(ExplosiveBlast.TryAppend(victims, ref count, 10), Is.False, "the same root is one event");
            Assert.That(count, Is.EqualTo(1));

            Assert.That(ExplosiveBlast.TryAppend(victims, ref count, 11), Is.True);
            Assert.That(ExplosiveBlast.TryAppend(victims, ref count, 12), Is.True);
            Assert.That(count, Is.EqualTo(3));

            Assert.That(ExplosiveBlast.TryAppend(victims, ref count, 13), Is.False, "the fixed buffer is full");
            Assert.That(count, Is.EqualTo(3));
            Assert.That(ExplosiveBlast.TryAppend(victims, ref count, 10), Is.False, "already present is still a duplicate");
        }

        [Test]
        public void TryAppend_RejectsNullAndNegativeCount()
        {
            var count = 0;
            Assert.That(ExplosiveBlast.TryAppend(null, ref count, 1), Is.False);
            Assert.That(count, Is.EqualTo(0), "a null buffer never advances count");

            var negativeCount = -1;
            Assert.That(ExplosiveBlast.TryAppend(new int[2], ref negativeCount, 1), Is.False);
            Assert.That(negativeCount, Is.EqualTo(-1), "a negative count is refused");
        }

        [Test]
        public void TryAppend_AcceptsExactlyVictimCapacityDistinctRoots()
        {
            var victims = new int[ExplosiveBlast.VictimCapacity];
            var count = 0;

            for (var id = 0; id < ExplosiveBlast.VictimCapacity; id++)
            {
                Assert.That(ExplosiveBlast.TryAppend(victims, ref count, id), Is.True);
            }

            Assert.That(count, Is.EqualTo(ExplosiveBlast.VictimCapacity));
            Assert.That(ExplosiveBlast.TryAppend(victims, ref count, ExplosiveBlast.VictimCapacity), Is.False);
        }
    }

    [TestFixture]
    public sealed class ShotVictimAggregatorTests
    {
        [Test]
        public void AddHit_CreatesOneEntryPerVictim()
        {
            var aggregator = new ShotVictimAggregator();

            Assert.That(aggregator.Count, Is.EqualTo(0));
            Assert.That(aggregator.AddHit(7, 2.5f, 3), Is.True);

            Assert.That(aggregator.Count, Is.EqualTo(1));
            Assert.That(aggregator.VictimIdAt(0), Is.EqualTo(7));
            Assert.That(aggregator.DamageAt(0), Is.EqualTo(2.5f));
            Assert.That(aggregator.PelletCountAt(0), Is.EqualTo(3));
        }

        [Test]
        public void AddHit_SumsDamageAndPelletsForTheSameVictim()
        {
            var aggregator = new ShotVictimAggregator();

            aggregator.AddHit(7, 2.5f, 3);
            Assert.That(aggregator.AddHit(7, 1.5f, 4), Is.True);

            Assert.That(aggregator.Count, Is.EqualTo(1));
            Assert.That(aggregator.DamageAt(0), Is.EqualTo(4f).Within(1e-6f));
            Assert.That(aggregator.PelletCountAt(0), Is.EqualTo(7));
        }

        [Test]
        public void AddHit_KeepsFirstContactOrder()
        {
            var aggregator = new ShotVictimAggregator();

            aggregator.AddHit(9, 1f, 1);
            aggregator.AddHit(3, 1f, 1);
            aggregator.AddHit(9, 1f, 1);

            Assert.That(aggregator.Count, Is.EqualTo(2));
            Assert.That(aggregator.VictimIdAt(0), Is.EqualTo(9));
            Assert.That(aggregator.VictimIdAt(1), Is.EqualTo(3));
            Assert.That(aggregator.DamageAt(0), Is.EqualTo(2f));
        }

        [Test]
        public void AddHit_FullBufferRejectsNewVictimsButKeepsAggregatingKnownOnes()
        {
            var aggregator = new ShotVictimAggregator();
            for (var id = 0; id < ShotVictimAggregator.Capacity; id++)
            {
                Assert.That(aggregator.AddHit(id, 1f, 1), Is.True);
            }

            Assert.That(aggregator.Count, Is.EqualTo(ShotVictimAggregator.Capacity));
            Assert.That(aggregator.AddHit(ShotVictimAggregator.Capacity, 1f, 1), Is.False, "a new victim cannot fit");

            Assert.That(aggregator.AddHit(0, 2f, 5), Is.True, "a known victim still aggregates when full");
            Assert.That(aggregator.DamageAt(0), Is.EqualTo(3f));
            Assert.That(aggregator.PelletCountAt(0), Is.EqualTo(6));
            Assert.That(aggregator.Count, Is.EqualTo(ShotVictimAggregator.Capacity));
        }

        [Test]
        public void Reset_ClearsTheCountWithoutLosingTheBuffers()
        {
            var aggregator = new ShotVictimAggregator();
            aggregator.AddHit(1, 3f, 2);
            aggregator.AddHit(2, 4f, 1);

            aggregator.Reset();

            Assert.That(aggregator.Count, Is.EqualTo(0));
            Assert.That(aggregator.AddHit(1, 5f, 1), Is.True, "a reused slot starts fresh, not summed with the old shot");
            Assert.That(aggregator.Count, Is.EqualTo(1));
            Assert.That(aggregator.DamageAt(0), Is.EqualTo(5f));
            Assert.That(aggregator.PelletCountAt(0), Is.EqualTo(1));
        }

        [Test]
        public void IndexAccess_ThrowsOutsideTheAggregatedRange()
        {
            var aggregator = new ShotVictimAggregator();
            aggregator.AddHit(1, 1f, 1);

            Assert.Throws<ArgumentOutOfRangeException>(() => aggregator.VictimIdAt(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => aggregator.VictimIdAt(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => aggregator.DamageAt(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => aggregator.PelletCountAt(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => aggregator.PelletCountAt(1));
        }
    }
}
