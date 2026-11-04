// Base Building's one-line hookup: remember a farm structure's pose and id, then forward it to FarmWorld.
//
// The subscription is deliberately process-wide rather than owned by FarmWorldHost: a tile can register
// its structures before the host exists, and this bridge is what remembers them until a world is built.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.Core.Environment;
using Zombera.Farming;
using Zombera.Interiors;
using Zombera.World.Building;

namespace Zombera.World.Farming
{
    public static class FarmStructureBridge
    {
        private const float HouseSearchRadiusM = 10f;

        private static readonly Dictionary<long, Vector3> Positions = new Dictionary<long, Vector3>();
        private static readonly Dictionary<long, string> Defs = new Dictionary<long, string>();
        private static readonly Dictionary<long, string> HouseKeys = new Dictionary<long, string>();
        private static bool _loggedMissingPosition;

        /// <summary>
        ///     Subscribes once for the process lifetime. <see cref="Reset" /> clears remembered ids only;
        ///     the handler stays installed so a tile that loads before the host is still remembered.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForProcessLifetime()
        {
            Reset();
            _loggedMissingPosition = false;
            StructureLifecycle.Changed -= OnLifecycle;
            StructureLifecycle.Changed += OnLifecycle;
        }

        /// <summary>
        ///     Base Building's placed/removed signal. Placed reads the registered pose because the event
        ///     carries no position; a non-farm def costs one IsKnown check and nothing else.
        /// </summary>
        private static void OnLifecycle(StructureLifecycleEvent evt)
        {
            if (evt.IsRemoved)
            {
                HandleRemoved(evt);
                return;
            }

            if (!evt.IsPlaced || !FarmStructureDefs.IsKnown(evt.DefId))
            {
                return;
            }

            // Placed is raised after the piece is registered, so the model already has its world position.
            var host = StructureRegistryHost.Instance;
            if (host == null || !host.Model.TryGet(evt.StructureId, out var entry))
            {
                WarnMissingPositionOnce();
                return;
            }

            Placed(
                evt.StructureIdValue,
                evt.DefId,
                new Vector3(entry.Position.X, entry.Position.Y, entry.Position.Z));
        }

        private static void HandleRemoved(StructureLifecycleEvent evt)
        {
            if (Positions.ContainsKey(evt.StructureIdValue) || FarmStructureDefs.IsKnown(evt.DefId))
            {
                Removed(evt.StructureIdValue);
            }
        }

        private static void WarnMissingPositionOnce()
        {
            if (_loggedMissingPosition)
            {
                return;
            }

            _loggedMissingPosition = true;
            Debug.LogWarning("[FarmStructureBridge] A farm structure was placed before its registry entry existed; " +
                             "it will not reach the farm world until a later replay.");
        }

        /// <summary>Idempotent: a repeated placed event for the same id replaces its pose and re-forwards.</summary>
        public static void Placed(long id, string defId, Vector3 position)
        {
            if (id == 0L || !FarmStructureDefs.IsKnown(defId))
            {
                return;
            }

            var houseKey = HouseKeyLookup.At(position, HouseSearchRadiusM);
            Positions[id] = position;
            Defs[id] = defId;
            HouseKeys[id] = houseKey;

            var host = FarmWorldHost.Instance;
            if (host != null)
            {
                host.OnStructurePlaced(id, defId, houseKey, CurrentHours());
            }
        }

        /// <summary>Retries house-key resolution for structures placed before their house registered.</summary>
        public static void RefreshHouseKeys()
        {
            var host = FarmWorldHost.Instance;
            foreach (var pair in HouseKeys)
            {
                if (!string.IsNullOrEmpty(pair.Value) || !Positions.TryGetValue(pair.Key, out var position))
                {
                    continue;
                }

                var key = HouseKeyLookup.At(position, HouseSearchRadiusM);
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                HouseKeys[pair.Key] = key;
                if (host != null && Defs.TryGetValue(pair.Key, out var defId))
                {
                    host.OnStructurePlaced(pair.Key, defId, key, CurrentHours());
                }
            }
        }

        public static void Removed(long id)
        {
            Positions.Remove(id);
            Defs.Remove(id);
            HouseKeys.Remove(id);
            var host = FarmWorldHost.Instance;
            host?.OnStructureRemoved(id);
        }

        public static bool TryGetPosition(long id, out Vector3 position)
        {
            return Positions.TryGetValue(id, out position);
        }

        /// <summary>The pose of one live generator belonging to a house; false when none is known.</summary>
        public static bool TryGetGeneratorPosition(string houseKey, out Vector3 position)
        {
            position = default;
            if (string.IsNullOrEmpty(houseKey))
            {
                return false;
            }

            foreach (var pair in Defs)
            {
                if (pair.Value != FarmStructureDefs.Generator ||
                    !HouseKeys.TryGetValue(pair.Key, out var key) ||
                    !string.Equals(key, houseKey, System.StringComparison.Ordinal))
                {
                    continue;
                }

                return Positions.TryGetValue(pair.Key, out position);
            }

            return false;
        }

        /// <summary>
        ///     Re-applies every remembered structure to a newly created or restored world. Safe to call
        ///     repeatedly: FarmWorld's placement methods are idempotent by id.
        /// </summary>
        public static void ReplayInto(FarmWorld world, double nowHours)
        {
            if (world == null)
            {
                return;
            }

            foreach (var pair in Defs)
            {
                HouseKeys.TryGetValue(pair.Key, out var houseKey);
                world.OnStructurePlaced(pair.Key, pair.Value, houseKey ?? string.Empty, nowHours);
            }
        }

        public static void Reset()
        {
            Positions.Clear();
            Defs.Clear();
            HouseKeys.Clear();
        }

        public static double CurrentHours()
        {
            return FarmRules.TotalHours(GameEnvironment.DayNumber, GameEnvironment.Hour);
        }
    }
}
