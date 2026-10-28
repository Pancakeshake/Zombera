#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     Runtime list of baked UMA zombie bodies, authored as one asset and consumed by
    ///     <see cref="ZombieBodySelector" />.
    /// </summary>
    /// <remarks>
    ///     THIN BY DESIGN. The asset stores rows and does the two prefab lookups the spawn and turn paths need
    ///     (twin of a civilian, body by id); every ranking and weighting rule lives in the pure selector. Both
    ///     lookups return false rather than a null prefab, so a caller falls through to today's prefab chain.
    /// </remarks>
    [CreateAssetMenu(menuName = "Zombera/Zombies/UMA Zombie Body Catalog")]
    public sealed class UmaZombieBodyCatalog : ScriptableObject
    {
        /// <summary>The Resources name the spawner loads when no catalogue was serialized or forwarded.</summary>
        public const string ResourcesName = "UmaZombieBodyCatalog";

        private static readonly UmaZombieBodyEntry[] EmptyEntries = Array.Empty<UmaZombieBodyEntry>();

        [SerializeField] private List<UmaZombieBodyEntry> _entries = new();

        /// <summary>Authored rows. Never null; an unassigned list reads as empty.</summary>
        public IReadOnlyList<UmaZombieBodyEntry> Entries =>
            (IReadOnlyList<UmaZombieBodyEntry>)_entries ?? EmptyEntries;

        /// <summary>
        ///     Flattens the authored rows into <paramref name="output" />. Rows with no zombie prefab are skipped,
        ///     because such a body could never be spawned; <see cref="BodyCandidate.Index" /> is the candidate's
        ///     position in <paramref name="output" />, so it always addresses the same list the subset does.
        /// </summary>
        public void BuildCandidates(List<BodyCandidate> output)
        {
            if (output == null) return;

            output.Clear();
            if (_entries == null) return;

            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null || entry.zombiePrefab == null) continue;

                output.Add(new BodyCandidate(
                    output.Count,
                    entry.bodyId,
                    entry.race,
                    entry.skinColor,
                    entry.wardrobeGuids,
                    entry.weight,
                    entry.civilianPrefab != null));
            }
        }

        /// <summary>Finds the zombie twin of a baked civilian prefab.</summary>
        public bool TryGetTwin(GameObject civilianPrefab, out GameObject zombiePrefab)
        {
            zombiePrefab = null;
            if (civilianPrefab == null || _entries == null) return false;

            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null || entry.zombiePrefab == null) continue;
                if (!ReferenceEquals(entry.civilianPrefab, civilianPrefab)) continue;

                zombiePrefab = entry.zombiePrefab;
                return true;
            }

            return false;
        }

        /// <summary>Finds the zombie prefab for a body id read back from a save.</summary>
        public bool TryGetByBodyId(string bodyId, out GameObject zombiePrefab)
        {
            zombiePrefab = null;
            if (string.IsNullOrEmpty(bodyId) || _entries == null) return false;

            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null || entry.zombiePrefab == null) continue;
                if (!string.Equals(entry.bodyId, bodyId, StringComparison.OrdinalIgnoreCase)) continue;

                zombiePrefab = entry.zombiePrefab;
                return true;
            }

            return false;
        }
    }
}
