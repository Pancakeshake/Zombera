// Enumerations shared by the pure social core: identity, needs, checks, options, effects and line pools.
namespace Zombera.Social
{
    public enum NpcSex
    {
        Male = 0,
        Female = 1
    }

    public enum NpcSeedSource
    {
        Population = 0,
        Survivor = 1,
        Crowd = 2,
        Authored = 3
    }

    /// <summary>
    /// Profile register (Plain/Street/Folksy/Formal) plus the line-only <see cref="Any"/> value.
    /// A line tagged Any fits every speaker: it is scored as a non-match (no 1.5x bonus) but is never
    /// filtered out. The profile generator never emits Any.
    /// </summary>
    public enum NpcVoiceRegister
    {
        Plain = 0,
        Street = 1,
        Folksy = 2,
        Formal = 3,
        Any = 4
    }

    public enum NpcVerbosity
    {
        Terse = 0,
        Normal = 1,
        Chatty = 2
    }

    public enum NpcHouseKind
    {
        Other = 0,
        Residential = 1,
        Apartment = 2,
        Commercial = 3,
        Industrial = 4,
        Civic = 5,
        CityCore = 6
    }

    public enum RelationshipStage
    {
        Stranger = 0,
        Acquaintance = 1,
        Friendly = 2,
        Close = 3,
        Devoted = 4
    }

    public enum SocialOutcome
    {
        CritSuccess = 0,
        Success = 1,
        Fail = 2,
        CritFail = 3
    }

    public enum SocialEffect
    {
        None = 0,
        Follow = 1,
        Recruit = 2,
        GiveCash = 3,
        Flee = 4,
        EndTalk = 5,

        /// <summary>Appended for money-trade (P5a): opens the trade window for the talker and this NPC.</summary>
        Trade = 6
    }

    public enum SocialOptionId
    {
        Greet = 0,
        Follow = 1,
        Beg = 2,
        Recruit = 3,
        Seduce = 4,
        Bye = 5,
        Trade = 6,
        Info = 7,
        Rumour = 8,
        Threaten = 9,

        // Appended for wanted-police (P2a): never renumber the ten above.
        PoliceSurrender = 10,
        PoliceBribe = 11,
        PoliceTalkDown = 12,
        PoliceIntimidate = 13,
        PoliceFlee = 14
    }

    public enum LineOutcome
    {
        Open = 0,
        Accept = 1,
        Refuse = 2,
        Angry = 3,
        Scared = 4,
        CritSuccess = 5,
        CritFail = 6,
        Bye = 7
    }

    public enum SocialSkillId
    {
        Leadership = 0,
        Negotiation = 1,
        Charm = 2,
        Intimidation = 3
    }

    public enum SocialResistKind
    {
        None = 0,
        Negotiation = 1,
        Perception = 2
    }

    public enum SocialStateField
    {
        Trust = 0,
        Fear = 1,
        Mood = 2,
        Attraction = 3,
        Annoyance = 4
    }

    public enum SocialLockReason
    {
        None = 0,
        NeedsTrust,
        NotYet,
        AskedToday,
        SquadFull,
        NotOpenToThat,
        YouAreArmed,

        /// <summary>Not offered at all: the UI must drop the option, not show it locked (P2a wanted-stars gate).</summary>
        Hidden
    }

    public enum FailFlavour
    {
        Refuse = 0,
        Angry = 1,
        Scared = 2
    }

    public enum DialogueToken
    {
        None = 0,
        Name,
        Npc,
        Place,
        Item,
        Amount
    }
}
