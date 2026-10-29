using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Where the Unity host gets its houses and named sites. The only implementation that touches the live
    ///     house layer is the staged adapter, so the pure model and the rest of the host compile without it.
    /// </summary>
    public interface IPopulationHouseSource
    {
        /// <summary>Current registered-house count. Cheap; the bootstrap polls this until it is stable.</summary>
        int HouseCount { get; }

        /// <summary>Houses after <see cref="Load" />; the host copies this list before assigning cities.</summary>
        IReadOnlyList<HouseRecord> Houses { get; }

        /// <summary>Named sites after <see cref="Load" />, with their authored centre and half-extents.</summary>
        IReadOnlyList<SettlementRecord> Settlements { get; }

        /// <summary>Does the one scene scan. Never called per frame.</summary>
        void Load();
    }
}
