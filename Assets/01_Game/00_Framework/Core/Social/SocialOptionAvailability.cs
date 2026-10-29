// Option gating per PLAN 4/7: every unmet requirement is a UI lock reason, never a silent refusal.
namespace Zombera.Social
{
    public static class SocialOptionAvailability
    {
        public static SocialLockReason Check(
            in SocialCheckContext context,
            NpcProfile profile,
            NpcSocialState state,
            SocialOptionDefinition option)
        {
            if (option == null || state == null)
            {
                return SocialLockReason.NotOpenToThat;
            }

            SocialRequirements requirements = option.Requirements;
            if (IsHiddenByWantedLevel(context, requirements))
            {
                return SocialLockReason.Hidden;
            }

            if (state.Trust < requirements.MinTrust)
            {
                return SocialLockReason.NeedsTrust;
            }

            if ((int)state.Stage < (int)requirements.MinStage)
            {
                return SocialLockReason.NotYet;
            }

            if (IsRefusalLocked(context, state, option))
            {
                return SocialLockReason.NotYet;
            }

            if (IsCooldownLocked(context, state, option))
            {
                return SocialLockReason.AskedToday;
            }

            if (requirements.SquadCapacity && !context.SquadHasRoom)
            {
                return SocialLockReason.SquadFull;
            }

            if (requirements.RomanceOpen && (profile == null || !profile.RomanceOpen))
            {
                return SocialLockReason.NotOpenToThat;
            }

            if (requirements.AdultOnly && (profile == null || profile.Age < SocialTuning.MinProfileAge))
            {
                return SocialLockReason.NotOpenToThat;
            }

            return SocialLockReason.None;
        }

        public static bool IsAvailable(
            in SocialCheckContext context,
            NpcProfile profile,
            NpcSocialState state,
            SocialOptionDefinition option)
        {
            return Check(context, profile, state, option) == SocialLockReason.None;
        }

        /// <summary>True when the option is offered at all; false when the UI must drop it rather than lock it.</summary>
        public static bool IsVisible(
            in SocialCheckContext context,
            NpcProfile profile,
            NpcSocialState state,
            SocialOptionDefinition option)
        {
            return Check(context, profile, state, option) != SocialLockReason.Hidden;
        }

        /// <summary>Hidden is not a lock reason: a hidden option is not rendered, a locked one is rendered greyed out.</summary>
        public static bool IsHidden(SocialLockReason reason)
        {
            return reason == SocialLockReason.Hidden;
        }

        private static bool IsHiddenByWantedLevel(in SocialCheckContext context, SocialRequirements requirements)
        {
            if (context.WantedStars < requirements.MinWantedStars)
            {
                return true;
            }

            // A hand-built SocialRequirements leaves MaxWantedStars at 0; treat that as the 5-star default.
            int maxStars = requirements.MaxWantedStars > 0 ? requirements.MaxWantedStars : SocialTuning.MaxWantedStars;
            if (context.WantedStars > maxStars)
            {
                return true;
            }

            return requirements.RequiresCurrency && !context.HasCurrency;
        }

        public static string Describe(SocialLockReason reason)
        {
            return SocialEnumText.LockReason(reason);
        }

        private static bool IsRefusalLocked(in SocialCheckContext context, NpcSocialState state, SocialOptionDefinition option)
        {
            if (option.Id != SocialOptionId.Recruit || state.RefusedRecruitUntilDay < 0)
            {
                return false;
            }

            return context.Day < state.RefusedRecruitUntilDay;
        }

        private static bool IsCooldownLocked(in SocialCheckContext context, NpcSocialState state, SocialOptionDefinition option)
        {
            int cooldownDays = option.Requirements.CooldownDays;
            if (cooldownDays <= 0)
            {
                return false;
            }

            int lastDay = state.LastAskDay(option.Id);
            if (lastDay < 0)
            {
                return false;
            }

            return context.Day - lastDay < cooldownDays;
        }
    }
}
