// Scope: a person's rank inside their faction (PLAN §11). Lives in Core so profiles and UnitStats both see it.
namespace Zombera.Factions
{
    /// <summary>Rank inside a faction. Append only: values may be stored in saves and profile JSON.</summary>
    public enum FactionRank
    {
        RankAndFile = 0,
        Lieutenant = 1,
        Vice = 2,
        Leader = 3
    }
}
