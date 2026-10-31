using System;
using UnityEngine;

namespace Zombera.AI
{
    /// <summary>
    ///     Pool-return notification half of <see cref="ZombieSpawner" />, split out so the main file stays under
    ///     the line limit. ZombieManager lives in Zombera.World, which this assembly cannot reference, so the
    ///     two meet through this static event instead of a direct call.
    /// </summary>
    public sealed partial class ZombieSpawner
    {
        /// <summary>
        ///     Raised for every instance returned to the pool, including the destroyed branch. A listener must
        ///     treat it as idempotent: the death path already unregisters before the corpse is pooled.
        /// </summary>
        public static event Action<ZombieController> ZombieReturnedToPool;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload() => ZombieReturnedToPool = null;
    }
}
