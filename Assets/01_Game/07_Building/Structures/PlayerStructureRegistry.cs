// Static registry of live PlayerStructure markers (PLAN §5.9 / §10.2).
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Every enabled <see cref="PlayerStructure" /> in the scene. Save/clear and proximity
    ///     queries read this registry instead of scanning <see cref="BuildPiece" />, which is what
    ///     streamed house chunks carry (K1, PLAN §8.7).
    /// </summary>
    public static class PlayerStructureRegistry
    {
        private static readonly List<PlayerStructure> Items = new();
        private static readonly Dictionary<long, PlayerStructure> ById = new();

        public static int Count => Items.Count;

        public static void Register(PlayerStructure structure)
        {
            if (structure == null || Items.Contains(structure)) return;

            Items.Add(structure);
            Index(structure);
        }

        public static void Unregister(PlayerStructure structure)
        {
            if (structure == null) return;

            Items.Remove(structure);
            var id = structure.StructureId;
            if (id > 0L && ById.TryGetValue(id, out var mapped) && ReferenceEquals(mapped, structure))
            {
                ById.Remove(id);
            }
        }

        /// <summary>
        ///     Re-points the id index after <see cref="PlayerStructure.Configure" /> changed the id.
        ///     <paramref name="previousId" /> is the value the marker had when it was registered.
        /// </summary>
        public static void Reindex(PlayerStructure structure, long previousId)
        {
            if (structure == null) return;

            if (previousId > 0L && ById.TryGetValue(previousId, out var mapped) && ReferenceEquals(mapped, structure))
            {
                ById.Remove(previousId);
            }

            Index(structure);
        }

        public static bool TryGet(long structureId, out PlayerStructure structure)
        {
            if (structureId > 0L && ById.TryGetValue(structureId, out structure) && structure != null)
            {
                return true;
            }

            structure = null;
            return false;
        }

        /// <summary>Clears and fills <paramref name="buffer" /> with every live marker. No allocation.</summary>
        public static void CopyAll(List<PlayerStructure> buffer)
        {
            if (buffer == null) return;

            buffer.Clear();
            for (var i = 0; i < Items.Count; i++)
            {
                var structure = Items[i];
                if (structure != null) buffer.Add(structure);
            }
        }

        /// <summary>
        ///     Clears <paramref name="buffer" /> and fills it with the health of player structures inside
        ///     <paramref name="radius" /> of <paramref name="origin" />. Mirrors
        ///     <see cref="DoorHealth.FindNearbyDoors" /> and never allocates.
        /// </summary>
        internal static int FindNearbyHealth(Vector3 origin, float radius, List<StructureHealth> buffer)
        {
            if (buffer == null) return 0;

            buffer.Clear();
            var radiusSqr = radius * radius;
            var count = 0;

            for (var i = 0; i < Items.Count; i++)
            {
                var structure = Items[i];
                if (structure == null) continue;
                if (!structure.isActiveAndEnabled) continue;

                var health = structure.Health;
                if (health == null || health.IsDestroyed) continue;
                if ((health.transform.position - origin).sqrMagnitude > radiusSqr) continue;

                buffer.Add(health);
                count++;
            }

            return count;
        }

        private static void Index(PlayerStructure structure)
        {
            var id = structure.StructureId;
            if (id > 0L && Items.Contains(structure)) ById[id] = structure;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            Items.Clear();
            ById.Clear();
        }
    }
}
