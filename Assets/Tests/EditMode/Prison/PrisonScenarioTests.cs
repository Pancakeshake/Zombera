// Scope: seeded Monte Carlo scenarios for escape pressure, starvation survival and talk curves.
using System;
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>End-to-end rates the tuning is meant to produce; messages carry the measured numbers.</summary>
    public sealed class PrisonScenarioTests
    {
        private static readonly PrisonerSkills RaiderSkills = new PrisonerSkills
        {
            Lockpicking = 10,
            Strength = 40,
            Stealth = 40,
            Agility = 30
        };

        [Test]
        public void Q3_FullCoverage_HoldsRaiderForThirtyDays()
        {
            const int trials = 2000;
            var t = new PrisonTuning();
            var held = 0;

            for (var trial = 0; trial < trials; trial++)
            {
                var rng = new TestRandom((uint)((trial * 7) + 1));
                var r = new PrisonerRecord
                {
                    Key = PrisonerKey.Person(trial + 1),
                    HoldSite = HoldSiteKind.PlayerBase,
                    HoldSiteId = 1UL,
                    HoldPointId = 1L,
                    Restraint = RestraintQuality.Q3,
                    Hunger01 = 0f,
                    Mood01 = 0.5f,
                    Resistance = 50f,
                    HpFraction = 1f,
                    Awake = true,
                    LastFedDay = -1
                };
                var c = new HourContext
                {
                    Coverage = 1f,
                    Onscreen = false,
                    GuardCount = 1,
                    Skills = RaiderSkills
                };

                var escaped = false;
                for (var hour = 1; hour <= 720; hour++)
                {
                    c.GameHour = hour;
                    c.CurrentDay = hour / 24;
                    c.FedThisHour = hour % 24 == 0;
                    if (PrisonRules.StepHour(ref r, c, t, rng).Stage == EscapeStage.Escaped)
                    {
                        escaped = true;
                        break;
                    }
                }

                if (!escaped)
                {
                    held++;
                }
            }

            var rate = (double)held / trials;
            TestContext.WriteLine("Q3 30-day hold rate: " + rate.ToString("P4"));
            Assert.That(rate, Is.GreaterThanOrEqualTo(0.95), "Q3 30-day hold rate: " + rate.ToString("P2"));
        }

        [Test]
        public void Q0_NoCoverage_NoGuards_LosesHalfInTwentyFourHours()
        {
            const int trials = 2000;
            var t = new PrisonTuning();
            var escaped = 0;

            for (var trial = 0; trial < trials; trial++)
            {
                var rng = new TestRandom((uint)((trial * 13) + 3));
                var r = new PrisonerRecord
                {
                    Key = PrisonerKey.Person(trial + 1),
                    HoldSite = HoldSiteKind.PlayerBase,
                    HoldSiteId = 1UL,
                    HoldPointId = 1L,
                    Restraint = RestraintQuality.Q0,
                    Hunger01 = 0f,
                    Mood01 = 0f,
                    Resistance = 50f,
                    HpFraction = 1f,
                    Awake = true,
                    LastFedDay = -1
                };
                var c = new HourContext
                {
                    Coverage = 0f,
                    Onscreen = false,
                    GuardCount = 0,
                    Skills = RaiderSkills
                };

                for (var hour = 1; hour <= 24; hour++)
                {
                    c.GameHour = hour;
                    c.CurrentDay = hour / 24;
                    c.FedThisHour = hour % 24 == 0;
                    if (PrisonRules.StepHour(ref r, c, t, rng).Stage == EscapeStage.Escaped)
                    {
                        escaped++;
                        break;
                    }
                }
            }

            var rate = (double)escaped / trials;
            TestContext.WriteLine("Q0 24-hour escape rate: " + rate.ToString("P4"));
            Assert.That(rate, Is.GreaterThanOrEqualTo(0.5), "Q0 24-hour escape rate: " + rate.ToString("P2"));
        }

        [Test]
        public void Amateur_BecomesRecruitableInTwoToFourDays()
        {
            var median = MedianJoinDay(20f, 10000u);
            TestContext.WriteLine("amateur median join day: " + median);
            Assert.That(median, Is.InRange(2, 4), "amateur median join day: " + median);
        }

        [Test]
        public void Raider_BecomesRecruitableInSevenToTwelveDays()
        {
            var median = MedianJoinDay(50f, 20000u);
            TestContext.WriteLine("raider median join day: " + median);
            Assert.That(median, Is.InRange(7, 12), "raider median join day: " + median);
        }

        // One talk per game day, fed at the start of each day, no escape attempts.
        // Reports the first day on which CanOfferJoin is true.
        private static int MedianJoinDay(float startResistance, uint seedBase)
        {
            const int trials = 2000;
            var t = new PrisonTuning();
            t.BaseAttemptPerHour = 0f;
            var days = new int[trials];

            for (var trial = 0; trial < trials; trial++)
            {
                var rng = new TestRandom((uint)(seedBase + trial));
                var r = new PrisonerRecord
                {
                    Key = PrisonerKey.Person(trial + 1),
                    HoldSite = HoldSiteKind.PlayerBase,
                    HoldSiteId = 1UL,
                    HoldPointId = 1L,
                    Restraint = RestraintQuality.Q2,
                    Hunger01 = 0f,
                    Mood01 = 0.5f,
                    Resistance = startResistance,
                    HpFraction = 1f,
                    Awake = true,
                    LastFedDay = -1
                };
                var c = new HourContext
                {
                    Coverage = 1f,
                    Onscreen = true,
                    Skills = RaiderSkills
                };

                var joined = -1;
                for (var day = 1; day <= 90 && joined < 0; day++)
                {
                    for (var sub = 1; sub <= 24; sub++)
                    {
                        c.GameHour = ((day - 1) * 24) + sub;
                        c.CurrentDay = day - 1;
                        c.FedThisHour = sub == 1;
                        PrisonRules.StepHour(ref r, c, t, rng);
                    }

                    PrisonRules.ResolveTalk(ref r, 25, t, rng);
                    if (PrisonRules.CanOfferJoin(r, t))
                    {
                        joined = day;
                    }
                }

                days[trial] = joined < 0 ? 90 : joined;
            }

            Array.Sort(days);
            return days[trials / 2];
        }
    }
}
