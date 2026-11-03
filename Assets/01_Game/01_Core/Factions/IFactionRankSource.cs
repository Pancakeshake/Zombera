// IFactionRankSource.cs
// Scope: the bridge that lets gameplay code provide a unit's base tier id and faction rank without
// FactionStandingEvents taking a hard dependency on any particular stat or profile system.

using Zombera.Characters;

namespace Zombera.Factions
{
    /// <summary>Supplies the tier and rank of a unit for standing math.</summary>
    public interface IFactionRankSource
    {
        bool TryGet(Unit unit, out string baseTierId, out FactionRank rank);
    }
}
