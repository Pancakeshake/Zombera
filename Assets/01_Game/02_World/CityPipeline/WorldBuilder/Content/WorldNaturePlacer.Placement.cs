using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Deterministic wilderness tree/rock scatter from <see cref="WorldNatureProfile"/>.</summary>
    public sealed partial class WorldNaturePlacer
    {
        private const int MaxAttemptsPerInstance = 12;
        private const float DefaultMinElevation = -50f;
        private const float DefaultMaxElevation = 900f;

        private sealed class PlacementPassState
        {
            public IWorldTerrainQuery TerrainQuery;
            public Rect Bounds;
            public float SeaLevel;
            public int GrassLayerCount;
            public WorldSitePlan CitySites;
            public DeterministicRng Rng;
            public int SpawnedGameObjects;
            public int Rocks;
            public int TerrainTrees;
            public int RejectedAttempts;
            public int AttemptBudget;
        }

        private ForestDensityField _forestDensity;

        public IEnumerator Place(WorldBuildContext context)
        {
            if (context?.Profile?.Nature == null)
                yield break;

            var terrainQuery = context.WorldBuilder?.TerrainQuery;
            if (terrainQuery == null)
                yield break;

            EnsureRoot();
            RebuildTerrainCache();
            // One path: this is the same plan the offline harness exports and the gate checks.
            var settings = new ForestDensitySettings();
            var forestPlan = BuildForestPlan(context.Artifacts, context.Session.Seed, settings);
            _forestDensity = forestPlan?.Field;
            var entries = context.Profile.Nature.Entries;
            if (entries == null || entries.Count == 0)
            {
                if (forestPlan != null)
                    ForestDensityFieldMapExport.Write(forestPlan.Field, forestPlan.Scatter, forestPlan.Scatter);
                yield break;
            }

            BeginTerrainTreePass(entries);

            var bounds = context.Scope.BoundsXZ;
            var state = new PlacementPassState
            {
                TerrainQuery = terrainQuery,
                Bounds = bounds,
                SeaLevel = context.Profile.Hydrology != null
                    ? context.Profile.Hydrology.SeaLevelWorldY
                    : 0f,
                GrassLayerCount = ResolveGrassLayerIndices(
                    context.Profile.Surfaces,
                    _grassLayerScratch),
                CitySites = context.Artifacts?.Sites,
                Rng = new DeterministicRng(WorldSubsystemSeeds.Derive(
                    context.Session.Seed,
                    context.Session.ProfileVersion,
                    WorldSubsystemSeeds.Nature))
            };

            var areaKm2 = Mathf.Max(0.01f, bounds.width * bounds.height * 1e-6f);
            BuildRoadExclusionMask(bounds, context.Artifacts);
            var forestEntry = FindForestEntry(entries);
            if (forestPlan != null && forestEntry != null)
            {
                var placeForest = PlaceForestTrees(forestPlan.Scatter, forestEntry, state);
                while (placeForest.MoveNext())
                    yield return placeForest.Current;
            }

            var placeEntries = PlaceEntries(entries, areaKm2, state);
            while (placeEntries.MoveNext())
                yield return placeEntries.Current;

            var placeRocks = PlaceRocks(context, forestPlan?.Field, state);
            while (placeRocks.MoveNext())
                yield return placeRocks.Current;

            FlushTerrainTrees(bounds);
            if (forestPlan != null)
                ForestDensityFieldMapExport.Write(forestPlan.Field, forestPlan.Scatter, forestPlan.Scatter);

            Debug.Log(
                $"[WorldNaturePlacer] scope={bounds.width:F0}x{bounds.height:F0}m " +
                $"areaKm2={areaKm2:F2} terrainTrees={state.TerrainTrees} " +
                $"gameObjects={state.SpawnedGameObjects} rocks={state.Rocks} rejected={state.RejectedAttempts} " +
                $"terrainsCached={_terrainCache.Count} roadMaskCells={RoadMaskCells} " +
                $"roadSegments={RoadMaskSegments}");
        }

        private IEnumerator PlaceEntries(
            IReadOnlyList<WorldNatureEntry> entries,
            float areaKm2,
            PlacementPassState state)
        {
            for (var e = 0; e < entries.Count; e++)
            {
                var entry = entries[e];
                if (entry?.Prefab == null)
                    continue;
                // Terrain trees come from the single forest scatter; only rocks/props use this loop.
                if (entry.PlacementMode == WorldNaturePlacementMode.TerrainTree)
                    continue;

                // Tile count comes from the cached terrain list, so MaxInstancesPerTile is applied per real
                // tile rather than against the fixed 64 an 8x8 grid would have.
                var targetCount = ComputeTargetCount(entry, areaKm2, _terrainCache.Count);
                var placeEntry = PlaceEntryInstances(entry, targetCount, state);
                while (placeEntry.MoveNext())
                    yield return placeEntry.Current;
            }
        }

        private static WorldNatureEntry FindForestEntry(IReadOnlyList<WorldNatureEntry> entries)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry?.Prefab != null && entry.PlacementMode == WorldNaturePlacementMode.TerrainTree)
                    return entry;
            }

            return null;
        }

        private IEnumerator PlaceForestTrees(
            ForestScatterResult scatter,
            WorldNatureEntry entry,
            PlacementPassState state)
        {
            for (var i = 0; i < scatter.Trees.Length; i++)
            {
                var tree = scatter.Trees[i];
                var sample = new WorldTerrainSample(
                    new Vector2(tree.X, tree.Z), tree.HeightWorldY, Vector3.up, 0f,
                    default, default, 1f, 0f);
                if (TryBufferTerrainTree(entry, sample, state.Rng))
                    state.TerrainTrees++;
                if ((i & 255) == 255)
                    yield return null;
            }
        }

        private IEnumerator PlaceEntryInstances(
            WorldNatureEntry entry,
            int targetCount,
            PlacementPassState state)
        {
            for (var n = 0; n < targetCount; n++)
            {
                if (!TryPickPosition(entry, state, out var sample))
                {
                    state.RejectedAttempts++;
                    state.AttemptBudget++;
                    if ((state.AttemptBudget & 255) == 255)
                        yield return null;
                    continue;
                }

                if (!TryCommitPlacement(entry, sample, state))
                    continue;

                if (((state.SpawnedGameObjects + state.TerrainTrees) & 31) == 31)
                    yield return null;
            }
        }

        private bool TryCommitPlacement(
            WorldNatureEntry entry,
            WorldTerrainSample sample,
            PlacementPassState state)
        {
            if (entry.PlacementMode == WorldNaturePlacementMode.TerrainTree)
            {
                if (!TryBufferTerrainTree(entry, sample, state.Rng))
                    return false;
                state.TerrainTrees++;
                return true;
            }

            if (!TryInstantiate(entry, sample, state.Rng, out var instance))
                return false;

            _spawned.Add(instance);
            state.SpawnedGameObjects++;
            return true;
        }

        private static int ComputeTargetCount(WorldNatureEntry entry, float areaKm2, int terrainCount)
        {
            var density = Mathf.Max(0f, entry.DensityPerKm2);
            if (density <= 0f)
                return 0;

            var fromDensity = Mathf.RoundToInt(density * areaKm2);
            if (entry.MaxInstancesPerTile <= 0 || terrainCount <= 0)
                return fromDensity;

            // The cap is per TILE, so it has to scale with how many tiles the scope really spans. This was a
            // fixed *64 - an 8x8 grid - while the world is 12x12 = 144 tiles, so the whole 144 km2 scope was
            // silently capped at 64 tiles' worth: 11,776 trees, while the profile asked for 500/km2. Measured
            // in the live world: 10,325 placed, and the profile's density never took effect.
            var cap = entry.MaxInstancesPerTile * terrainCount;
            return Mathf.Min(fromDensity, cap);
        }

        private bool TryPickPosition(
            WorldNatureEntry entry,
            PlacementPassState state,
            out WorldTerrainSample sample)
        {
            sample = default;
            for (var attempt = 0; attempt < MaxAttemptsPerInstance; attempt++)
            {
                var x = Mathf.Lerp(state.Bounds.xMin, state.Bounds.xMax, state.Rng.NextFloat01());
                var z = Mathf.Lerp(state.Bounds.yMin, state.Bounds.yMax, state.Rng.NextFloat01());
                var pos = new Vector2(x, z);
                if (!state.TerrainQuery.TrySample(pos, out sample))
                    continue;
                if (!MatchesEntry(entry, sample, state.SeaLevel))
                    continue;
                if (!PassesGrassGate(entry, pos, _grassLayerScratch, state.GrassLayerCount))
                    continue;
                if (CityExclusionBounds.ContainsAny(state.CitySites, pos))
                    continue;
                if (IsRoadExcluded(pos))
                    continue;
                if (_forestDensity != null)
                {
                    var canopy = _forestDensity.SampleWorld(pos);
                    if (canopy <= 0f || state.Rng.NextFloat01() > canopy)
                        continue;
                }

                return true;
            }

            return false;
        }

        private static bool MatchesEntry(
            WorldNatureEntry entry,
            WorldTerrainSample sample,
            float seaLevel)
        {
            if (sample.Water.DepthMeters > 0.15f)
                return false;
            if (entry.MinDistanceToWaterMeters > 0f &&
                sample.Water.DistanceMeters < entry.MinDistanceToWaterMeters)
                return false;
            if (sample.SlopeDegrees > entry.MaxSlopeDegrees)
                return false;

            if (!BiomeMatches(entry, sample.Biome.DominantStableId))
                return false;

            var minElev = entry.ElevationRangeMeters.x;
            var maxElev = entry.ElevationRangeMeters.y;
            if (maxElev <= minElev)
            {
                minElev = DefaultMinElevation;
                maxElev = DefaultMaxElevation;
            }

            var elevAboveSea = sample.HeightWorldY - seaLevel;
            if (elevAboveSea < minElev || elevAboveSea > maxElev)
                return false;

            return true;
        }

        private static bool BiomeMatches(WorldNatureEntry entry, string dominantStableId)
        {
            var allowed = entry.AllowedBiomeIds;
            if (allowed == null || allowed.Length == 0)
                return true;
            if (string.IsNullOrEmpty(dominantStableId))
                return false;

            for (var i = 0; i < allowed.Length; i++)
            {
                if (allowed[i] == dominantStableId)
                    return true;
            }

            return false;
        }

        private bool TryInstantiate(
            WorldNatureEntry entry,
            WorldTerrainSample sample,
            DeterministicRng rng,
            out GameObject instance)
        {
            instance = null;
            var scaleMin = entry.ScaleRange.x > 0f ? entry.ScaleRange.x : 0.85f;
            var scaleMax = entry.ScaleRange.y > scaleMin ? entry.ScaleRange.y : scaleMin + 0.3f;
            var scale = Mathf.Lerp(scaleMin, scaleMax, rng.NextFloat01());
            var yaw = rng.NextFloat01() * 360f;
            var pos = new Vector3(sample.WorldXZ.x, sample.HeightWorldY, sample.WorldXZ.y);

            instance = Instantiate(entry.Prefab, pos, Quaternion.Euler(0f, yaw, 0f), _root);
            instance.transform.localScale = Vector3.one * scale;
            return instance != null;
        }
    }
}
