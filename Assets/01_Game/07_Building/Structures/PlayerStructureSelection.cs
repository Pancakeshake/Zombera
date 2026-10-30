// The production K1 rule (PLAN §8.7): PlayerStructure only, never under a streamer root.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Host-side selection used by save and clear. It reads the live
    ///     <see cref="PlayerStructureRegistry" /> and delegates the actual choice to the pure core
    ///     model <see cref="LegacySaveSelection" />, so the offline tests cover the rule that runs
    ///     here. <see cref="BuildPiece" /> is reported only as context; it never selects.
    /// </summary>
    public static class PlayerStructureSelection
    {
        private const string TileRootPrefix = "Buildings_Tile_";
        private const string PooledWorldBuildingsRoot = "PooledWorldBuildings";
        private const string TileStreamSourceTypeName = "WorldTileStreamSource";

        /// <summary>
        ///     Clears <paramref name="selected" /> and fills it with the player structures that save
        ///     and clear may touch. Returns the count.
        /// </summary>
        public static int SelectPlayerStructures(List<PlayerStructure> selected)
        {
            if (selected == null) return 0;

            selected.Clear();
            var source = new List<PlayerStructure>(PlayerStructureRegistry.Count);
            PlayerStructureRegistry.CopyAll(source);
            if (source.Count == 0) return 0;

            var sceneObjects = new List<LegacySceneObject>(source.Count);
            for (var i = 0; i < source.Count; i++)
            {
                var structure = source[i];
                sceneObjects.Add(new LegacySceneObject(
                    structure.name,
                    structure.GetComponent<BuildPiece>() != null,
                    true,
                    IsUnderWorldStreamerRoot(structure.transform)));
            }

            var indices = LegacySaveSelection.SelectFixed(sceneObjects);
            for (var i = 0; i < indices.Length; i++)
            {
                var structure = source[indices[i]];
                if (structure != null) selected.Add(structure);
            }

            return selected.Count;
        }

        /// <summary>
        ///     True when <paramref name="transform" /> or any ancestor is a world tile streamer root.
        ///     Streamed/pooled chunk content must never be cleared or saved as a player piece: the
        ///     chunk objects are reused by the pool and by HouseInteriors (PLAN §8.7).
        /// </summary>
        public static bool IsUnderWorldStreamerRoot(Transform transform)
        {
            for (var current = transform; current != null; current = current.parent)
            {
                if (current.name.StartsWith(TileRootPrefix, StringComparison.Ordinal)) return true;
                if (string.Equals(current.name, PooledWorldBuildingsRoot, StringComparison.Ordinal)) return true;

                // Tile roots are parented to the tile Terrain, so anything under a Terrain is streamed.
                if (current.GetComponent<Terrain>() != null) return true;
                if (HasWorldTileStreamSource(current)) return true;
            }

            return false;
        }

        private static bool HasWorldTileStreamSource(Transform transform)
        {
            var behaviours = transform.GetComponents<MonoBehaviour>();
            for (var i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] != null && HasTypeNamed(behaviours[i].GetType(), TileStreamSourceTypeName))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasTypeNamed(Type type, string typeName)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                if (string.Equals(current.Name, typeName, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }
}
