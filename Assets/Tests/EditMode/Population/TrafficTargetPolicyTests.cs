// TrafficTargetPolicyTests.cs
// Scope: the people-driven traffic target - the 10/5 day-night floors, the caller-supplied cap, progress scaling,
// NaN hour, the calibration sweep numbers, the null rules the materialiser uses, the per-cell living count, and the
// padded-city containment test.

using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class TrafficTargetPolicyTests
    {
        private const int MaxCars = TrafficTargetPolicy.DefaultMaxCars;
        private const int LivingForFullCap = (int)(TrafficTargetPolicy.PeoplePerCar * MaxCars) + 1;

        [Test]
        public void DayFloorHoldsWithNoLivingPeople()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 12f, 0f, MaxCars),
                Is.EqualTo(TrafficTargetPolicy.DayFloor));
        }

        [Test]
        public void NightFloorHoldsWithNoLivingPeople()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 2f, 0f, MaxCars),
                Is.EqualTo(TrafficTargetPolicy.NightFloor));
        }

        [Test]
        public void PeopleRaiseTheTargetTowardButNeverPastTheCap()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(LivingForFullCap, 12f, 0f, MaxCars),
                Is.EqualTo(MaxCars));
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(LivingForFullCap * 10, 12f, 0f, MaxCars),
                Is.EqualTo(MaxCars));
        }

        [Test]
        public void NightIsLowerThanDayForTheSamePeople()
        {
            var day = TrafficTargetPolicy.ResolveTrafficTarget(LivingForFullCap / 2, 12f, 0f, MaxCars);
            var night = TrafficTargetPolicy.ResolveTrafficTarget(LivingForFullCap / 2, 2f, 0f, MaxCars);
            Assert.That(day, Is.GreaterThan(TrafficTargetPolicy.NightFloor));
            Assert.That(night, Is.LessThan(day));
            Assert.That(night, Is.GreaterThanOrEqualTo(TrafficTargetPolicy.NightFloor));
        }

        [Test]
        public void ProgressScalesTheClampedTargetAndCollapsesToZero()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(LivingForFullCap, 12f, 0f, MaxCars),
                Is.EqualTo(MaxCars));
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(LivingForFullCap, 12f, 0.5f, MaxCars),
                Is.EqualTo(MaxCars / 2));
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(LivingForFullCap, 12f, 1f, MaxCars), Is.Zero);
        }

        [Test]
        public void NaNOrOutOfRangeInputsAreSafe()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, float.NaN, 0f, MaxCars),
                Is.EqualTo(TrafficTargetPolicy.DayFloor), "NaN hour is daytime");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(-5, 12f, 0f, MaxCars),
                Is.EqualTo(TrafficTargetPolicy.DayFloor), "negative people count clamps to 0");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 12f, float.NaN, MaxCars),
                Is.EqualTo(TrafficTargetPolicy.DayFloor), "NaN progress means no outbreak progress");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 12f, 3f, MaxCars),
                Is.Zero, "progress above 1 is a collapsed outbreak");
        }

        [Test]
        public void TheCapIsTheCallersAndANegativeCapClampsToZero()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(10000, 12f, 0f, 14), Is.EqualTo(14),
                "maxCars 14 never resolves above 14 by day");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(10000, 2f, 0f, 14), Is.EqualTo(14),
                "maxCars 14 never resolves above 14 by night");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(10000, 12f, 0f, 0), Is.Zero,
                "maxCars 0 resolves to 0");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(10000, 12f, 0f, -5), Is.Zero,
                "a negative cap clamps to 0");
        }

        [Test]
        public void CalibratedTargetsMatchTheAgreedNumbers()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(11, 12f, 0f, MaxCars),
                Is.InRange(10, 12), "edge by day is 10-12");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(65, 12f, 0f, MaxCars),
                Is.InRange(10, 12), "the busiest measured edge by day is 10-12");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(65, 2f, 0f, MaxCars),
                Is.EqualTo(3), "edge by night is the 30% floor");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(234, 12f, 0f, MaxCars), Is.EqualTo(MaxCars),
                "the lowest measured city-centre count still reaches the cap by day");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(311, 12f, 0f, MaxCars), Is.EqualTo(MaxCars),
                "the fullest measured city centre is capped by day");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(34, 12f, 0f, MaxCars),
                Is.GreaterThanOrEqualTo(3), "every small-town centre is at least 3 by day");
        }

        [Test]
        public void MissingStoreOrOutsideCityReturnsNull()
        {
            Assert.That(TrafficTargetPolicy.Resolve(50, 12f, 0f, MaxCars, false, true), Is.Null,
                "no store/field means use Traffic's own default");
            Assert.That(TrafficTargetPolicy.Resolve(50, 12f, 0f, MaxCars, true, false), Is.Null,
                "outside every padded city means use Traffic's own default");
            Assert.That(TrafficTargetPolicy.Resolve(50, 12f, 0f, MaxCars, true, true), Is.Not.Null);
        }

        [Test]
        public void LivingCountMatchesABruteForceWalk()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            // Every non-living state must be excluded by the indexed walk exactly as by the brute-force one.
            for (var person = 0; person < store.PersonCount; person += 5)
                store.State[person] = (int)PersonState.Turned;
            for (var person = 1; person < store.PersonCount; person += 7)
                store.State[person] = (int)PersonState.Dead;

            Assert.That(TrafficTargetPolicy.CountLivingInRadius(store, 0f, 0f, 1000f),
                Is.EqualTo(BruteForceLiving(store, 0f, 0f, 1000f)));
            Assert.That(TrafficTargetPolicy.CountLivingInRadius(store, 40f, -30f, 75f),
                Is.EqualTo(BruteForceLiving(store, 40f, -30f, 75f)));
        }

        [Test]
        public void LivingCountIsZeroWithoutAStoreOrField()
        {
            Assert.That(TrafficTargetPolicy.CountLivingInRadius(null, 0f, 0f, 160f), Is.Zero);
            var store = new PopulationStore();
            Assert.That(TrafficTargetPolicy.CountLivingInRadius(store, 0f, 0f, 160f), Is.Zero);
        }

        [Test]
        public void PaddedContainmentAddsTheAssemblerPaddingOnEverySide()
        {
            const float padding = PopulationCityAssembler.SettlementEdgePaddingMeters;
            Assert.That(CityOutbreakLookup.ContainsPadded(padding, 0f, 0f, 0f, 100f, 100f), Is.True);
            Assert.That(CityOutbreakLookup.ContainsPadded(100f + padding, 0f, 0f, 0f, 100f, 100f), Is.True);
            Assert.That(CityOutbreakLookup.ContainsPadded(100f + padding + 0.01f, 0f, 0f, 0f, 100f, 100f), Is.False);
            Assert.That(CityOutbreakLookup.ContainsPadded(0f, -padding, 0f, 0f, 100f, 100f), Is.True);
            Assert.That(CityOutbreakLookup.ContainsPadded(0f, -100f - padding - 0.01f, 0f, 0f, 100f, 100f),
                Is.False);
        }

        [Test]
        public void FloorsInterpolateAcrossTheShoulderWindows()
        {
            var atSeven = TrafficTargetPolicy.FloorForHour(7f);
            Assert.That(atSeven, Is.GreaterThan(TrafficTargetPolicy.NightFloor));
            Assert.That(atSeven, Is.LessThan(TrafficTargetPolicy.DayFloor));
            Assert.That(TrafficTargetPolicy.FloorForHour(23f), Is.EqualTo(TrafficTargetPolicy.NightFloor));
        }

        private static int BruteForceLiving(PopulationStore store, float x, float z, float radius)
        {
            var radiusSquared = radius * radius;
            var count = 0;
            for (var person = 0; person < store.PersonCount; person++)
            {
                var state = store.State[person];
                if (state != (int)PersonState.Alive && state != (int)PersonState.Sheltering
                    && state != (int)PersonState.Infected) continue;
                var dx = store.X[person] - x;
                var dz = store.Z[person] - z;
                if (dx * dx + dz * dz <= radiusSquared) count++;
            }

            return count;
        }
    }
}
