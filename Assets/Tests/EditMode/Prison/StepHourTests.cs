// Scope: pins the hourly step order, its random draws, starvation and feeding.
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>The hourly step must consume randomness in one exact, documented order.</summary>
    public sealed class StepHourTests
    {
        private static PrisonerRecord Prisoner()
        {
            return new PrisonerRecord
            {
                Key = PrisonerKey.Person(1),
                HoldSite = HoldSiteKind.PlayerBase,
                HoldSiteId = 10UL,
                HoldPointId = 5L,
                Restraint = RestraintQuality.Q0,
                Hunger01 = 0f,
                Mood01 = 0.5f,
                Resistance = 50f,
                HpFraction = 1f,
                Awake = true,
                LastFedDay = -1
            };
        }

        private static HourContext Context()
        {
            return new HourContext
            {
                GameHour = 100,
                Coverage = 0f,
                CurrentDay = 4,
                Onscreen = false,
                GuardCount = 1,
                Skills = new PrisonerSkills { Lockpicking = 10, Strength = 40 }
            };
        }

        [Test]
        public void StepHour_IncrementsHoursHeld()
        {
            var r = Prisoner();
            var rng = new ScriptedRandom(0.99f);
            PrisonRules.StepHour(ref r, Context(), new PrisonTuning(), rng);
            Assert.That(r.HoursHeld, Is.EqualTo(1f));
        }

        [Test]
        public void StepHour_AsleepMakesNoDraws()
        {
            var r = Prisoner();
            r.Awake = false;
            var rng = new ScriptedRandom();
            var result = PrisonRules.StepHour(ref r, Context(), new PrisonTuning(), rng);
            Assert.That(rng.Draws, Is.EqualTo(0));
            Assert.That(result.Attempted, Is.False);
            Assert.That(result.Stage, Is.EqualTo(EscapeStage.None));
        }

        [Test]
        public void StepHour_OffscreenSuccessDrawsAttemptThenBreakThenCatch()
        {
            var r = Prisoner();
            var rng = new ScriptedRandom(0f, 0f, 0f);
            var result = PrisonRules.StepHour(ref r, Context(), new PrisonTuning(), rng);

            Assert.That(rng.Draws, Is.EqualTo(3), "attempt, break, offscreen catch");
            Assert.That(result.Attempted, Is.True);
            Assert.That(result.Stage, Is.EqualTo(EscapeStage.Caught));
            Assert.That(r.Resistance, Is.EqualTo(55f).Within(0.1f), "resistance gain after a caught escape");
            Assert.That(r.EscapeCooldownUntilHour, Is.EqualTo(124.0));
        }

        [Test]
        public void StepHour_OnscreenSuccessNeedsLiveEscapeInTwoDraws()
        {
            var r = Prisoner();
            var c = Context();
            c.Onscreen = true;
            var rng = new ScriptedRandom(0f, 0f);
            var result = PrisonRules.StepHour(ref r, c, new PrisonTuning(), rng);

            Assert.That(rng.Draws, Is.EqualTo(2), "attempt then break; the runtime owns the get-out");
            Assert.That(result.Attempted, Is.True);
            Assert.That(result.Stage, Is.EqualTo(EscapeStage.NeedsLiveEscape));
        }

        [Test]
        public void StepHour_NoAttemptConsumesOnlyTheAttemptDraw()
        {
            var r = Prisoner();
            var rng = new ScriptedRandom(0.99f);
            var result = PrisonRules.StepHour(ref r, Context(), new PrisonTuning(), rng);

            Assert.That(rng.Draws, Is.EqualTo(1));
            Assert.That(result.Attempted, Is.False);
        }

        [Test]
        public void StepHour_FailedBreakRaisesResistanceAndLowersMood()
        {
            var r = Prisoner();
            var rng = new ScriptedRandom(0f, 0.99f);
            var result = PrisonRules.StepHour(ref r, Context(), new PrisonTuning(), rng);

            Assert.That(rng.Draws, Is.EqualTo(2));
            Assert.That(result.Stage, Is.EqualTo(EscapeStage.BreakFailed));
            Assert.That(r.Resistance, Is.EqualTo(55f).Within(0.1f));
            Assert.That(r.Mood01, Is.EqualTo(0.42f).Within(1e-6f));
        }

        [Test]
        public void Starvation_DiesAroundDayFive()
        {
            var t = new PrisonTuning();
            var r = Prisoner();
            r.Awake = false;
            r.Hunger01 = 0f;
            r.HpFraction = 1f;

            var c = new HourContext { GameHour = 0, Onscreen = false };
            var rng = new TestRandom(12345u);
            var died = false;
            var diedAtHour = 0;
            for (var hour = 1; hour <= 400; hour++)
            {
                c.GameHour = hour;
                c.CurrentDay = hour / 24;
                c.FedThisHour = false;
                var result = PrisonRules.StepHour(ref r, c, t, rng);
                if (result.Died)
                {
                    died = true;
                    diedAtHour = hour;
                    break;
                }
            }

            Assert.That(died, Is.True, "never fed should starve");
            Assert.That(diedAtHour >= 110 && diedAtHour <= 150, Is.True, "died at hour " + diedAtHour);
            Assert.That(r.HpFraction, Is.EqualTo(0f));
        }

        [Test]
        public void FedEveryDay_NeverDiesInThirtyDays()
        {
            var t = new PrisonTuning();
            var r = Prisoner();
            r.Awake = false;

            var c = new HourContext { GameHour = 0, Onscreen = false };
            var rng = new TestRandom(999u);
            var died = false;
            for (var hour = 1; hour <= 720; hour++)
            {
                c.GameHour = hour;
                c.CurrentDay = hour / 24;
                c.FedThisHour = hour % 24 == 0;
                died |= PrisonRules.StepHour(ref r, c, t, rng).Died;
            }

            Assert.That(died, Is.False);
            Assert.That(r.Hunger01, Is.LessThan(1f));
        }

        [Test]
        public void LabourAndFedDay_ApplyMoodAndInjuryHelpers()
        {
            var t = new PrisonTuning();
            var r = Prisoner();
            r.Mood01 = 0.1f;
            r.InjuryHp = 0.05f;

            PrisonRules.ApplyLabourDay(ref r, t);
            PrisonRules.ApplyFedDayHealing(ref r, t);

            Assert.That(r.Mood01, Is.EqualTo(0.05f).Within(1e-6f));
            Assert.That(r.InjuryHp, Is.EqualTo(0.04f).Within(1e-6f));
        }
    }
}
