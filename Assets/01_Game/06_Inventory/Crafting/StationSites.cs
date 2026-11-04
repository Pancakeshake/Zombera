// C4 station roots: which GameObject owns each registered station, so an adapter outside Zombera.Gameplay
// (the stealth light bridge) can inspect a piece for Base Building's own StructurePointLight without the
// Gameplay assembly referencing Zombera.World. Both station hosts add/remove here in step with the registry.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Gameplay
{
    public static class StationSites
    {
        private static readonly Dictionary<string, GameObject> Roots =
            new Dictionary<string, GameObject>(StringComparer.Ordinal);

        /// <summary>Raised after a station root leaves, so a lit station can turn its light off immediately.</summary>
        public static event Action<string> Removed;

        public static void Set(string stationId, GameObject root)
        {
            if (string.IsNullOrEmpty(stationId))
            {
                return;
            }

            if (root == null)
            {
                Remove(stationId);
                return;
            }

            Roots[stationId] = root;
        }

        public static void Remove(string stationId)
        {
            if (string.IsNullOrEmpty(stationId) || !Roots.Remove(stationId))
            {
                return;
            }

            Removed?.Invoke(stationId);
        }

        public static bool TryGet(string stationId, out GameObject root)
        {
            if (!string.IsNullOrEmpty(stationId))
            {
                return Roots.TryGetValue(stationId, out root) && root != null;
            }

            root = null;
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            Roots.Clear();
            Removed = null;
        }
    }
}
