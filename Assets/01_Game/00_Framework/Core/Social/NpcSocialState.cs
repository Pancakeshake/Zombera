// Dynamic, save-sparse social state for an NPC the player has actually talked to (PLAN 5b).
namespace Zombera.Social
{
    public sealed class NpcSocialState
    {
        public NpcKey Key;
        public int Trust;
        public int Fear;
        public int Mood;
        public int Attraction;
        public RelationshipStage Stage;
        public float FollowerUntilGameHour;
        public int LastBegDay = -1;
        public int LastRecruitAskDay = -1;
        public int LastSeduceDay = -1;
        public int RefusedRecruitUntilDay = -1;
        public int Annoyance;
        public int TimesTalked;
        public int SeduceSuccesses;
        public bool KnownName;

        /// <summary>Fresh state for an untouched NPC: base stats from the profile, always a Stranger.</summary>
        public static NpcSocialState CreateDefault(in NpcKey key, NpcProfile profile)
        {
            var state = new NpcSocialState
            {
                Key = key,
                Stage = RelationshipStage.Stranger,
                LastBegDay = -1,
                LastRecruitAskDay = -1,
                LastSeduceDay = -1,
                RefusedRecruitUntilDay = -1
            };

            if (profile != null)
            {
                state.Trust = SocialTuning.Clamp(profile.BaseStats.Trust, SocialTuning.TrustMin, SocialTuning.TrustMax);
                state.Fear = SocialTuning.Clamp(profile.BaseStats.Fear, SocialTuning.FearMin, SocialTuning.FearMax);
                state.Mood = SocialTuning.Clamp(profile.BaseStats.Mood, SocialTuning.MoodMin, SocialTuning.MoodMax);
                state.Attraction = SocialTuning.Clamp(profile.BaseStats.Attraction, 0, SocialTuning.AttractionMax);
            }

            return state;
        }

        public void Clamp()
        {
            Trust = SocialTuning.Clamp(Trust, SocialTuning.TrustMin, SocialTuning.TrustMax);
            Fear = SocialTuning.Clamp(Fear, SocialTuning.FearMin, SocialTuning.FearMax);
            Mood = SocialTuning.Clamp(Mood, SocialTuning.MoodMin, SocialTuning.MoodMax);
            Attraction = SocialTuning.Clamp(Attraction, 0, SocialTuning.AttractionMax);
            Annoyance = SocialTuning.Clamp(Annoyance, 0, SocialTuning.MaxAnnoyance);
            if (TimesTalked < 0)
            {
                TimesTalked = 0;
            }

            if (SeduceSuccesses < 0)
            {
                SeduceSuccesses = 0;
            }
        }

        public int LastAskDay(SocialOptionId option)
        {
            switch (option)
            {
                case SocialOptionId.Beg:
                    return LastBegDay;
                case SocialOptionId.Recruit:
                    return LastRecruitAskDay;
                case SocialOptionId.Seduce:
                    return LastSeduceDay;
                default:
                    return -1;
            }
        }

        public void SetLastAskDay(SocialOptionId option, int day)
        {
            switch (option)
            {
                case SocialOptionId.Beg:
                    LastBegDay = day;
                    break;
                case SocialOptionId.Recruit:
                    LastRecruitAskDay = day;
                    break;
                case SocialOptionId.Seduce:
                    LastSeduceDay = day;
                    break;
            }
        }
    }
}
