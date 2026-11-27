// Fail flavour (PLAN 7): scared > angry > refuse, evaluated in that order before a failure line is picked.
namespace Zombera.Social
{
    public static class FailFlavourRules
    {
        public static FailFlavour Resolve(NpcProfile profile, NpcSocialState state, in SocialCheckContext context)
        {
            if (context.Fear >= SocialTuning.FearScaredThreshold || context.Aiming)
            {
                return FailFlavour.Scared;
            }

            bool hotHeaded = profile != null && profile.HasTrait("hot-headed");
            bool annoyed = state != null && state.Annoyance >= SocialTuning.AnnoyanceAngryThreshold;
            if (hotHeaded || annoyed || context.Trust <= SocialTuning.TrustAngryThreshold)
            {
                return FailFlavour.Angry;
            }

            return FailFlavour.Refuse;
        }
    }
}
