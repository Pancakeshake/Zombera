// The skill check (PLAN 7): chance from terms, one roll, roll-space crit bands and the margin used by beg/stage credit.
using System;

namespace Zombera.Social
{
    public struct SocialCheckResult
    {
        public SocialOutcome Outcome;
        public int Chance;
        public float Roll;
        public float Margin01;

        public bool Success
        {
            get { return Outcome == SocialOutcome.Success || Outcome == SocialOutcome.CritSuccess; }
        }
    }

    public static class SocialCheckModel
    {
        /// <summary>N(level) = (level - 1) / 99 * 100: level 1 is 0, level 100 is 100.</summary>
        public static float Normalise(int level)
        {
            if (level <= 1)
            {
                return 0f;
            }

            if (level >= 100)
            {
                return 100f;
            }

            return (level - 1) * (100f / 99f);
        }

        public static int ComputeChance(in SocialCheckContext context, SocialOptionDefinition option)
        {
            if (option == null)
            {
                throw new ArgumentNullException(nameof(option));
            }

            if (option.NoCheck)
            {
                // No chance maths at all: a no-check option never crits and never fails.
                return SocialTuning.NoCheckChance;
            }

            float raw = option.BaseChance
                + SkillTerm(context, option.Skills)
                + StateTerm(context, option)
                + TraitTerm(context, option)
                + StageTerm(context, option.StageDeltas)
                + ContextTerm(context, option)
                - SocialTuning.RepeatPenaltyPerAsk * context.RepeatCountToday;

            if (option.ResistKind != SocialResistKind.None)
            {
                raw -= SocialTuning.NpcResistWeight * Normalise(context.NpcResistLevel);
            }

            return SocialTuning.ChanceFromRaw(raw);
        }

        public static SocialCheckResult Resolve(in SocialCheckContext context, SocialOptionDefinition option, ISocialRandom random)
        {
            if (option == null)
            {
                throw new ArgumentNullException(nameof(option));
            }

            if (option.NoCheck)
            {
                return new SocialCheckResult
                {
                    Outcome = SocialOutcome.Success,
                    Chance = SocialTuning.NoCheckChance,
                    Roll = 0f,
                    Margin01 = 1f
                };
            }

            int chance = ComputeChance(context, option);
            float roll = random == null ? 0f : random.NextFloat01() * 100f;
            if (roll < 0f)
            {
                roll = 0f;
            }

            if (roll > 99.99999f)
            {
                roll = 99.99999f;
            }

            float critBand = option.CritBand > 0f ? option.CritBand : SocialTuning.DefaultCritBand;
            var result = new SocialCheckResult { Chance = chance, Roll = roll };
            float margin;
            if (roll < chance * critBand)
            {
                result.Outcome = SocialOutcome.CritSuccess;
                margin = (chance - roll) / chance;
            }
            else if (roll < chance)
            {
                result.Outcome = SocialOutcome.Success;
                margin = (chance - roll) / chance;
            }
            else if (roll >= 100f - (100f - chance) * critBand)
            {
                result.Outcome = SocialOutcome.CritFail;
                margin = (roll - chance) / (100f - chance);
            }
            else
            {
                result.Outcome = SocialOutcome.Fail;
                margin = (roll - chance) / (100f - chance);
            }

            result.Margin01 = SocialTuning.Clamp01(margin);
            return result;
        }

        private static float SkillTerm(in SocialCheckContext context, SocialSkillWeight[] skills)
        {
            if (skills == null)
            {
                return 0f;
            }

            float sum = 0f;
            for (int i = 0; i < skills.Length; i++)
            {
                sum += skills[i].Weight * Normalise(context.GetSkillLevel(skills[i].Skill));
            }

            return sum;
        }

        private static float StateTerm(in SocialCheckContext context, SocialOptionDefinition option)
        {
            float sum = 0f;
            if (option.TrustWeight != 0f)
            {
                sum += option.TrustWeight * context.Trust;
            }

            if (option.FearWeight != 0f)
            {
                sum += option.FearWeight * context.Fear;
            }

            if (context.ZombiesNear30 > 0 && option.FearWeightIfZombiesNear30 != 0f)
            {
                sum += option.FearWeightIfZombiesNear30 * context.Fear;
            }

            if (option.MoodWeight != 0f)
            {
                sum += option.MoodWeight * context.Mood;
            }

            if (option.AttractionWeight != 0f)
            {
                sum += option.AttractionWeight * context.Attraction;
            }

            if (option.WealthWeight != 0f)
            {
                sum += option.WealthWeight * (context.Wealth - option.WealthCenter);
            }

            if (option.HungerWeight != 0f)
            {
                sum += option.HungerWeight * context.Hunger;
            }

            return sum;
        }

        private static float TraitTerm(in SocialCheckContext context, SocialOptionDefinition option)
        {
            float sum = TraitDeltaSum(option.TraitDeltas, context.TraitMask);
            if (context.ZombiesNear30 > 0)
            {
                sum += TraitDeltaSum(option.TraitDeltasIfZombiesNear30, context.TraitMask);
            }

            return sum;
        }

        private static float TraitDeltaSum(SocialTraitDelta[] deltas, int traitMask)
        {
            if (deltas == null)
            {
                return 0f;
            }

            float sum = 0f;
            for (int i = 0; i < deltas.Length; i++)
            {
                if ((traitMask & (1 << deltas[i].TraitIndex)) != 0)
                {
                    sum += deltas[i].Delta;
                }
            }

            return sum;
        }

        private static float StageTerm(in SocialCheckContext context, SocialStageDelta[] deltas)
        {
            if (deltas == null)
            {
                return 0f;
            }

            float sum = 0f;
            for (int i = 0; i < deltas.Length; i++)
            {
                if ((int)deltas[i].Stage == context.RelationshipStage)
                {
                    sum += deltas[i].Delta;
                }
            }

            return sum;
        }

        private static float ContextTerm(in SocialCheckContext context, SocialOptionDefinition option)
        {
            float sum = option.FactionStandingWeight * context.FactionStanding;
            if (context.Armed)
            {
                sum += option.ArmedDelta;
            }

            if (context.Drawn)
            {
                sum += option.DrawnDelta;
            }

            if (context.Aiming)
            {
                sum += option.AimingDelta;
            }

            if (context.WitnessedTheft)
            {
                sum += option.WitnessedTheftDelta;
            }

            if (context.AlreadyFollowing)
            {
                sum += option.AlreadyFollowingDelta;
            }

            if (context.PlayerOwnsHome)
            {
                sum += option.PlayerOwnsHomeDelta;
            }

            if (context.Fear >= SocialTuning.FearAtLeast50)
            {
                sum += option.FearAtLeast50Delta;
            }

            if (context.Fear >= SocialTuning.FearAtLeast60)
            {
                sum += option.FearAtLeast60Delta;
            }

            if (context.Hunger >= SocialTuning.HungerAtLeast70)
            {
                sum += option.HungerAtLeast70Delta;
            }

            return sum;
        }
    }
}
