// Everything a check is allowed to see, as ints and bools only, so the lab needs no Unity shim (PLAN 2/7).
namespace Zombera.Social
{
    public struct SocialCheckContext
    {
        public int Leadership;
        public int Negotiation;
        public int Charm;
        public int Intimidation;

        public int FactionStanding;
        public int ZombiesNear30;
        public int ZombiesNear12;
        public int Day;
        public int DaysSinceOutbreak;
        public int RepeatCountToday;
        public int NpcResistLevel;

        public int Trust;
        public int Fear;
        public int Mood;
        public int Attraction;
        public int Wealth;
        public int Hunger;
        public int TraitMask;
        public int RelationshipStage;

        /// <summary>Player wanted level in stars (0..5), from the wanted system (P2a).</summary>
        public int WantedStars;

        public bool Armed;
        public bool Drawn;
        public bool Aiming;
        public bool WitnessedTheft;
        public bool PlayerOwnsHome;
        public bool SquadHasRoom;
        public bool AlreadyFollowing;

        /// <summary>True when the talker carries currency; gates options with requiresCurrency (police bribe).</summary>
        public bool HasCurrency;

        public int GetSkillLevel(SocialSkillId skill)
        {
            switch (skill)
            {
                case SocialSkillId.Negotiation:
                    return Negotiation;
                case SocialSkillId.Charm:
                    return Charm;
                case SocialSkillId.Intimidation:
                    return Intimidation;
                default:
                    return Leadership;
            }
        }

        /// <summary>Talker defaults (level 1 = 0% normalised) with the NPC's own state filled in.</summary>
        public static SocialCheckContext Create(NpcProfile profile, NpcSocialState state, int daysSinceOutbreak)
        {
            int day = daysSinceOutbreak < 0 ? 0 : daysSinceOutbreak;

            // Single lazy-decay point: every check context (conversation open and each resolved option) is
            // built here, so no ticking is needed and every caller sees the same day's annoyance.
            if (state != null)
            {
                state.ApplyIdleDecay(day);
            }

            var context = new SocialCheckContext
            {
                Leadership = 1,
                Negotiation = 1,
                Charm = 1,
                Intimidation = 1,
                SquadHasRoom = true,
                Day = 0,
                DaysSinceOutbreak = day,
                NpcResistLevel = 0
            };

            if (profile == null || state == null)
            {
                return context;
            }

            context.Trust = state.Trust;
            context.Fear = state.Fear;
            context.Mood = state.Mood;
            context.Attraction = state.Attraction;
            context.Wealth = profile.Wealth;
            context.Hunger = SocialTuning.HungerAtDay(profile.BaseStats.Hunger, context.DaysSinceOutbreak);
            context.TraitMask = TraitTable.MaskOf(profile.Traits);
            context.RelationshipStage = (int)state.Stage;
            return context;
        }

        public SocialCheckContext WithTalkerSkills(int leadership, int negotiation, int charm, int intimidation)
        {
            SocialCheckContext copy = this;
            copy.Leadership = leadership;
            copy.Negotiation = negotiation;
            copy.Charm = charm;
            copy.Intimidation = intimidation;
            return copy;
        }
    }
}
