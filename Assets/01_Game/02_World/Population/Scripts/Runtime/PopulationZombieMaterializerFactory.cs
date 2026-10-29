using System;
using UnityEngine;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Registration point for the staged zombie materialiser, in the shape of
    ///     <see cref="PopulationHouseSourceFactory" />. The implementation names feat/uma-zombies' types, so it
    ///     lives in <c>tools/offline/population-apply/Runtime/</c> and installs itself from its own
    ///     <c>[RuntimeInitializeOnLoadMethod]</c> once that branch has been applied. With nothing registered the
    ///     crowd materialiser keeps turned people as data.
    /// </summary>
    public static class PopulationZombieMaterializerFactory
    {
        public static Func<IPopulationZombieMaterializer> Factory { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            Factory = null;
        }

        /// <summary>The registered materialiser, or null when feat/uma-zombies has not been applied.</summary>
        internal static IPopulationZombieMaterializer Create()
        {
            var factory = Factory;
            return factory != null ? factory() : null;
        }
    }
}
