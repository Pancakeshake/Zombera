// PlayerStructurePrefabResolver.cs
// Scope: the one place a saved (defId, tier) becomes a prefab. B3 supplies the real prefabs and can replace
// the resolver wholesale by calling StructureTileStreamHost.SetPrefabResolver; this default only has to be
// able to answer "which prefab is this row" from a serialized list, without touching a Resources folder.
//
// Lookup order is deliberately explicit rather than clever:
//   1. exact (defId, tier) row
//   2. a tier-agnostic row (tier 0) for that defId
//   3. a prefab whose NAME matches "<defId>_t<tier>", "<defId>_<tier>" or "<defId>"
//   4. the first prefab whose name starts with "<defId>_"
// A missing prefab is a content gap (B3), not a save error: the stream host logs it once per defId and
// still marks the tile's content final, so one missing prefab cannot defer a tile's NavMesh for 10 s.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Building.Streaming
{
    /// <summary>defId + tier -> prefab. The seam B3 replaces with an addressables/catalogue lookup.</summary>
    public interface IPlayerStructurePrefabResolver
    {
        bool TryResolve(string defId, int tier, out GameObject prefab);
    }

    /// <summary>
    ///     Default resolver: a serialized list of prefabs matched by name, plus optional exact per-tier rows.
    ///     Serializable so it can sit straight on the host's inspector.
    /// </summary>
    [Serializable]
    public sealed class PlayerStructurePrefabListResolver : IPlayerStructurePrefabResolver
    {
        [Serializable]
        private sealed class TieredEntry
        {
            [SerializeField] private string _defId = string.Empty;

            [Tooltip("Absolute tier 1..4, or 0 for 'any tier of this def'.")]
            [SerializeField]
            private int _tier;

            [SerializeField] private GameObject _prefab;

            public string DefId => _defId;
            public int Tier => _tier;
            public GameObject Prefab => _prefab;
        }

        [Tooltip("Exact rows. A row beats a name match, so a per-tier override is always honoured.")]
        [SerializeField]
        private List<TieredEntry> _tieredEntries = new();

        [Tooltip("Prefabs matched by name: the prefab's name must be '<defId>', '<defId>_<tier>' or start " +
                 "with '<defId>_'.")]
        [SerializeField]
        private List<GameObject> _prefabsByName = new();

        private Dictionary<string, GameObject> _exactRows;
        private Dictionary<string, GameObject> _nameIndex;
        private bool _indexBuilt;

        /// <summary>Forces the name/tier index to be rebuilt after the inspector list changes.</summary>
        public void RebuildIndex()
        {
            _indexBuilt = false;
        }

        public bool TryResolve(string defId, int tier, out GameObject prefab)
        {
            prefab = null;
            if (string.IsNullOrEmpty(defId)) return false;

            EnsureIndex();

            if (_exactRows.TryGetValue(RowKey(defId, tier), out prefab) && prefab != null) return true;
            if (_exactRows.TryGetValue(RowKey(defId, 0), out prefab) && prefab != null) return true;

            if (_nameIndex.TryGetValue(NameKey(defId, tier), out prefab) && prefab != null) return true;
            if (_nameIndex.TryGetValue(defId, out prefab) && prefab != null) return true;

            return TryResolveByPrefix(defId, out prefab);
        }

        private bool TryResolveByPrefix(string defId, out GameObject prefab)
        {
            prefab = null;
            var prefix = defId + "_";

            for (var i = 0; i < _prefabsByName.Count; i++)
            {
                var candidate = _prefabsByName[i];
                if (candidate == null) continue;
                if (!candidate.name.StartsWith(prefix, StringComparison.Ordinal)) continue;

                prefab = candidate;
                return true;
            }

            return false;
        }

        private void EnsureIndex()
        {
            if (_indexBuilt) return;

            _exactRows = new Dictionary<string, GameObject>(Mathf.Max(4, _tieredEntries.Count), StringComparer.Ordinal);
            for (var i = 0; i < _tieredEntries.Count; i++)
            {
                var entry = _tieredEntries[i];
                if (entry == null || entry.Prefab == null || string.IsNullOrEmpty(entry.DefId)) continue;
                _exactRows[RowKey(entry.DefId, entry.Tier)] = entry.Prefab;
            }

            _nameIndex = new Dictionary<string, GameObject>(Mathf.Max(4, _prefabsByName.Count), StringComparer.Ordinal);
            for (var i = 0; i < _prefabsByName.Count; i++)
            {
                var candidate = _prefabsByName[i];
                if (candidate == null || string.IsNullOrEmpty(candidate.name)) continue;
                _nameIndex[candidate.name] = candidate;
            }

            _indexBuilt = true;
        }

        private static string RowKey(string defId, int tier) => defId + "#" + tier;

        private static string NameKey(string defId, int tier) => defId + "_t" + tier;
    }
}
