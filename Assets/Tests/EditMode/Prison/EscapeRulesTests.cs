// Scope: coverage, attempt, break, catch and offscreen-catch formulas.
using System;
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>Pins the escape formulas and their clamps.</summary>
    public sealed class EscapeRulesTests
    {
        private static PrisonerRecord Raider()
        {
            return new PrisonerRecord
            {
                Key = PrisonerKey.Person(1),
                HoldSite = HoldSiteKind.PlayerBase,
                HoldSiteId = 10UL,
                HoldPointId = 5L,
                Restraint = RestraintQuality.Q2,
                Hunger01 = 0f,
                Mood01 = 0.5f,
                Resistance = 50f,
                HpFraction = 1f,
                Awake = true
            };
        }

        private static HourContext Context()
        {
            return new HourContext
            {
                GameHour = 100,
                Coverage = 0.5f,
                FedThisHour = false,
                CurrentDay = 4,
                Onscreen = true,
                GuardCount = 1,
                UnderAttack = false,
                Skills = new PrisonerSkills { Lockpicking = 10, Strength = 40, Stealth = 40, Agility = 30 }
            };
        }

        [Test]
        public void Coverage_IsZeroWithoutGuardsAndCapsAtOne()
        {
            Assert.That(PrisonRules.CoverageOf(0, 5), Is.EqualTo(0f));
            Assert.That(PrisonRules.CoverageOf(0, 0), Is.EqualTo(0f));
            Assert.That(PrisonRules.CoverageOf(2, 1), Is.EqualTo(1f));
            Assert.That(PrisonRules.CoverageOf(1, 4), Is.EqualTo(0.25f));
            Assert.That(PrisonRules.CoverageOf(5, 0), Is.EqualTo(1f));
        }

        [Test]
        public void SkillAndDesperation_MatchFormula()
        {
            var skills = new PrisonerSkills { Lockpicking = 10, Strength = 40 };
            Assert.That(PrisonRules.SkillFactor(skills), Is.EqualTo(0.8f).Within(1e-6f));

            var record = Raider();
            record.Hunger01 = 0.4f;
            record.Mood01 = 0.2f;
            Assert.That(PrisonRules.Desperation(record), Is.EqualTo(0.6f).Within(1e-6f));
        }

        [Test]
        public void Attempt_IsZeroWhenAsleep()
        {
            var r = Raider();
            r.Awake = false;
            Assert.That(PrisonRules.EscapeAttemptChance(r, Context(), new PrisonTuning()), Is.EqualTo(0f));
        }

        [Test]
        public void Attempt_IsZeroOnCooldown()
        {
            var r = Raider();
            r.EscapeCooldownUntilHour = 150.0;
            Assert.That(PrisonRules.EscapeAttemptChance(r, Context(), new PrisonTuning()), Is.EqualTo(0f));
        }

        [Test]
        public void Attempt_LowHealthHalvesTheChance()
        {
            var t = new PrisonTuning();
            var healthy = Raider();
            var wounded = Raider();
            wounded.HpFraction = 0.2f;

            var full = PrisonRules.EscapeAttemptChance(healthy, Context(), t);
            var low = PrisonRules.EscapeAttemptChance(wounded, Context(), t);
            Assert.That(low, Is.EqualTo(full * t.LowHpAttemptFactor).Within(1e-7f));
        }

        [Test]
        public void Attempt_ClampsAtMaxAttemptPerHour()
        {
            var t = new PrisonTuning();
            t.BaseAttemptPerHour = 10f;
            var r = Raider();
            r.Restraint = RestraintQuality.Q0;
            var c = Context();
            c.Coverage = 0f;

            Assert.That(PrisonRules.EscapeAttemptChance(r, c, t), Is.EqualTo(t.MaxAttemptPerHour));
        }

        [Test]
        public void Attempt_LabourPinsRestraintToLabourQuality()
        {
            var t = new PrisonTuning();
            var labouring = Raider();
            labouring.Restraint = RestraintQuality.Q3;
            labouring.Labour = true;

            var q1 = Raider();
            q1.Restraint = RestraintQuality.Q1;
            q1.Labour = false;

            var q3 = Raider();
            q3.Restraint = RestraintQuality.Q3;
            q3.Labour = false;

            var labourChance = PrisonRules.EscapeAttemptChance(labouring, Context(), t);
            Assert.That(labourChance, Is.EqualTo(PrisonRules.EscapeAttemptChance(q1, Context(), t)));
            Assert.That(labourChance, Is.GreaterThan(PrisonRules.EscapeAttemptChance(q3, Context(), t)));
        }

        [Test]
        public void Attempt_FactionSiteCompoundsDailyChance()
        {
            var t = new PrisonTuning();
            var r = Raider();
            r.HoldSite = HoldSiteKind.FactionSite;

            var hourly = PrisonRules.EscapeAttemptChance(r, Context(), t);
            var undoubled = Math.Pow(1.0 - hourly, 24.0);
            Assert.That(undoubled, Is.EqualTo(0.96).Within(1e-4));
        }

        [Test]
        public void Attempt_FactionSiteDoublesUnderAttack()
        {
            var t = new PrisonTuning();
            var r = Raider();
            r.HoldSite = HoldSiteKind.FactionSite;
            var c = Context();
            c.UnderAttack = true;

            var hourly = PrisonRules.EscapeAttemptChance(r, c, t);
            Assert.That(Math.Pow(1.0 - hourly, 24.0), Is.EqualTo(0.92).Within(1e-4));
        }

        [Test]
        public void BreakChance_DefaultCurve()
        {
            var t = new PrisonTuning();
            Assert.That(PrisonRules.BreakRestraintChance(RestraintQuality.Q0, t), Is.EqualTo(0.8f).Within(1e-6f));
            Assert.That(PrisonRules.BreakRestraintChance(RestraintQuality.Q1, t), Is.EqualTo(0.6f).Within(1e-6f));
            Assert.That(PrisonRules.BreakRestraintChance(RestraintQuality.Q2, t), Is.EqualTo(0.4f).Within(1e-6f));
            Assert.That(PrisonRules.BreakRestraintChance(RestraintQuality.Q3, t), Is.EqualTo(0.2f).Within(1e-6f));
        }

        [Test]
        public void CatchChance_ClampsBothEnds()
        {
            var t = new PrisonTuning();
            var raider = new PrisonerSkills { Stealth = 80, Agility = 20 };
            Assert.That(PrisonRules.CatchChance(30, raider, t), Is.EqualTo(0.05f).Within(1e-6f));

            var clumsy = new PrisonerSkills { Stealth = 10, Agility = 5 };
            Assert.That(PrisonRules.CatchChance(90, clumsy, t), Is.EqualTo(0.95f).Within(1e-6f));
        }

        [Test]
        public void OffscreenCatch_HasZeroWithoutGuardsAndCompounds()
        {
            var t = new PrisonTuning();
            Assert.That(PrisonRules.OffscreenCatchChance(0, t), Is.EqualTo(0f));
            Assert.That(PrisonRules.OffscreenCatchChance(-2, t), Is.EqualTo(0f));
            Assert.That(PrisonRules.OffscreenCatchChance(2, t), Is.EqualTo(0.91f).Within(1e-6f));
        }

        [Test]
        public void MoodTarget_AndEffectiveRestraint_MatchFormula()
        {
            var t = new PrisonTuning();
            var r = Raider();
            r.Hunger01 = 0.5f;
            r.HpFraction = 0.5f;
            r.Restraint = RestraintQuality.Q2;
            r.Labour = true;

            var expected = 0.6f - (0.4f * 0.5f) - (0.2f * 0.5f) - (0.05f * 2) - 0.05f;
            Assert.That(PrisonRules.MoodTarget(r), Is.EqualTo(expected).Within(1e-6f));
            Assert.That(PrisonRules.EffectiveRestraint(r, t), Is.EqualTo(RestraintQuality.Q1));
        }
    }
}
