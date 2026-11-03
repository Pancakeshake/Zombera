// Scope: faction-to-faction relation enum (not the player's standing); lives in Core so profiles and gameplay both see it.
namespace Zombera.Factions
{
    /// <summary>
    /// Relation between two factions (not the player's standing).
    /// Append only: values may be stored in saves and profile JSON.
    /// </summary>
    public enum FactionRelation
    {
        Neutral = 0,
        Allied = 1,
        Hostile = 2
    }
}
