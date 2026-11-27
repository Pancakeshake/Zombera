// Applies the resolved consequence to social state (PLAN 5e consequences, beg amount formula, cooldowns, stage credit).
using System;

namespace Zombera.Social
{
    public struct SocialConsequenceResult
    {
        public SocialEffect Effect;
        public int StandingDelta;
        public int BegAmount;
        public SocialXpAward[] Xp;
        public int XpCount;
        public bool Success;
    }

    public static class SocialConsequenceApplier
    {
        public static SocialConsequenceResult Apply(
            SocialOptionDefinition option,
            in SocialCheckResult result,
            NpcProfile profile,
            NpcSocialState state,
            in SocialCheckContext context,
            int npcCash = -1)
        {
            if (option == null)
            {
                throw new ArgumentNullException(nameof(option));
            }

            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            SocialConsequence consequence = option.ConsequenceFor(result.Outcome);
            ApplyStateDeltas(consequence.StateDeltas, state);
            state.SetLastAskDay(option.Id, context.Day);
            if (consequence.SetRefusedUntilDays > 0)
            {
                state.RefusedRecruitUntilDay = context.Day + consequence.SetRefusedUntilDays;
            }

            if (context.RepeatCountToday > 0)
            {
                state.Annoyance += SocialTuning.RepeatAnnoyance;
            }

            state.TimesTalked++;
            state.KnownName = true;
            if (result.Success)
            {
                ApplyStageCredit(option, state);
            }

            state.Clamp();
            return new SocialConsequenceResult
            {
                Effect = consequence.Effect,
                StandingDelta = consequence.StandingDelta,
                BegAmount = consequence.Effect == SocialEffect.GiveCash ? ComputeBegAmount(profile, result, npcCash) : 0,
                Xp = consequence.Xp,
                XpCount = consequence.Xp == null ? 0 : consequence.Xp.Length,
                Success = result.Success
            };
        }

        /// <summary>
        /// round(cash * (BegBaseFraction + BegMarginFraction * margin01)) clamped to min(BegMinAmount, cash)..cash,
        /// then multiplied by BegCritMultiplier on a crit (still capped at the carried cash).
        /// Chance numbers are untouched (P0d F6); only the amount side moved.
        /// </summary>
        /// <param name="npcCash">money-trade's live wallet when it knows the NPC; -1 falls back to the profile's cash.</param>
        public static int ComputeBegAmount(NpcProfile profile, in SocialCheckResult result, int npcCash = -1)
        {
            int cash = npcCash >= 0 ? npcCash : (profile == null ? 0 : profile.Cash);
            if (cash <= 0)
            {
                return 0;
            }

            // The floor never exceeds what the NPC carries: a 5-cash NPC cannot hand over BegMinAmount 20.
            int floor = System.Math.Min(SocialTuning.BegMinAmount, cash);
            float fraction = SocialTuning.BegBaseFraction + SocialTuning.BegMarginFraction * result.Margin01;
            int amount = SocialTuning.Clamp(SocialTuning.RoundToInt(cash * fraction), floor, cash);
            if (result.Outcome == SocialOutcome.CritSuccess)
            {
                amount = SocialTuning.Clamp(amount * SocialTuning.BegCritMultiplier, floor, cash);
            }

            return amount;
        }

        private static void ApplyStateDeltas(SocialStateDelta[] deltas, NpcSocialState state)
        {
            if (deltas == null)
            {
                return;
            }

            for (int i = 0; i < deltas.Length; i++)
            {
                switch (deltas[i].Field)
                {
                    case SocialStateField.Trust:
                        state.Trust += deltas[i].Delta;
                        break;
                    case SocialStateField.Fear:
                        state.Fear += deltas[i].Delta;
                        break;
                    case SocialStateField.Mood:
                        state.Mood += deltas[i].Delta;
                        break;
                    case SocialStateField.Attraction:
                        state.Attraction += deltas[i].Delta;
                        break;
                    case SocialStateField.Annoyance:
                        state.Annoyance += deltas[i].Delta;
                        break;
                }
            }
        }

        private static void ApplyStageCredit(SocialOptionDefinition option, NpcSocialState state)
        {
            if (option.Id == SocialOptionId.Seduce)
            {
                state.SeduceSuccesses++;
                if (state.SeduceSuccesses >= SocialTuning.SeduceSuccessesPerStage)
                {
                    state.SeduceSuccesses = 0;
                    state.Stage = SocialTuning.NextStage(state.Stage);
                    return;
                }
            }

            RelationshipStage byTrust = SocialTuning.StageForTrust(state.Trust);
            if ((int)byTrust > (int)state.Stage)
            {
                state.Stage = SocialTuning.NextStage(state.Stage);
            }
        }
    }
}
