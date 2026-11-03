// Scope: prison enums with explicit values, because every one of them is saved as an int.
namespace Zombera.Prison
{
    /// <summary>Where a prisoner is held.</summary>
    public enum HoldSiteKind
    {
        /// <summary>A faction site, such as a bandit camp holding the player's people.</summary>
        FactionSite = 0,

        /// <summary>The player's own prison.</summary>
        PlayerBase = 1,

        /// <summary>A government station, army base or Special Ops cell.</summary>
        GovernmentSite = 2
    }

    /// <summary>Restraint quality of the piece or cell holding a prisoner.</summary>
    public enum RestraintQuality
    {
        /// <summary>No restraint: broken or missing piece.</summary>
        Q0 = 0,

        /// <summary>Light restraint, such as a shackle post.</summary>
        Q1 = 1,

        /// <summary>Medium restraint, such as a cage.</summary>
        Q2 = 2,

        /// <summary>Heavy restraint, such as wall shackles.</summary>
        Q3 = 3
    }

    /// <summary>What a prisoner key refers to.</summary>
    public enum PrisonerKind
    {
        /// <summary>A population person, keyed by person id in Lo.</summary>
        Person = 0,

        /// <summary>A squad member, keyed by a two-part stable id.</summary>
        SquadMember = 1
    }

    /// <summary>Why a person was admitted to a prison.</summary>
    public enum AdmitReason
    {
        /// <summary>A government sentence.</summary>
        Sentence = 0,

        /// <summary>Handed in for a bounty.</summary>
        HandIn = 1,

        /// <summary>Captured in the field.</summary>
        Capture = 2
    }

    /// <summary>Why a person left a prison.</summary>
    public enum ReleaseReason
    {
        /// <summary>The sentence ran out.</summary>
        SentenceServed = 0,

        /// <summary>The prisoner broke out.</summary>
        BrokeOut = 1,

        /// <summary>The prisoner was recruited.</summary>
        Recruited = 2,

        /// <summary>The prisoner died in custody.</summary>
        Died = 3
    }

    /// <summary>Result of a recruitment talk.</summary>
    public enum TalkOutcome
    {
        /// <summary>The talk lowered resistance.</summary>
        Success = 0,

        /// <summary>The talk failed and lowered resistance only slightly.</summary>
        Fail = 1,

        /// <summary>The talk backfired and raised resistance.</summary>
        Backfire = 2
    }

    /// <summary>Stage an escape attempt reached during the hourly step.</summary>
    public enum EscapeStage
    {
        /// <summary>No escape step ran.</summary>
        None = 0,

        /// <summary>The restraint held.</summary>
        BreakFailed = 1,

        /// <summary>The restraint broke; the runtime must run the live get-out.</summary>
        NeedsLiveEscape = 2,

        /// <summary>An offscreen guard caught the prisoner.</summary>
        Caught = 3,

        /// <summary>The prisoner got away.</summary>
        Escaped = 4
    }

    /// <summary>Rank of a prisoner, used for rescue and starting resistance.</summary>
    public enum PrisonRank
    {
        /// <summary>Ordinary member.</summary>
        RankAndFile = 0,

        /// <summary>Lieutenant.</summary>
        Lieutenant = 1,

        /// <summary>Vice leader.</summary>
        Vice = 2,

        /// <summary>Faction or site leader.</summary>
        Leader = 3
    }
}
