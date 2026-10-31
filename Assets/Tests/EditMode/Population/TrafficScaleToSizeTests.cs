// TrafficScaleToSizeTests.cs
// Scope: the size-scaled traffic target - SizeFactor at the band boundaries, the village / small-town / town / city
// day and night targets, the at-least-one-car daytime rule for a tiny settlement, the collapsed-outbreak and cap
// guards, and the fact that the 4-argument (and 6-argument nullable) overloads still resolve at full size.

using System;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class TrafficScaleToSizeTests
    {
        private const int MaxCars = TrafficTargetPolicy.DefaultMaxCars;

        [Test]
        public void SizeFactorClampsToTheFullSizeResidentCount()
        {
            Assert.That(TrafficTargetPolicy.SizeFactor(0), Is.Zero, "an empty settlement scales to nothing");
            Assert.That(TrafficTargetPolicy.SizeFactor(45), Is.EqualTo(45f / 130f).Within(0.0001f),
                "a 45-resident village earns about a third of the target");
            Assert.That(TrafficTargetPolicy.SizeFactor(96), Is.EqualTo(96f / 130f).Within(0.0001f),
                "a 96-resident small town earns about three quarters");
            Assert.That(TrafficTargetPolicy.SizeFactor(130), Is.EqualTo(1f), "130 residents is full size");
            Assert.That(TrafficTargetPolicy.SizeFactor(2000), Is.EqualTo(1f), "a city never exceeds full size");
            Assert.That(TrafficTargetPolicy.SizeFactor(-5), Is.Zero, "a negative count behaves like no residents");
        }

        [Test]
        public void AVillageStreetShowsAFewCarsNotTen()
        {
            // 45 residents, 40 living within 160 m: the floor (10) still dominates the people term (6.8), but the
            // whole target is scaled to 45/130, so the street gets 3 cars, not 10.
            var day = TrafficTargetPolicy.ResolveTrafficTarget(40, 12f, 0f, MaxCars, 45);
            var night = TrafficTargetPolicy.ResolveTrafficTarget(40, 2f, 0f, MaxCars, 45);
            Assert.That(day, Is.InRange(1, 4), "a village edge by day is 1-4 cars");
            Assert.That(day, Is.EqualTo(3), "round(45/130 x 10) = 3");
            Assert.That(Math.Abs(night - day * 0.3), Is.LessThanOrEqualTo(1.0),
                "village night is about 30% of the day target");
            Assert.That(night, Is.EqualTo(1), "round(45/130 x 3) = 1");
        }

        [Test]
        public void ASmallTownScalesToTheSixtyTo129Band()
        {
            // 96 residents, 93 living near the centre: 96/130 x 93/5.9 = 11.6 cars by day.
            var day = TrafficTargetPolicy.ResolveTrafficTarget(93, 12f, 0f, MaxCars, 96);
            var edge = TrafficTargetPolicy.ResolveTrafficTarget(42, 12f, 0f, MaxCars, 96);
            Assert.That(edge, Is.InRange(3, 9), "a 96-resident small-town edge by day is 3-9 cars");
            Assert.That(edge, Is.EqualTo(7), "round(96/130 x 10) = 7");
            Assert.That(day, Is.EqualTo(12), "the centre still carries more people than the edge");
        }

        [Test]
        public void ATownOfFullSizeIsUnchanged()
        {
            // Towns (>=130 residents) and cities must resolve exactly as the pre-size-scale signature did, including
            // the progress scaling that can take a near-collapsed target to 0.
            var living = new[] { 0, 6, 11, 63, 234, 311, 10000 };
            var hours = new[] { 2f, 12f, float.NaN };
            var progress = new[] { 0f, 0.5f, 0.99f, 1f };
            for (var i = 0; i < living.Length; i++)
            {
                for (var h = 0; h < hours.Length; h++)
                {
                    for (var p = 0; p < progress.Length; p++)
                    {
                        var scaled = TrafficTargetPolicy.ResolveTrafficTarget(living[i], hours[h], progress[p], MaxCars,
                            130);
                        var legacy = TrafficTargetPolicy.ResolveTrafficTarget(living[i], hours[h], progress[p],
                            MaxCars);
                        Assert.That(scaled, Is.EqualTo(legacy),
                            "living=" + living[i] + " hour=" + hours[h] + " progress=" + progress[p] +
                            " must not move at full size");
                    }
                }
            }
        }

        [Test]
        public void ACityCentreStillReachesTheCap()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(311, 12f, 0f, MaxCars, 2000),
                Is.EqualTo(MaxCars), "a 2000-resident city centre is still capped at 40 by day");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(234, 12f, 0f, MaxCars, 130),
                Is.EqualTo(MaxCars), "exactly full size resolves the measured city-centre count at the cap");
        }

        [Test]
        public void ATinySettlementGetsOneCarByDayButNoneAtNight()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 12f, 0f, MaxCars, 1), Is.EqualTo(1),
                "a settlement with a resident gets at least one car by day");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 2f, 0f, MaxCars, 1), Is.Zero,
                "the at-least-one rule is a daytime rule");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 12f, 0f, MaxCars, 0), Is.Zero,
                "no residents means no car");
        }

        [Test]
        public void ASettlementBelowTwentyTwoResidentsRoundsToNoCarsAtNight()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 2f, 0f, MaxCars, 21), Is.Zero,
                "round(21/130 x 3) = 0");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 2f, 0f, MaxCars, 22), Is.EqualTo(1),
                "round(22/130 x 3) = 1");
        }

        [Test]
        public void TheAtLeastOneRuleNeverBeatsTheCapOrACollapsedOutbreak()
        {
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 12f, 0f, 0, 45), Is.Zero,
                "maxCars 0 is authoritative");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(0, 12f, 0f, -5, 45), Is.Zero,
                "a negative cap clamps to 0 before the village minimum");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(50, 12f, 1f, MaxCars, 45), Is.Zero,
                "a collapsed outbreak resolves to 0 even for a village");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(50, 12f, 3f, MaxCars, 45), Is.Zero,
                "progress above 1 is a collapsed outbreak");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(50, 12f, 0.99f, MaxCars, 45), Is.EqualTo(1),
                "a village below progress 1 still gets its one car by day");
            Assert.That(TrafficTargetPolicy.ResolveTrafficTarget(50, 12f, 0.99f, MaxCars, 130), Is.Zero,
                "a full-size settlement keeps the pre-scale-to-size 0 at progress 0.99");
        }

        [Test]
        public void NullOverloadCarriesTheSettlementSize()
        {
            Assert.That(TrafficTargetPolicy.Resolve(40, 12f, 0f, MaxCars, false, true, 45), Is.Null,
                "no store/field means use Traffic's own default");
            Assert.That(TrafficTargetPolicy.Resolve(40, 12f, 0f, MaxCars, true, false, 45), Is.Null,
                "outside every padded city means use Traffic's own default");
            Assert.That(TrafficTargetPolicy.Resolve(40, 12f, 0f, MaxCars, true, true, 45), Is.EqualTo(3),
                "inside a village the nullable overload returns the scaled target");
            Assert.That(TrafficTargetPolicy.Resolve(40, 12f, 0f, MaxCars, true, true), Is.EqualTo(10),
                "the old 6-argument overload still delegates at full size");
        }
    }
}
