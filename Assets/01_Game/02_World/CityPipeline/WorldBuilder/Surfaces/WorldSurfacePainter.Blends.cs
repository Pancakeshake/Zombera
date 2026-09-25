using System;
using System.Collections.Generic;
using UnityEngine;
namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Mountain elevation rock/snow bands and inland grass for <see cref="WorldSurfacePainter"/>.</summary>
    public sealed partial class WorldSurfacePainter
    {
        private DeterministicNoise2D MountainBlendNoise =>
            _mountainBlendNoise ??= new DeterministicNoise2D(_mountainBlendNoiseSeed);
        private DeterministicNoise2D MainGrassNoise =>
            _mainGrassNoise ??= new DeterministicNoise2D(_mainGrassNoiseSeed);
        private void SuppressVegetationForElevationBand(float[,,] map, int z, int x, float strength)
        {
            var keep = 1f - Mathf.Clamp01(strength);
            if (keep >= 0.999f)
                return;
            if (_layerGrassGreen >= 0)
                map[z, x, _layerGrassGreen] *= keep;
            if (_layerGrassYellow >= 0)
                map[z, x, _layerGrassYellow] *= keep;
            if (_layerGrass >= 0)
                map[z, x, _layerGrass] *= keep;
            if (_layerSparseGrass >= 0)
                map[z, x, _layerSparseGrass] *= keep;
            if (_layerDirt >= 0)
                map[z, x, _layerDirt] *= keep;
        }
        private void ApplyValleyForestFloor(in ValleyForestFloorArgs args)
        {
            if (args.DominantId != "Forest" && args.DominantId != "Hills" && args.DominantId != "Wetland")
                return;
            if (args.ElevAbove > _rockMinElevationMeters - 30f || args.Slope > 24f)
                return;
            var valley = Mathf.InverseLerp(_rockMinElevationMeters - 30f, 80f, args.ElevAbove);
            var flat = Mathf.InverseLerp(22f, 8f, args.Slope);
            var wet = Mathf.Lerp(0.65f, 1f, args.Moisture);
            var amount = valley * flat * wet * 0.5f;
            if (amount <= 0.03f)
                return;
            var target = args.Target;
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerDirt, amount);
            if (_layerGrassGreen >= 0)
                target.Map[target.Z, target.X, _layerGrassGreen] *= 1f - amount * 0.35f;
        }
        private void ApplyElevationDirtBand(
            float[,,] map,
            int z,
            int x,
            int layers,
            float slope,
            float elevAbove,
            in BiomeElevationLayers biomeLayers)
        {
            // The shared dirt band only deposits on biomes whose authored ground already carries
            // dirt or grass; a pure rock / sand / ash biome keeps its own ground.
            if (!biomeLayers.GroundHasDirt && !biomeLayers.GroundHasGrass)
                return;
            // Never let the dirt band reach its own rock band: above this the biome's authored rock
            // ladder owns the surface, so high mountains show cliff instead of a dirt cap.
            var rockStart = biomeLayers.RockBandStart(_rockMinElevationMeters, _rockFullElevationMeters);
            if (elevAbove < _dirtBandMinElevationMeters || elevAbove >= rockStart)
                return;
            var elevDirt = Mathf.InverseLerp(_dirtBandMinElevationMeters, _dirtBandFullElevationMeters, elevAbove);
            var slopeDamp = Mathf.InverseLerp(38f, 16f, slope);
            var amount = elevDirt * slopeDamp * 0.45f;
            if (amount <= 0.03f)
                return;
            AddLayerByIndex(map, z, x, layers, _layerDirt, amount);
        }
        /// <summary>
        /// Scales every soft ground layer (grass family plus Dirt) by <paramref name="keep"/> on one
        /// texel. Used by the interior rock tiers so exposed rock thins vegetation and dirt in every
        /// biome, not just the flatland ones.
        /// </summary>
        private void DampSoftGroundLayers(float[,,] map, int z, int x, float keep)
        {
            if (keep >= 0.999f)
                return;
            if (_layerDirt >= 0)
                map[z, x, _layerDirt] *= keep;
            if (_layerGrassGreen >= 0)
                map[z, x, _layerGrassGreen] *= keep;
            if (_layerGrassYellow >= 0)
                map[z, x, _layerGrassYellow] *= keep;
            if (_layerGrass >= 0)
                map[z, x, _layerGrass] *= keep;
            if (_layerSparseGrass >= 0)
                map[z, x, _layerSparseGrass] *= keep;
            if (_layerMeadowGrass >= 0)
                map[z, x, _layerMeadowGrass] *= keep;
            if (_layerDryForestFloor >= 0)
                map[z, x, _layerDryForestFloor] *= keep;
            if (_layerJungleFloor >= 0)
                map[z, x, _layerJungleFloor] *= keep;
        }

        private float ApplyElevationRockBand(in ElevationRockBandArgs args)
        {
            // Each biome starts its cliff rock at its own elevation, so biomes whose normal ground is
            // already rock or ash keep that ground until real high ground / steep faces appear.
            var rockLayers = args.Layers;
            var rockStart = rockLayers.RockBandStart(_rockMinElevationMeters, _rockFullElevationMeters);
            var rockFull = rockLayers.RockBandFull(_rockMinElevationMeters, _rockFullElevationMeters);
            var elevRock = args.ElevAbove <= rockStart
                ? 0f
                : Mathf.InverseLerp(rockStart, rockFull, args.ElevAbove);
            var slopeRock = Mathf.InverseLerp(20f, 48f, args.Slope);
            var slopeExposure = Mathf.InverseLerp(14f, 32f, args.Slope);
            var combined = Mathf.Max(elevRock * slopeExposure, slopeRock * 0.5f);
            if (!IsRockyBiome(args.DominantId) && !IsSnowyBiome(args.DominantId))
            {
                combined *= Mathf.InverseLerp(12f, 24f, args.Slope);
                combined *= Mathf.Lerp(0.4f, 1f, args.SnowBiomeWeight + elevRock);
            }
            if (combined <= 0.03f)
                return 0f;
            var blend = EvaluateMountainSurfaceWeights(
                args.WorldX,
                args.WorldZ,
                args.Slope,
                args.ElevAbove,
                rockStart,
                rockFull,
                args.SnowMin,
                args.SnowFull);
            var exposedRock = blend.x + blend.y;
            if (exposedRock <= 0.01f)
                return 0f;
            var target = args.Target;
            SuppressVegetationForElevationBand(
                target.Map, target.Z, target.X, combined * Mathf.Lerp(0.45f, 0.8f, exposedRock));
            AddLayerByIndex(
                target.Map, target.Z, target.X, target.Layers, rockLayers.Cliff, combined * blend.x);
            // The authored high-rock surface always lands, so high ground reads as the biome's light
            // rock instead of leftover dirt. Only the deposit strength scales with a summit cap.
            var highRockWeight = rockLayers.AllowsSnow ? rockLayers.PeakStrength : 1f;
            AddLayerByIndex(
                target.Map, target.Z, target.X, target.Layers, rockLayers.HighRock,
                combined * blend.y * highRockWeight);
            return combined * exposedRock;
        }
        private void ApplyElevationSnowBand(in ElevationSnowBandArgs args)
        {
            // No authored summit cap in this biome means no snow at any elevation.
            if (!args.Layers.AllowsSnow)
                return;
            if (args.ElevAbove < args.SnowMin)
                return;
            var elevFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(args.SnowMin, args.SnowFull, args.ElevAbove));
            if (elevFactor <= 0.02f)
                return;
            var blend = EvaluateMountainSurfaceWeights(
                args.WorldX,
                args.WorldZ,
                args.Slope,
                args.ElevAbove,
                _rockMinElevationMeters,
                _rockFullElevationMeters,
                args.SnowMin,
                args.SnowFull);
            var snowAmount = blend.z * Mathf.Lerp(0.7f, 1.2f, elevFactor) * args.Layers.PeakStrength;
            if (args.SnowBiomeWeight > 0.12f)
            {
                snowAmount = Mathf.Max(
                    snowAmount,
                    blend.z * args.SnowBiomeWeight * (_cliffSnowMaxWeight + 0.4f) *
                    args.Layers.PeakStrength);
            }
            if (snowAmount <= 0.02f)
                return;
            var suppress = Mathf.Max(snowAmount * 0.75f, args.RockStrength * 0.35f, elevFactor * 0.55f);
            var target = args.Target;
            SuppressVegetationForElevationBand(target.Map, target.Z, target.X, suppress);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, args.Layers.Peak, snowAmount);
        }
        /// <summary>
        ///     Keeps meadow / sparse grass on higher gentle slopes until snow/rock take over.
        ///     Fires only for biomes whose authored ground contains grass, so gullies in Scrubland
        ///     and Mountains never catch green streaks down their rock faces.
        /// </summary>
        private void ApplyHighlandGrass(in HighlandGrassArgs args)
        {
            if (!args.Layers.GroundHasGrass)
                return;
            if (args.ElevAbove < 25f || args.ElevAbove >= args.SnowFull)
                return;
            if (args.Slope > 42f)
                return;
            var climb = Mathf.InverseLerp(25f, Mathf.Max(90f, args.SnowMin - 20f), args.ElevAbove);
            var beforeSnow = 1f - Mathf.InverseLerp(args.SnowMin - 50f, args.SnowFull, args.ElevAbove);
            var gentle = Mathf.InverseLerp(42f, 6f, args.Slope);
            var amount = climb * beforeSnow * Mathf.Lerp(0.7f, 1.2f, gentle);
            if (amount <= 0.02f)
                return;
            var noise = MainGrassNoise;
            var scale = Mathf.Max(10f, _mainGrassNoiseScaleMeters * 1.15f);
            var patch = noise.Fbm(args.WorldX / scale, args.WorldZ / scale, 2);
            amount *= Mathf.Lerp(1.05f, 1.55f, patch);
            var target = args.Target;
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerGrassGreen, amount * 0.95f);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerMeadowGrass, amount * 0.65f);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerSparseGrass, amount * 0.5f);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerGrassYellow, amount * 0.3f);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerGrass, amount * 0.28f);
        }
        private static bool IsRockyBiome(string stableId) =>
            stableId == WorldBiomeIds.Hills ||
            stableId == WorldBiomeIds.Mountains ||
            stableId == WorldBiomeIds.Scrubland;
        private static bool IsSnowyBiome(string stableId) =>
            stableId == WorldBiomeIds.Mountains;
        private void ApplyMainGrassMix(in MainGrassMixArgs args)
        {
            if (args.Scale <= 0f)
                return;

            var noiseScale = Mathf.Max(8f, _mainGrassNoiseScaleMeters);
            var noise = MainGrassNoise;
            var macro = noise.Fbm(args.WorldX / noiseScale, args.WorldZ / noiseScale, 1);
            var detail = noise.Fbm(
                args.WorldX / (noiseScale * 0.45f) + 19f,
                args.WorldZ / (noiseScale * 0.45f) + 53f,
                2);
            var target = args.Target;
            if (TryApplySpecialMainGrass(in args, macro, detail))
                return;
            var grassGreen = Mathf.Lerp(0.35f, 0.55f, macro) * args.Scale;
            var grassYellow = Mathf.Lerp(0.28f, 0.45f, detail) * args.Scale * _mainGrassYellowScale;
            var grassAlt = Mathf.Lerp(0.12f, 0.28f, 1f - macro) * args.Scale *
                           Mathf.Lerp(0.7f, 1.1f, args.Moisture);
            var sparse = Mathf.Lerp(0.08f, 0.22f, detail) * args.Scale * (1f - args.Moisture * 0.5f);
            var meadow = args.Moisture > 0.55f
                ? Mathf.Lerp(0.08f, 0.22f, args.Moisture) * args.Scale * Mathf.Lerp(0.4f, 1f, macro)
                : 0f;
            var dryFloor = args.Moisture < 0.35f && args.DominantId is "Hills" or "Plains" or "Forest"
                ? Mathf.Lerp(0.05f, 0.16f, 1f - args.Moisture) * args.Scale * detail
                : 0f;
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerGrassGreen, grassGreen);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerGrassYellow, grassYellow);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerGrass, grassAlt);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerSparseGrass, sparse);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerMeadowGrass, meadow);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerDryForestFloor, dryFloor);
        }
        private bool TryApplySpecialMainGrass(in MainGrassMixArgs args, float macro, float detail)
        {
            var target = args.Target;
            switch (args.DominantId)
            {
                case WorldBiomeIds.Scrubland:
                    AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerMeadowGrass,
                        Mathf.Lerp(0.35f, 0.55f, macro) * args.Scale);
                    AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerSparseGrass,
                        Mathf.Lerp(0.3f, 0.5f, detail) * args.Scale);
                    return true;
                case WorldBiomeIds.Forest:
                    AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerDryForestFloor,
                        Mathf.Lerp(0.4f, 0.6f, macro) * args.Scale);
                    AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, _layerSparseGrass,
                        Mathf.Lerp(0.25f, 0.4f, detail) * args.Scale);
                    return true;
                default:
                    return false;
            }
        }
        private const float MainGrassBeachCutoff = CoastalSurfaceBlendUtility.BeachSoftMin;
        private void ApplyExplicitSurfaceWeights(
            float[,,] map,
            int z,
            int x,
            int layers,
            WorldBiomeRecord record,
            float scale)
        {
            if (scale <= 0f) return;
            if (record?.SurfaceWeights == null || record.SurfaceWeights.Count == 0)
            {
                AddLayer(map, z, x, layers, DefaultSemantic(record), scale);
                return;
            }
            for (var i = 0; i < record.SurfaceWeights.Count; i++)
            {
                var entry = record.SurfaceWeights[i];
                if (entry == null) continue;
                AddLayer(map, z, x, layers, entry.SurfaceSemantic, scale * entry.Weight);
            }
        }
        private void ApplyDominantSpecialtySurfaces(
            float[,,] map,
            int z,
            int x,
            int layers,
            List<WorldBiomeRecord> records,
            string dominantId,
            float scale)
        {
            if (scale <= 0.001f)
                return;
            var record = FindBiomeRecord(records, dominantId);
            ApplyExplicitSurfaceWeights(map, z, x, layers, record, scale);
        }
        // NOTE: the 'scale' parameter is retained (callers pass 1f) because the reverted P21d experiment is the
        // only thing that ever passed anything else. It is kept rather than removed so a future attempt that
        // needs a strength does not have to re-thread it through both call sites; delete it if that is not
        // wanted.
        private System.Collections.Concurrent.ConcurrentDictionary<string, WorldBiomeRecord> _biomeRecordByStableId;
        private List<WorldBiomeRecord> _cachedBiomeRecordList;
        private readonly object _biomeRecordLock = new();

        /// <summary>
        ///     Resolves a biome record by stable id, rebuilding the lookup when the record list changes.
        /// </summary>
        /// <remarks>
        ///     THIS IS CALLED FROM A PARALLEL TILE LOOP (PaintNaturalSurfacesStage -> Parallel.For ->
        ///     PaintNaturalSurfaceCpu -> PaintTexel), and the rebuild used to be unguarded, so two threads
        ///     reaching a stale cache at the same time filled the SAME Dictionary concurrently. Measured
        ///     failure: "InvalidOperationException: Operations that change non-concurrent collections must
        ///     have exclusive access ... The collection's state is no longer correct", which failed the whole
        ///     run at the surfaces stage.
        ///
        ///     The lock makes the rebuild happen once, and the new map is published ONLY after it is fully
        ///     built, so readers never observe a half-filled dictionary. A ConcurrentDictionary on top of that
        ///     keeps the map itself safe if a future change ever writes to it outside the lock.
        /// </remarks>
        private WorldBiomeRecord FindBiomeRecord(List<WorldBiomeRecord> records, string stableId)
        {
            if (records == null || string.IsNullOrEmpty(stableId))
                return null;

            var map = _biomeRecordByStableId;
            if (records != _cachedBiomeRecordList || map == null)
            {
                lock (_biomeRecordLock)
                {
                    if (records != _cachedBiomeRecordList || _biomeRecordByStableId == null)
                    {
                        var built = new System.Collections.Concurrent.ConcurrentDictionary<string, WorldBiomeRecord>(
                            System.StringComparer.Ordinal);
                        for (var i = 0; i < records.Count; i++)
                        {
                            var record = records[i];
                            if (record == null || string.IsNullOrEmpty(record.StableId))
                                continue;

                            built[record.StableId] = record;
                        }

                        _cachedBiomeRecordList = records;
                        _biomeRecordByStableId = built;
                    }

                    map = _biomeRecordByStableId;
                }
            }

            return map.TryGetValue(stableId, out var found) ? found : null;
        }
        private static bool ShouldUseMainGrassBase(
            WorldWaterClass waterClass,
            float coastalT,
            string dominantId,
            bool nearOceanCoast)
        {
            if (waterClass != WorldWaterClass.None)
                return false;
            if (coastalT > MainGrassBeachCutoff)
                return false;
            if (nearOceanCoast && coastalT > 0.12f)
                return false;
            return dominantId switch
            {
                WorldBiomeIds.Ocean => false,
                WorldBiomeIds.Shore when nearOceanCoast => false,
                WorldBiomeIds.Mountains => false,
                WorldBiomeIds.Scrubland => false,
                WorldBiomeIds.Wetland => false,
                _ => true
            };
        }
        private static string DefaultSemantic(WorldBiomeRecord record)
        {
            if (record == null || string.IsNullOrEmpty(record.StableId)) return "GrassGreen";
            return record.StableId switch
            {
                WorldBiomeIds.Ocean => "Sand",
                WorldBiomeIds.Shore => "Sand",
                WorldBiomeIds.Mountains => "CliffBright",
                WorldBiomeIds.Scrubland => "CliffRed",
                WorldBiomeIds.Wetland => "Dirt",
                _ => "GrassGreen"
            };
        }
    }
}

