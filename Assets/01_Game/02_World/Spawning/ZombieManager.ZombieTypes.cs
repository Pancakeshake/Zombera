#region

using System.Collections.Generic;
using Zombera.Data;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Zombie-type enumeration used by debug tooling. Kept in its own partial so the primary file stays
    ///     under the file-length limit.
    /// </summary>
    public sealed partial class ZombieManager
    {
        /// <summary>
        ///     Collects every zombie type this manager can spawn - the weighted ambient list first, then the
        ///     single ambient type - so debug tooling can put one of each variant side by side.
        /// </summary>
        /// <remarks>
        ///     Zero-weight entries are skipped (the weighted selector skips them too) and the runtime fallback
        ///     type is never included: it is created on the fly and carries no authored prefab, so spawning it
        ///     would prove nothing about the wiring. Returns the number of types written into
        ///     <paramref name="destination" />, which already-held entries are not counted towards.
        /// </remarks>
        public int CollectConfiguredZombieTypes(List<ZombieType> destination)
        {
            if (destination == null) return 0;

            var added = 0;

            if (weightedAmbientZombieTypes != null)
            {
                for (var i = 0; i < weightedAmbientZombieTypes.Count; i++)
                {
                    var entry = weightedAmbientZombieTypes[i];
                    if (entry?.zombieType == null || entry.weight <= 0f) continue;
                    if (destination.Contains(entry.zombieType)) continue;

                    destination.Add(entry.zombieType);
                    added++;
                }
            }

            if (ambientZombieType != null && !destination.Contains(ambientZombieType))
            {
                destination.Add(ambientZombieType);
                added++;
            }

            return added;
        }
    }
}
