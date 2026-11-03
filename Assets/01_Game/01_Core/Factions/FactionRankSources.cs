// FactionRankSources.cs
// Scope: the single registered IFactionRankSource. Registering a different source replaces the old one
// and logs once; the same instance again is a no-op.

using UnityEngine;
using Zombera.Characters;

namespace Zombera.Factions
{
    /// <summary>Static registry for the optional rank/tier source used by standing events.</summary>
    public static class FactionRankSources
    {
        private static IFactionRankSource _source;

        /// <summary>Registers <paramref name="source"/>; a different instance replaces the previous one.</summary>
        public static void Register(IFactionRankSource source)
        {
            if (source == null)
            {
                return;
            }

            if (ReferenceEquals(_source, source))
            {
                return;
            }

            if (_source != null)
            {
                Debug.Log("[FactionRankSources] Replaced the registered faction rank source with "
                    + source.GetType().Name + ".");
            }

            _source = source;
        }

        /// <summary>Clears the registry only when <paramref name="source"/> is the registered instance.</summary>
        public static void Unregister(IFactionRankSource source)
        {
            if (!ReferenceEquals(_source, source))
            {
                return;
            }

            _source = null;
        }

        /// <summary>
        /// Reads the tier and rank for <paramref name="unit"/>; false with null/RankAndFile when no
        /// source is registered, the unit is null, or the source cannot answer.
        /// </summary>
        public static bool TryGet(Unit unit, out string baseTierId, out FactionRank rank)
        {
            baseTierId = null;
            rank = FactionRank.RankAndFile;

            if (unit == null || _source == null)
            {
                return false;
            }

            return _source.TryGet(unit, out baseTierId, out rank);
        }
    }
}
