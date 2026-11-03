// StandingEventKind.cs
// Scope: the discrete player-standing events a faction can react to; append only, values may be stored.

namespace Zombera.Factions
{
    /// <summary>Kind of event that moves the player's standing with a faction. Append only.</summary>
    public enum StandingEventKind
    {
        QuestCompleted = 0,
        QuestFailed = 1,
        ZombiesCleared = 2,
        MemberHealed = 3,
        BountyPaid = 4,
        Intimidated = 5,
        Attacked = 6,
        Killed = 7,
        AssassinationFailed = 8,
        TheftFromMember = 9,
        SiteTheftOrTrespass = 10
    }
}
