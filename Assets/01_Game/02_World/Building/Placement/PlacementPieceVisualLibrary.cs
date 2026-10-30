// def id -> piece visual prefab, authored on the placement host. Shape mirrors the existing
// BuildPrefabSpriteLibrary asset (public serialized rows + an ordinal lookup rebuilt on demand).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Placement
{
    /// <summary>One catalogue id paired with the standalone visual the ghost is instantiated from.</summary>
    [Serializable]
    public sealed class PlacementPieceVisualEntry
    {
        [SerializeField] private string _defId;
        [SerializeField] private GameObject _prefab;

        /// <summary>Unity needs a parameterless constructor for serialized rows.</summary>
        public PlacementPieceVisualEntry()
        {
        }

        public PlacementPieceVisualEntry(string defId, GameObject prefab)
        {
            _defId = defId;
            _prefab = prefab;
        }

        /// <summary><see cref="Zombera.Building.BuildPieceDef.Id"/> this visual belongs to.</summary>
        public string DefId => _defId;

        /// <summary>Rectangular piece root; every collider on it is disabled on the ghost.</summary>
        public GameObject Prefab => _prefab;
    }

    /// <summary>
    /// Ordinal def-id -> visual lookup. Deliberately small: B2a has no rebuilt-prefab plan yet, so the
    /// rows are authored on the host, and <see cref="Set"/> lets B2b's PiecePrefabPlan fill the same shape.
    /// </summary>
    public sealed class PlacementPieceVisualLibrary
    {
        private readonly Dictionary<string, GameObject> _byId = new(StringComparer.Ordinal);

        public int Count => _byId.Count;

        /// <summary>Rebuilds the lookup from the host's serialized rows; a null/blank row is skipped.</summary>
        public void Rebuild(PlacementPieceVisualEntry[] entries)
        {
            _byId.Clear();
            if (entries == null)
            {
                return;
            }

            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.DefId) || entry.Prefab == null)
                {
                    continue;
                }

                _byId[entry.DefId] = entry.Prefab;
            }
        }

        public bool TryGet(string defId, out GameObject prefab)
        {
            prefab = null;
            return !string.IsNullOrEmpty(defId) && _byId.TryGetValue(defId, out prefab) && prefab != null;
        }

        /// <summary>Runtime registration, so a spawned catalogue can bind visuals without editing the host.</summary>
        public void Set(string defId, GameObject prefab)
        {
            if (string.IsNullOrEmpty(defId) || prefab == null)
            {
                return;
            }

            _byId[defId] = prefab;
        }
    }
}
