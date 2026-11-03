// Scope: escape chance, break, catch and the ordered hourly step.
using System;

namespace Zombera.Prison
{
    /// <summary>Stateless prison rules. Every random decision goes through the supplied random source.</summary>
    public static partial class PrisonRules
    {
        /// <summary>Hourly chance of starting an escape attempt.</summary>
        public static float EscapeAttemptChance(in PrisonerRecord r, in HourContext c, PrisonTuning t)
        {
            if (!r.Awake || c.GameHour < r.EscapeCooldownUntilHour)
            {
                return 0f;
            }

            var skill = SkillFactor(c.Skills);
            float chance;
            if (r.HoldSite == HoldSiteKind.FactionSite)
            {
                var daily = t.CampPassiveDailyChance * skill;
                if (c.UnderAttack)
                {
                    daily *= t.CampUnderAttackMultiplier;
                }

                daily = Clamp(daily, 0f, 0.95f);
                chance = (float)(1.0 - Math.Pow(1.0 - daily, 1.0 / 24.0));
            }
            else
            {
                var quality = EffectiveRestraint(r, t);
                var coverage = Clamp01(c.Coverage);
                chance = t.BaseAttemptPerHour
                    * t.RestraintFactor[(int)quality]
                    * (1f - (t.CoverageWeight * coverage))
                    * (1f + Desperation(r))
                    * skill;
            }

            if (r.HpFraction < t.LowHpThreshold)
            {
                chance *= t.LowHpAttemptFactor;
            }

            return Clamp(chance, 0f, t.MaxAttemptPerHour);
        }

        /// <summary>Chance that a break attempt beats the restraint.</summary>
        public static float BreakRestraintChance(RestraintQuality q, PrisonTuning t)
        {
            return Clamp(t.BreakBase - (t.BreakPerQuality * (int)q), 0f, 1f);
        }

        /// <summary>Chance a guard catches a live escapee from their vigilance against stealth or agility.</summary>
        public static float CatchChance(int guardVigilance, in PrisonerSkills s, PrisonTuning t)
        {
            var evasion = s.Stealth > s.Agility ? s.Stealth : s.Agility;
            var chance = t.CatchBase + ((guardVigilance - evasion) / 100f);
            return Clamp(chance, t.CatchMin, t.CatchMax);
        }

        /// <summary>Chance the offscreen guards catch an escapee; zero without guards.</summary>
        public static float OffscreenCatchChance(int guardCount, PrisonTuning t)
        {
            if (guardCount <= 0)
            {
                return 0f;
            }

            var miss = Math.Pow(1.0 - t.OffscreenCatchPerGuard, guardCount);
            return (float)(1.0 - miss);
        }

        /// <summary>Runs one game hour of hunger, mood, resistance and escape for a prisoner.</summary>
        public static HourResult StepHour(
            ref PrisonerRecord r,
            in HourContext c,
            PrisonTuning t,
            Zombera.Core.IRandomSource rng)
        {
            var result = new HourResult();
            r.HoursHeld += 1f;
            AdvanceHunger(ref r, c, t);
            if (r.Hunger01 >= 1f)
            {
                r.HpFraction -= t.StarvingHpLossPerHour;
                if (r.HpFraction <= 0f)
                {
                    r.HpFraction = 0f;
                    result.Died = true;
                    return result;
                }
            }

            DriftMood(ref r, t);
            DecayResistance(ref r, c, t);
            ResolveEscape(ref r, c, t, rng, ref result);
            return result;
        }

        private static void AdvanceHunger(ref PrisonerRecord r, in HourContext c, PrisonTuning t)
        {
            if (c.FedThisHour)
            {
                r.Hunger01 = 0f;
                r.LastFedDay = c.CurrentDay;
                return;
            }

            r.Hunger01 += t.HungerPerHour;
            if (r.Hunger01 > 1f)
            {
                r.Hunger01 = 1f;
            }
        }

        private static void DriftMood(ref PrisonerRecord r, PrisonTuning t)
        {
            var target = MoodTarget(r);
            var delta = target - r.Mood01;
            if (delta > t.MoodDriftPerHour)
            {
                delta = t.MoodDriftPerHour;
            }
            else if (delta < -t.MoodDriftPerHour)
            {
                delta = -t.MoodDriftPerHour;
            }

            r.Mood01 = Clamp01(r.Mood01 + delta);
        }

        private static void DecayResistance(ref PrisonerRecord r, in HourContext c, PrisonTuning t)
        {
            var perDay = t.ResistanceDecayBasePerDay + (t.ResistanceDecayLowMoodPerDay * (1f - r.Mood01));
            var perHour = perDay / 24f;
            if (r.Hunger01 > t.StarveResistanceThreshold)
            {
                perHour *= t.StarveResistanceMultiplier;
            }

            if (r.Labour && r.LastFedDay == c.CurrentDay)
            {
                perHour += t.LabourResistanceDropPerFedDay / 24f;
            }

            r.Resistance -= perHour;
            if (r.Resistance < 0f)
            {
                r.Resistance = 0f;
            }
        }

        // Draw order, pinned by StepHourTests:
        //   1) attempt roll, every hour the prisoner is awake and off cooldown, even at chance 0;
        //   2) break roll, only after the attempt roll succeeded;
        //   3) offscreen catch roll, only after a successful break when the prisoner is offscreen.
        // An onscreen success stops after two draws because the live runtime owns the get-out.
        private static void ResolveEscape(
            ref PrisonerRecord r,
            in HourContext c,
            PrisonTuning t,
            Zombera.Core.IRandomSource rng,
            ref HourResult result)
        {
            if (!r.Awake || c.GameHour < r.EscapeCooldownUntilHour)
            {
                return;
            }

            var chance = EscapeAttemptChance(r, c, t);
            if (rng.NextFloat01() >= chance)
            {
                return;
            }

            result.Attempted = true;
            r.EscapeCooldownUntilHour = c.GameHour + t.CooldownHours;

            if (rng.NextFloat01() >= BreakRestraintChance(EffectiveRestraint(r, t), t))
            {
                ApplyFailedBreak(ref r, t);
                result.Stage = EscapeStage.BreakFailed;
                return;
            }

            if (c.Onscreen)
            {
                result.Stage = EscapeStage.NeedsLiveEscape;
                return;
            }

            if (rng.NextFloat01() < OffscreenCatchChance(c.GuardCount, t))
            {
                RaiseResistance(ref r, t.FailedBreakResistanceGain);
                result.Stage = EscapeStage.Caught;
                return;
            }

            result.Stage = EscapeStage.Escaped;
        }

        private static void ApplyFailedBreak(ref PrisonerRecord r, PrisonTuning t)
        {
            r.Mood01 -= t.FailedBreakMoodLoss;
            if (r.Mood01 < 0f)
            {
                r.Mood01 = 0f;
            }

            RaiseResistance(ref r, t.FailedBreakResistanceGain);
        }

        private static void RaiseResistance(ref PrisonerRecord r, float amount)
        {
            r.Resistance += amount;
            if (r.Resistance > 100f)
            {
                r.Resistance = 100f;
            }
        }
    }
}
