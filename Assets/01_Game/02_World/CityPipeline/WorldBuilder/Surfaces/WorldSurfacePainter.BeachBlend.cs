using UnityEngine;
namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Noise-driven coastal / shore blending for <see cref="WorldSurfacePainter"/>.</summary>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>How far below the waterline a beach cluster runs before the sea floor takes over.</summary>
        private const float BeachSpillIntoWaterMeters = 10f;

        /// <summary>
        ///     The beach cluster mask at a point: 1 inside a cluster, 0 outside it. Returns 0 on the deep sea
        ///     floor, where no cluster applies, and 0 further than the inland guard from the ocean, so a
        ///     cluster can never reach into the interior. Evaluated once per texel and passed both as the
        ///     absence (which scales the blend) and as the cluster (which drives the fill).
        /// </summary>
        private float BeachClusterAt(float elevAbove, float edgeDistMeters, float worldX, float worldZ)
        {
            if (elevAbove < -BeachSpillIntoWaterMeters)
                return 0f;
            // INLAND GUARD. A beach belongs to a coast, and the blend's own distance falloffs are generous
            // enough that a cluster could otherwise be sampled on ground far from any water. Measured against
            // the ocean edge rather than water generally, so an inland lake cannot pull one in either.
            if (edgeDistMeters > _beachMaxInlandDistanceMeters)
                return 0f;
            return SampleBeachPresence(worldX, worldZ);
        }

        private DeterministicNoise2D BeachBlendNoise =>
            _beachBlendNoise ??= new DeterministicNoise2D(_beachBlendNoiseSeed);
        private float ComputeBeachStrength(in BeachStrengthQueryArgs query) =>
            CoastalSurfaceBlendUtility.ComputeBeachStrength(new CoastalSurfaceBlendUtility.BeachStrengthArgs
            {
                ShoreWeight = query.ShoreWeight,
                Elev = query.Elev,
                SeaLevel = query.SeaLevel,
                WaterDist = query.WaterDist,
                WaterClass = query.WaterClass,
                DominantId = query.DominantId,
                NearOceanCoast = query.NearOceanCoast,
                OceanBeachMaxWaterDistanceMeters = _oceanBeachMaxWaterDistanceMeters,
                BeachMaxElevationAboveSea = EffectiveBeachMaxElevationMeters,
                BeachInlandBlendMeters = _beachInlandBlendMeters,
                EdgeDistMeters = query.WarpedOceanEdgeDistMeters,
                OceanCoastStripWidthMeters = EffectiveBeachOuterMeters
            });
        private float EffectiveBeachOuterMeters
        {
            get
            {
                if (_cachedBeachOuterMeters > 0f)
                    return _cachedBeachOuterMeters;
                if (_paintLandformProfile != null)
                    return _paintLandformProfile.OceanCoastStripWidthMeters + BeachOuterMarginMeters;
                return 230f + BeachOuterMarginMeters;
            }
        }
        private float EffectiveBeachMaxElevationMeters
        {
            get
            {
                var profileMax = _paintLandformProfile != null
                    ? _paintLandformProfile.OceanBeachMaxElevationMeters
                    : Mathf.Max(0.5f, _beachMaxElevationAboveSea);
                return profileMax + 1.5f;
            }
        }
        private bool IsNearOceanCoast(HydrologyPlan water, LandformField landforms, int cx, int cz)
        {
            if (_paintContextReady && landforms != null)
            {
                var center = landforms.CellCenterXZ(cx, cz);
                var bounds = _paintSession.WorldBoundsXZ;
                var layout = _paintBoundaryLayout;
                if (!_paintBoundaryReady)
                    return IsNearOceanCoastHydrology(water, cx, cz);

                var stripDepth = _paintLandformProfile.EdgeBarrierDepthMeters;
                if (!WorldMapBoundaryUtility.TryGetOceanCoastDistance(
                        center.x,
                        center.y,
                        bounds,
                        stripDepth,
                        layout,
                        out var edgeDist))
                    return false;

                var beachOuter = _cachedBeachOuterMeters > 0f
                    ? _cachedBeachOuterMeters
                    : _paintLandformProfile.OceanCoastStripWidthMeters + BeachOuterMarginMeters;
                return edgeDist <= beachOuter;
            }

            return IsNearOceanCoastHydrology(water, cx, cz);
        }
        private static bool IsNearOceanCoastHydrology(HydrologyPlan water, int cx, int cz, int radiusCells = 2)
        {
            if (water?.WaterClass == null || water.Width <= 0 || water.Height <= 0)
                return false;
            for (var dz = -radiusCells; dz <= radiusCells; dz++)
            {
                for (var dx = -radiusCells; dx <= radiusCells; dx++)
                {
                    var x = cx + dx;
                    var z = cz + dz;
                    if (x < 0 || z < 0 || x >= water.Width || z >= water.Height)
                        continue;
                    if (water.WaterClass[water.Index(x, z)] == WorldWaterClass.Ocean)
                        return true;
                }
            }
            return false;
        }
        private void ApplyCoastalBlend(in CoastalBlendApplyArgs args)
        {
            if (args.CoastalT <= 0.02f)
                return;
            var indices = BuildCoastalLayerIndices();
            var noise = BeachBlendNoise;
            var macroScale = Mathf.Max(8f, _beachNoiseScaleMeters);
            var detailScale = Mathf.Max(4f, _beachDetailNoiseScaleMeters);
            var macroOctaves = UseFastPaintSampling ? 2 : 3;
            var macro = noise.Fbm(args.WorldX / macroScale, args.WorldZ / macroScale, macroOctaves);
            var detail = noise.Fbm(
                args.WorldX / detailScale + 31f, args.WorldZ / detailScale + 67f, 2);
            var target = args.Target;
            CoastalSurfaceBlendUtility.SuppressCompetingLayers(
                target.Map, target.Z, target.X, indices, Mathf.Clamp01(args.CoastalT * 1.15f));
            var blend = new CoastalSurfaceBlendUtility.CoastalBlendParams
            {
                CoastalT = args.CoastalT,
                Slope = args.Slope,
                WaterDist = args.WaterDist,
                EdgeDist = args.EdgeDist,
                ElevAbove = args.ElevAbove,
                Moisture = args.Moisture,
                MacroNoise = macro,
                DetailNoise = detail,
                PreferWet = args.PreferWetSand || args.WaterClass == WorldWaterClass.Ocean,
                PreferBlackSand = args.BlackSandCoast,
                PreferRedCliff = args.DominantId is WorldBiomeIds.Scrubland,
                PreferDryDesert = args.DominantId is WorldBiomeIds.Scrubland,
                // Backing biome's authored sand, so a dry coast keeps DesertSand and a marsh coast
                // keeps WetSand instead of one global beach mix.
                DrySandLayer = args.DrySandLayer,
                WetSandLayer = args.WetSandLayer,
                BlackSandLayer = args.BlackSandLayer,
                // The gate reaches well BELOW the waterline so a beach cluster runs into the shallows; the
                // deep floor is left ungated so it keeps the biome's own sand rather than a patchy fill.
                BeachAbsence = 1f - BeachClusterAt(args.ElevAbove, args.EdgeDist, args.WorldX, args.WorldZ),
                BeachCluster = BeachClusterAt(args.ElevAbove, args.EdgeDist, args.WorldX, args.WorldZ),
                Shelter = args.Shelter
            };
            CoastalSurfaceBlendUtility.AccumulateCoastalLayers(
                target.Map, target.Z, target.X, target.Layers, indices, blend);
        }
        private float _beachPresenceLo;
        private float _beachPresenceHi = 1f;
        private bool _beachPresenceRangeReady;
        private Rect _beachPresenceRangeBounds;

        /// <summary>
        ///     Measures the presence noise's OWN range once per session, so the gate below can reach zero.
        /// </summary>
        /// <remarks>
        ///     Value-noise fBm does not span 0..1 — measured on this world it lands inside roughly 0.2..0.8.
        ///     Thresholding it against absolute constants therefore never produced a zero: the first version
        ///     scaled the coastal blend by about 0.5..1.0 across the whole map, which reduced how MUCH sand
        ///     landed while leaving every cell's dominant layer unchanged, so the coast stayed sanded end to
        ///     end and the change was invisible in the paint. Normalising first is what makes "no beach here"
        ///     an actual outcome rather than a smaller beach.
        /// </remarks>
        private void EnsureBeachPresenceRange()
        {
            var bounds = _paintContextReady ? _paintSession.WorldBoundsXZ : default;
            if (bounds.width <= 0f || bounds.height <= 0f)
                return;
            if (_beachPresenceRangeReady && _beachPresenceRangeBounds == bounds)
                return;
            _beachPresenceRangeBounds = bounds;
            _beachPresenceRangeReady = false;

            const int grid = 48;
            var scale = Mathf.Max(24f, _beachPresenceNoiseScaleMeters);
            var noise = BeachBlendNoise;
            var lo = float.MaxValue;
            var hi = float.MinValue;
            for (var i = 0; i < grid; i++)
            {
                var z = Mathf.Lerp(bounds.yMin, bounds.yMax, (i + 0.5f) / grid);
                for (var j = 0; j < grid; j++)
                {
                    var x = Mathf.Lerp(bounds.xMin, bounds.xMax, (j + 0.5f) / grid);
                    var sample = noise.Fbm(x / scale, z / scale, 2);
                    if (sample < lo) lo = sample;
                    if (sample > hi) hi = sample;
                }
            }

            if (hi - lo < 0.02f)
                return;
            _beachPresenceLo = lo;
            _beachPresenceHi = hi;
            _beachPresenceRangeReady = true;
            Debug.Log(
                $"[WorldSurfacePainter] beach presence noise range {lo:F3}..{hi:F3} ({grid}x{grid} samples, " +
                $"scale {scale:F0}m) bareBelow={_beachPresenceBareBelow:F2}");
        }

        /// <summary>
        ///     How much of a beach this stretch of coast is allowed, 1 = full beach, 0 = none.
        /// </summary>
        /// <remarks>
        ///     ONE FIELD DECIDES, AND IT IS A NEW ONE. <c>_beachPresenceBareBelow</c> is the only input, because a
        ///     SerializeField on this component keeps whatever value the loaded scene already holds - editing the
        ///     initializer of an existing field changes nothing at runtime, and the two fields this replaced were
        ///     stuck at 0.30/0.30 from the first version, whose lower edge of 0.0 meant the gate could never
        ///     produce a bare coast at all. A field that has never been serialized is the only kind whose default
        ///     is guaranteed to be honoured, so the whole decision is expressed through that one.
        ///
        ///     The noise is normalised to its measured range first, so the threshold is a percentile of the
        ///     world rather than an absolute value of the noise function.
        /// </remarks>
        private float SampleBeachPresence(float worldX, float worldZ)
        {
            var scale = Mathf.Max(24f, _beachPresenceNoiseScaleMeters);
            var noise = BeachBlendNoise.Fbm(worldX / scale, worldZ / scale, 2);
            var normalized = _beachPresenceRangeReady
                ? Mathf.Clamp01(Mathf.InverseLerp(_beachPresenceLo, _beachPresenceHi, noise))
                : noise;
            // Higher start = fewer beaches AND longer gaps between them; the fixed-width ramp keeps the edge
            // soft without letting a stale serialized value move it to zero.
            var start = Mathf.Clamp(_beachPresenceBareBelow, 0.05f, 0.9f);
            // A SHORT ramp on purpose: the region should read as a whole beach, so a stretch is either beach
            // or not, with only a narrow transition. A wide ramp spread the change across the entire coast
            // and produced partial sand everywhere - spotty rather than full.
            var full = Mathf.Min(1f, start + 0.08f);
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, full, normalized));
        }
        private float SampleBiomeWeightBilinear(
            BiomeField biomes,
            float worldX,
            float worldZ,
            LandformField landforms,
            string stableId)
        {
            if (biomes == null || landforms == null || string.IsNullOrEmpty(stableId))
                return 0f;
            var biomeIndex = ResolveBiomeIndex(biomes, stableId);
            return biomeIndex < 0
                ? 0f
                : SampleBiomeWeightBilinear(biomes, worldX, worldZ, landforms, biomeIndex);
        }
        private static float SampleBiomeWeightBilinear(
            BiomeField biomes,
            float worldX,
            float worldZ,
            LandformField landforms,
            int biomeIndex)
        {
            if (biomes == null || landforms == null || biomeIndex < 0)
                return 0f;
            var invCell = 1f / landforms.CellSize;
            var fx = (worldX - landforms.OriginXZ.x) * invCell - 0.5f;
            var fz = (worldZ - landforms.OriginXZ.y) * invCell - 0.5f;
            var x0 = Mathf.FloorToInt(fx);
            var z0 = Mathf.FloorToInt(fz);
            var tx = fx - x0;
            var tz = fz - z0;
            var w00 = SampleBiomeWeightClamped(biomes, x0, z0, biomeIndex);
            var w10 = SampleBiomeWeightClamped(biomes, x0 + 1, z0, biomeIndex);
            var w01 = SampleBiomeWeightClamped(biomes, x0, z0 + 1, biomeIndex);
            var w11 = SampleBiomeWeightClamped(biomes, x0 + 1, z0 + 1, biomeIndex);
            var wx0 = Mathf.Lerp(w00, w10, tx);
            var wx1 = Mathf.Lerp(w01, w11, tx);
            return Mathf.Lerp(wx0, wx1, tz);
        }
        private static float SampleBiomeWeightClamped(BiomeField biomes, int x, int z, int biomeIndex)
        {
            x = Mathf.Clamp(x, 0, biomes.Width - 1);
            z = Mathf.Clamp(z, 0, biomes.Height - 1);
            return biomes.Weights[biomes.WeightIndex(z * biomes.Width + x, biomeIndex)];
        }
        private static float SamplePlanningFieldBilinear(in PlanningFieldSampleArgs args)
        {
            if (args.Values == null || args.Values.Length == 0 || args.Width <= 0 || args.Height <= 0)
                return args.Fallback;
            var fx = (args.WorldX - args.Origin.x) / args.CellSize - 0.5f;
            var fz = (args.WorldZ - args.Origin.y) / args.CellSize - 0.5f;
            var x0 = Mathf.FloorToInt(fx);
            var z0 = Mathf.FloorToInt(fz);
            var tx = fx - x0;
            var tz = fz - z0;
            var v00 = SamplePlanningFieldClamped(args.Values, args.Width, args.Height, x0, z0, args.Fallback);
            var v10 = SamplePlanningFieldClamped(args.Values, args.Width, args.Height, x0 + 1, z0, args.Fallback);
            var v01 = SamplePlanningFieldClamped(args.Values, args.Width, args.Height, x0, z0 + 1, args.Fallback);
            var v11 = SamplePlanningFieldClamped(args.Values, args.Width, args.Height, x0 + 1, z0 + 1, args.Fallback);
            var vx0 = Mathf.Lerp(v00, v10, tx);
            var vx1 = Mathf.Lerp(v01, v11, tx);
            return Mathf.Lerp(vx0, vx1, tz);
        }
        private static float SamplePlanningFieldClamped(
            float[] values,
            int width,
            int height,
            int x,
            int z,
            float fallback)
        {
            x = Mathf.Clamp(x, 0, width - 1);
            z = Mathf.Clamp(z, 0, height - 1);
            var index = z * width + x;
            if (index < 0 || index >= values.Length)
                return fallback;
            return values[index];
        }
    }
}

