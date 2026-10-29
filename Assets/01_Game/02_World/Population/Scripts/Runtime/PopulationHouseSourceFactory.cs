using System;
using UnityEngine;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Registration point for the house-layer adapter. The only implementation that names the live house
    ///     layer lives in <c>tools/offline/population-apply/Runtime/</c> and is copied into this folder in the live
    ///     project, where it installs itself from its own <c>[RuntimeInitializeOnLoadMethod]</c>. With nothing
    ///     registered the host logs once and stays idle, so this folder compiles in a worktree that has no house
    ///     layer.
    /// </summary>
    public static class PopulationHouseSourceFactory
    {
        /// <summary>Creates the house source, or null when no adapter is staged. Set by the staged adapter.</summary>
        public static Func<IPopulationHouseSource> HouseSourceFactory { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            HouseSourceFactory = null;
        }

        /// <summary>The registered source, or null when no adapter has registered one.</summary>
        internal static IPopulationHouseSource Create()
        {
            var factory = HouseSourceFactory;
            return factory != null ? factory() : null;
        }
    }
}
