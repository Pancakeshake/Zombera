// Option schema (PLAN 5e): requirements, chance modifiers, consequences and roles, loaded from options.json.
namespace Zombera.Social
{
    public struct SocialSkillWeight
    {
        public SocialSkillId Skill;
        public float Weight;
    }

    public struct SocialStageDelta
    {
        public RelationshipStage Stage;
        public int Delta;
    }

    public struct SocialTraitDelta
    {
        public int TraitIndex;
        public int Delta;
    }

    public struct SocialStateDelta
    {
        public SocialStateField Field;
        public int Delta;
    }

    public struct SocialXpAward
    {
        public SocialSkillId Skill;
        public int Amount;
    }

    public struct SocialRequirements
    {
        public int MinTrust;
        public RelationshipStage MinStage;
        public int CooldownDays;
        public bool AdultOnly;
        public bool SquadCapacity;
        public bool RomanceOpen;

        /// <summary>Wanted-level window (P2a). A star count outside [MinWantedStars, MaxWantedStars] hides the option.</summary>
        public int MinWantedStars;
        public int MaxWantedStars;

        /// <summary>True: the option is hidden unless the talker carries currency (police bribe).</summary>
        public bool RequiresCurrency;
    }

    public sealed class SocialConsequence
    {
        public SocialStateDelta[] StateDeltas = new SocialStateDelta[0];
        public int StandingDelta;
        public SocialXpAward[] Xp = new SocialXpAward[0];
        public SocialEffect Effect;
        public int SetRefusedUntilDays;
    }

    public sealed class SocialOptionDefinition
    {
        public SocialOptionId Id;
        public string Label = string.Empty;
        public string Icon = string.Empty;
        public int Order;
        public string[] Roles = new string[0];
        public SocialSkillWeight[] Skills = new SocialSkillWeight[0];
        public int BaseChance;

        public float TrustWeight;
        public float FearWeight;
        public float MoodWeight;
        public float AttractionWeight;
        public float WealthWeight;
        public float HungerWeight;
        public int WealthCenter;
        public float FearWeightIfZombiesNear30;

        public SocialStageDelta[] StageDeltas = new SocialStageDelta[0];
        public SocialTraitDelta[] TraitDeltas = new SocialTraitDelta[0];
        public SocialTraitDelta[] TraitDeltasIfZombiesNear30 = new SocialTraitDelta[0];

        public int ArmedDelta;
        public int DrawnDelta;
        public int AimingDelta;
        public int WitnessedTheftDelta;
        public int AlreadyFollowingDelta;
        public int PlayerOwnsHomeDelta;
        public int FearAtLeast50Delta;
        public int FearAtLeast60Delta;
        public int HungerAtLeast70Delta;
        public float FactionStandingWeight;

        public SocialRequirements Requirements;
        public SocialConsequence[] Consequences = new SocialConsequence[4];
        public float CritBand = SocialTuning.DefaultCritBand;
        public SocialResistKind ResistKind;

        /// <summary>
        /// True for an option that always succeeds (police surrender/flee): Resolve reports Success at 100%
        /// with no roll and no RNG draw, so the outcome can never be a crit.
        /// </summary>
        public bool NoCheck;

        /// <summary>True: the option needs a real Unit body (follow/recruit); a crowd-bodied NPC hides it.</summary>
        public bool RequiresBody;

        /// <summary>Empty roles means any NPC may be offered the option (PLAN 5e Roles).</summary>
        public bool MatchesRole(string role)
        {
            if (Roles == null || Roles.Length == 0)
            {
                return true;
            }

            if (role == null)
            {
                return false;
            }

            for (int i = 0; i < Roles.Length; i++)
            {
                if (string.Equals(Roles[i], role, System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public SocialConsequence ConsequenceFor(SocialOutcome outcome)
        {
            int index = (int)outcome;
            if (Consequences == null || index < 0 || index >= Consequences.Length || Consequences[index] == null)
            {
                return new SocialConsequence();
            }

            return Consequences[index];
        }
    }
}
