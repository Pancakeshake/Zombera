using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Live seam for <see cref="WorldRockScatter"/>: instantiate the planned inland rocks.</summary>
    public sealed partial class WorldNaturePlacer
    {
        private IEnumerator PlaceRocks(
            WorldBuildContext context,
            ForestDensityField forest,
            PlacementPassState state)
        {
            var placements = WorldRockScatter.Plan(
                context.Artifacts,
                forest,
                context.Session.Seed,
                context.Session.ProfileVersion,
                state.SeaLevel,
                state.Bounds);
            if (placements.Length == 0)
                yield break;

            var entries = BuildRockEntryLookup(context.Profile.Nature.Entries);
            var placed = 0;
            for (var i = 0; i < placements.Length; i++)
            {
                var placement = placements[i];
                if (!entries.TryGetValue(placement.Piece, out var entry))
                    continue;

                var instance = Instantiate(
                    entry.Prefab,
                    new Vector3(placement.X, placement.Y, placement.Z),
                    Quaternion.Euler(0f, placement.YawDegrees, 0f),
                    _root);
                if (instance == null)
                    continue;

                instance.transform.localScale = Vector3.one * placement.Scale;
                _spawned.Add(instance);
                state.SpawnedGameObjects++;
                state.Rocks++;
                placed++;
                if ((placed & 63) == 0)
                    yield return null;
            }
        }

        private static Dictionary<string, WorldNatureEntry> BuildRockEntryLookup(
            IReadOnlyList<WorldNatureEntry> entries)
        {
            var lookup = new Dictionary<string, WorldNatureEntry>();
            if (entries == null)
                return lookup;

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry?.Prefab == null ||
                    entry.PlacementMode != WorldNaturePlacementMode.GameObject ||
                    string.IsNullOrEmpty(entry.StableId) ||
                    lookup.ContainsKey(entry.StableId))
                    continue;
                lookup.Add(entry.StableId, entry);
            }

            return lookup;
        }
    }
}
