// Pure payload for the social outcome event (PLAN 5e): the Unity host copies these fields into its
// CoreEventBus IGameEvent struct, so no Unity type and no logic lives in the core.
namespace Zombera.Social
{
    public struct SocialOutcomeEventData
    {
        public string NpcKey;
        public int PersonId;

        /// <summary>Wire id of the option ("police_bribe", "recruit", ...), i.e. <see cref="SocialEnumText.Option"/>.</summary>
        public string OptionId;

        public SocialOutcome Outcome;
        public bool Success;
        public int Chance;

        public static SocialOutcomeEventData FromCheck(
            string npcKey,
            int personId,
            SocialOptionId option,
            in SocialCheckResult result)
        {
            return new SocialOutcomeEventData
            {
                NpcKey = npcKey,
                PersonId = personId,
                OptionId = SocialEnumText.Option(option),
                Outcome = result.Outcome,
                Success = result.Success,
                Chance = result.Chance
            };
        }
    }
}
