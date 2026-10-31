// PlacementPieceVisualCatalog.cs
// Scope: the one runtime asset that answers "which standalone prefab is this catalogue row" for BOTH the
// ghost and the tile-stream spawn path. The B3 slot builder creates/updates it under a Resources folder; the
// session bootstrap loads it by name. Until it exists, build mode is simply unavailable (the bootstrap logs
// once) - there is no Resources lookup per piece and no null reference.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Building.Streaming;

namespace Zombera.World.Placement
{
    /// <summary>A def id -> standalone piece prefab table plus the authored ghost material.</summary>
    [CreateAssetMenu(
        menuName = "Zombera/Building/Placement Piece Visual Catalog",
        fileName = "PlacementPieceVisualCatalog")]
    public sealed class PlacementPieceVisualCatalog : ScriptableObject, IPlayerStructurePrefabResolver
    {
        [Tooltip("One row per catalogue id. Tier is implicit: the MVP ships one prefab per row.")]
        [SerializeField]
        private PlacementPieceVisualEntry[] _entries = Array.Empty<PlacementPieceVisualEntry>();

        [Tooltip("URP/Lit transparent material the ghost renders with (green/red tinted per renderer).")]
        [SerializeField]
        private Material _ghostMaterial;

        [NonSerialized] private PlacementPieceVisualLibrary _library;

        /// <summary>The authored ghost material, or null when the slot asset has none yet.</summary>
        public Material GhostMaterial => _ghostMaterial;

        /// <summary>The serialized rows (read-only by convention); the bootstrap registers them on the host.</summary>
        public IReadOnlyList<PlacementPieceVisualEntry> Entries => _entries;

        /// <summary>B3 slot-builder seam: replace the rows and the ghost material in one call.</summary>
        public void Configure(PlacementPieceVisualEntry[] entries, Material ghostMaterial)
        {
            _entries = entries ?? Array.Empty<PlacementPieceVisualEntry>();
            _ghostMaterial = ghostMaterial;
            _library = null;
            RebuildLibrary();
        }

        /// <summary>defId -> prefab. A tier is accepted for the interface but the MVP row is tier-agnostic.</summary>
        public bool TryResolve(string defId, int tier, out GameObject prefab)
        {
            _ = tier;
            RebuildLibrary();
            return _library.TryGet(defId, out prefab);
        }

        private void RebuildLibrary()
        {
            if (_library != null) return;

            _library = new PlacementPieceVisualLibrary();
            _library.Rebuild(_entries);
        }
    }
}
