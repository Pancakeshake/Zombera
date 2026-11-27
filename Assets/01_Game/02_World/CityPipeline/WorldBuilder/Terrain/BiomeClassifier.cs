using System.Globalization;
using System.Text;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Fills <see cref="BiomeField"/> from landforms, hydrology, and palette curves.</summary>
    public static partial class BiomeClassifier
    {
        private const float TempNoiseScale = 4800f;
        private const float MoistNoiseScale = 3600f;

        /// <summary>
        ///     Blur radius (cells) for the shoreline shelter high-pass. ~4 cells is roughly 64 m on the Large
        ///     tier, which is cove/headland scale rather than map scale.
        /// </summary>
        private const int ShelterBlurRadiusCells = 4;

        public static BiomeField Classify(in ClassifyArgs args)
        {
            var records = CollectNaturalBiomes(args.Profiles.Palette);
            var stableIds = BuildStableIdArray(records);
            var biomeIndexById = BuildBiomeIndexLookup(records);
            var field = new BiomeField(args.Landforms.Width, args.Landforms.Height, stableIds);
            var landformProfile = args.Profiles.LandformProfile;
            var hydrologyProfile = args.Profiles.HydrologyProfile;
            var tempNoise = new DeterministicNoise2D(args.BiomeSeed);
            var moistNoise = new DeterministicNoise2D(args.BiomeSeed ^ 0x5F3759DF);
            var landformSeed = WorldSubsystemSeeds.Derive(
                args.Session.Seed, args.Session.ProfileVersion, WorldSubsystemSeeds.Landforms);
            var cellCount = field.Width * field.Height;

            // Contour-keyed shore: distance from the real ocean, not from the map edge. Shelter is its
            // high-pass, which is what separates a sheltered cove from an exposed headland.
            var shoreBandMeters = ResolveOceanCoastBandMeters(args.Profiles.Palette);
            var oceanDistance = BiomeOceanDistance.Build(
                args.Hydrology, cellCount, shoreBandMeters * 2.5f);
            BiomeOceanDistance.FillShelter(
                oceanDistance,
                field,
                ShelterBlurRadiusCells,
                args.Landforms != null ? args.Landforms.CellSize : 16f);

            var ctx = new ClassifyLoopContext
            {
                Field = field,
                Landforms = args.Landforms,
                Hydrology = args.Hydrology,
                Records = records,
                BiomeIndexById = biomeIndexById,
                TempNoise = tempNoise,
                MoistNoise = moistNoise,
                CoastNoise = landformProfile != null
                    ? new DeterministicNoise2D(landformSeed + landformProfile.EdgeBarrierSeedOffset)
                    : null,
                SeaLevel = hydrologyProfile != null ? hydrologyProfile.SeaLevelWorldY : 0f,
                ShoreBand = shoreBandMeters,
                EdgeClearance = args.Profiles.MapSize != null
                    ? args.Profiles.MapSize.EdgeClearanceMeters
                    : 500f,
                EdgeDepth = landformProfile != null
                    ? landformProfile.EdgeBarrierDepthMeters
                    : 650f,
                StripWidthMeters = landformProfile != null
                    ? landformProfile.OceanCoastStripWidthMeters
                    : 330f,
                OceanCoastDisplacement = ResolveCoastDisplacement(in args, landformProfile),
                Bounds = args.Session.WorldBoundsXZ,
                BoundaryLayout = WorldMapBoundaryLayout.Resolve(args.Session, landformProfile),
                LandformProfile = landformProfile,
                LockedCells = new bool[cellCount],
                BaseBuildability = new float[cellCount],
                // Contour-keyed shore: distance from the real ocean, not from the map edge.
                OceanDistance = oceanDistance,
                UseRegionAllocation = landformProfile == null || landformProfile.UseBiomeRegionAllocation,
                BiomeSeed = args.BiomeSeed,
                InvTempScale = 1f / TempNoiseScale,
                InvMoistScale = 1f / MoistNoiseScale,
                NoiseOctaves = args.FastClassify ? 2 : 3
            };

            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                    ClassifyCell(ctx, x, z);
            }

            if (ctx.UseRegionAllocation)
            {
                var landform = ctx.LandformProfile;
                BiomeRegionAllocator.Allocate(new BiomeRegionAllocationArgs(
                    field,
                    records,
                    ctx.LockedCells,
                    args.BiomeSeed,
                    args.Landforms.CellSize,
                    landform != null ? landform.BiomeRegionMinPatchKm2 : 0.2f,
                    landform != null ? landform.BiomeRegionCompactnessBias : 1.2f,
                    landform == null || landform.BiomeRegionSinglePatchPerBiome));
                ApplyAllocatedBuildability(ctx);
            }

            ResolveShoreHosts(ctx);
            ExportAlpineBands(ctx);
            return field;
        }

        /// <summary>Sampling stride of the exported alpine bands, in classification cells.</summary>
        private const int AlpineExportStride = 1;

        /// <summary>
        /// Publishes the height/slope rock and snow bands for the offline map and its gate. The
        /// offline map has no snow surface layer of its own, so without this the alpine band was
        /// invisible there; inside Unity the env var is absent and this is a no-op.
        /// </summary>
        private static void ExportAlpineBands(ClassifyLoopContext ctx)
        {
            if (!WorldFeatureExport.Enabled || ctx.Landforms == null)
                return;

            var field = ctx.Field;
            var stride = AlpineExportStride;
            var gridWidth = (field.Width + stride - 1) / stride;
            var gridHeight = (field.Height + stride - 1) / stride;
            var snow = new byte[gridWidth * gridHeight];
            var rock = new byte[gridWidth * gridHeight];
            var snowCells = 0;
            var rockCells = 0;
            var cellSize = ctx.Landforms.CellSize;
            var noise = new DeterministicNoise2D(unchecked(ctx.BiomeSeed ^ 0x51F0A7));
            var noiseScale = cellSize / BiomeOrganicSettings.SnowNoiseWavelengthMeters;

            for (var z = 0; z < field.Height; z += stride)
            {
                for (var x = 0; x < field.Width; x += stride)
                {
                    ctx.Landforms.TryGetHeight(x, z, out var elevation);
                    var slope = LandformFieldSampling.EstimateSlopeDegrees(ctx.Landforms, x, z);
                    var northness = SlopeNorthness(ctx.Landforms, x, z, cellSize);
                    var jitter = noise.Fbm(x * noiseScale, z * noiseScale, 3);
                    BiomeAlpineBands.Evaluate(
                        elevation - ctx.SeaLevel, slope, northness, jitter,
                        out var snowWeight, out var rockWeight);
                    if (IsWater(ctx.Hydrology, z * field.Width + x))
                        snowWeight = 0f;

                    var index = z / stride * gridWidth + x / stride;
                    snow[index] = ToByte(snowWeight);
                    rock[index] = ToByte(rockWeight);
                    if (snow[index] > 0)
                        snowCells++;
                    if (rock[index] > 0)
                        rockCells++;
                }
            }

            var stepMeters = cellSize * stride;
            var json = new StringBuilder(gridWidth * gridHeight * 3);
            json.Append("{\"width\":").Append(field.Width)
                .Append(",\"height\":").Append(field.Height)
                .Append(",\"stride\":").Append(stride)
                .Append(",\"gridWidth\":").Append(gridWidth)
                .Append(",\"gridHeight\":").Append(gridHeight)
                .Append(",\"originX\":").Append(Format(ctx.Bounds.xMin))
                .Append(",\"originZ\":").Append(Format(ctx.Bounds.yMin))
                .Append(",\"stepMeters\":").Append(Format(stepMeters))
                .Append(",\"snowHeightMeters\":").Append(Format(BiomeOrganicSettings.SnowHeightMeters))
                .Append(",\"snowFullMeters\":").Append(Format(BiomeOrganicSettings.SnowFullHeightMeters))
                .Append(",\"snowFadeMeters\":").Append(Format(BiomeOrganicSettings.SnowFadeMeters))
                .Append(",\"snowNoiseMeters\":").Append(Format(BiomeOrganicSettings.SnowLineNoiseMeters))
                .Append(",\"rockHeightMeters\":").Append(Format(BiomeOrganicSettings.AlpineRockHeightMeters))
                .Append(",\"snowCells\":").Append(snowCells)
                .Append(",\"rockCells\":").Append(rockCells)
                .Append(",\"snow\":\"").Append(System.Convert.ToBase64String(snow))
                .Append("\",\"rock\":\"").Append(System.Convert.ToBase64String(rock))
                .Append("\"}");
            WorldFeatureExport.Write("w4_alpine", json.ToString());
        }

        /// <summary>
        /// 1 for a slope whose surface normal points to world +Z, 0 for -Z, 0.5 when level.
        /// This is the "north-facing" term used by the snow band; +Z is north for the map.
        /// </summary>
        private static float SlopeNorthness(LandformField field, int x, int z, float cellSize)
        {
            var step = Mathf.Max(0.01f, cellSize * 2f);
            var dhdx = (LandformFieldSampling.SampleClamped(field, x + 1, z) -
                LandformFieldSampling.SampleClamped(field, x - 1, z)) / step;
            var dhdz = (LandformFieldSampling.SampleClamped(field, x, z + 1) -
                LandformFieldSampling.SampleClamped(field, x, z - 1)) / step;
            var normalZ = -dhdz / Mathf.Sqrt(dhdx * dhdx + dhdz * dhdz + 1f);
            return Mathf.Clamp01(0.5f + 0.5f * normalZ);
        }

        private static bool IsWater(HydrologyPlan hydrology, int cell) =>
            hydrology != null && cell < hydrology.WaterClass.Length &&
            hydrology.WaterClass[cell] != WorldWaterClass.None;

        private static byte ToByte(float weight) =>
            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(weight) * 255f), 0, 255);

        private static string Format(float value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        ///     Signed shoreline displacement bundle for the classifier. Built from the same profile values
        ///     and the same session as the height compose, so the painted shore band cannot drift from
        ///     the gameplay shore.
        /// </summary>
        private static OceanCoastDisplacement ResolveCoastDisplacement(
            in ClassifyArgs args,
            LandformProfile landformProfile)
        {
            if (landformProfile == null)
                return default;

            var ringWidth = LandformComposeParams.ResolveOceanRingWidthMeters(in args.Session);
            var mapSpan = Mathf.Max(1f, args.Session.WorldBoundsXZ.width);
            return new OceanCoastDisplacement(
                ringWidth,
                ringWidth > 0f ? landformProfile.OceanCoastDisplacementRingFraction : 0f,
                ringWidth > 0f ? landformProfile.OceanCoastMinWetMarginRingFraction : 0f,
                ringWidth > 0f ? landformProfile.OceanCoastDomainWarpRingFraction : 0f,
                landformProfile.OceanCoastErosionAmplitudeMeters,
                mapSpan,
                inlandBiasRingFraction: ringWidth > 0f
                    ? landformProfile.OceanCoastInlandBiasRingFraction
                    : 0f,
                perEdgeAmplitudeMin: landformProfile.OceanCoastPerEdgeAmplitudeMin,
                perEdgeAmplitudeMax: landformProfile.OceanCoastPerEdgeAmplitudeMax,
                seed: args.Session.Seed,
                wetMarginSoftnessRingFraction: ringWidth > 0f
                    ? landformProfile.OceanCoastWetMarginSoftnessRingFraction
                    : 0f,
                edgeUndulationRingFraction: ringWidth > 0f
                    ? landformProfile.OceanCoastEdgeUndulationRingFraction
                    : 0f);
        }

        /// <summary>
        /// Gives every Shore cell the biome of the inland cell it borders, so coastal paint fuses
        /// with the region behind it (a scrub coast sands dry desert sand, a marsh coast wet mud) instead
        /// of falling back to one global beach mix.
        /// </summary>
        private static void ResolveShoreHosts(ClassifyLoopContext ctx)
        {
            var field = ctx.Field;
            var cellCount = field.Width * field.Height;
            var ocean = IndexOfStableId(field, WorldBiomeIds.Ocean);
            var shore = IndexOfStableId(field, WorldBiomeIds.Shore);
            if (shore < 0)
                return;

            var queue = new int[cellCount];
            var tail = 0;
            for (var cell = 0; cell < cellCount; cell++)
            {
                if (ctx.LockedCells[cell])
                    continue;
                var dominant = field.DominantBiomeIndex[cell];
                if (dominant < 0 || dominant == ocean || dominant == shore)
                    continue;
                field.ShoreHostBiomeIndex[cell] = dominant;
                queue[tail++] = cell;
            }

            var width = field.Width;
            var height = field.Height;
            var head = 0;
            while (head < tail)
            {
                var cell = queue[head++];
                var host = field.ShoreHostBiomeIndex[cell];
                var x = cell % width;
                var z = cell / width;
                if (x > 0)
                    TrySeedShoreHost(field, ctx, shore, queue, ref tail, cell - 1, host);
                if (x < width - 1)
                    TrySeedShoreHost(field, ctx, shore, queue, ref tail, cell + 1, host);
                if (z > 0)
                    TrySeedShoreHost(field, ctx, shore, queue, ref tail, cell - width, host);
                if (z < height - 1)
                    TrySeedShoreHost(field, ctx, shore, queue, ref tail, cell + width, host);
            }
        }

        private static void TrySeedShoreHost(
            BiomeField field,
            ClassifyLoopContext ctx,
            int shoreIndex,
            int[] queue,
            ref int tail,
            int neighbour,
            int host)
        {
            if (field.ShoreHostBiomeIndex[neighbour] >= 0)
                return;
            if (!ctx.LockedCells[neighbour] || field.DominantBiomeIndex[neighbour] != shoreIndex)
                return;

            field.ShoreHostBiomeIndex[neighbour] = host;
            queue[tail++] = neighbour;
        }

        private static int IndexOfStableId(BiomeField field, string stableId)
        {
            for (var i = 0; i < field.BiomeStableIds.Length; i++)
            {
                if (field.BiomeStableIds[i] == stableId)
                    return i;
            }

            return -1;
        }

        /// <summary>
        ///     Coast band width for classification, in metres. Owned by the biome palette: this is a
        ///     paint band, and reading it from <see cref="HydrologyProfile.ShoreBlendWidthMeters"/>
        ///     made a carving number silently govern biome identity.
        /// </summary>
        private static float ResolveOceanCoastBandMeters(WorldBiomePalette palette) =>
            palette != null ? palette.OceanCoastBandWidthMeters : 18f;

        private static List<WorldBiomeRecord> CollectNaturalBiomes(WorldBiomePalette palette)
        {
            var list = new List<WorldBiomeRecord>(20);
            if (palette?.Biomes == null) return list;

            for (var i = 0; i < palette.Biomes.Count; i++)
            {
                var record = palette.Biomes[i];
                if (record == null || record.IsCityAreaOverlay) continue;
                list.Add(record);
            }

            if (list.Count == 0)
                list.Add(new WorldBiomeRecord { StableId = "Plains" });
            return list;
        }

        private static string[] BuildStableIdArray(List<WorldBiomeRecord> records)
        {
            var stableIds = new string[records.Count];
            for (var i = 0; i < records.Count; i++)
                stableIds[i] = records[i].StableId;
            return stableIds;
        }

        private static Dictionary<string, int> BuildBiomeIndexLookup(List<WorldBiomeRecord> records)
        {
            var lookup = new Dictionary<string, int>(records.Count);
            for (var i = 0; i < records.Count; i++)
                lookup[records[i].StableId] = i;
            return lookup;
        }

        private static void ClassifyCell(ClassifyLoopContext ctx, int x, int z)
        {
            var cell = z * ctx.Field.Width + x;
            ctx.Landforms.TryGetHeight(x, z, out var elev);
            var waterClass = SampleWaterClass(ctx.Hydrology, cell);
            var slope = LandformFieldSampling.EstimateSlopeDegrees(ctx.Landforms, x, z);
            var center = ctx.Landforms.CellCenterXZ(x, z);
            var elevNorm = Mathf.Clamp01((elev - (ctx.SeaLevel - 20f)) / 720f);

            // Climate and slope are sampled for every cell — including Ocean — before the locked
            // coastal classification runs, so downstream sampling never sees empty columns.
            SampleClimate(ctx, cell, center, elevNorm, out var waterDist);
            ctx.Field.Slope[cell] = slope;

            if (TryClassifyOceanCell(ctx, cell, waterClass))
                return;

            var depth = SampleDepth(ctx.Hydrology, cell);
            var edgeDist = WorldMapBoundaryUtility.DistanceToRectEdge(center.x, center.y, ctx.Bounds);
            var onMountainBarrier = IsMountainBarrierCell(ctx, center, edgeDist);

            if (TryClassifyOceanShore(ctx, cell, center, elevNorm, slope))
                return;

            var scalars = new ForcedBiomeScalars(
                waterDist,
                ctx.ShoreBand,
                elev,
                ctx.SeaLevel,
                elevNorm,
                slope,
                ctx.LandformProfile?.BiomeForcedBoostScale ?? 1f);
            FinalizeCellBiome(ctx, cell, in scalars, onMountainBarrier);
            FinalizeBuildability(ctx, cell, waterClass, depth, edgeDist, slope, onMountainBarrier);
        }

        private static void FinalizeCellBiome(
            ClassifyLoopContext ctx,
            int cell,
            in ForcedBiomeScalars scalars,
            bool onMountainBarrier)
        {
            EvaluateWeights(ctx.Field, ctx.Records, cell, scalars.ElevNorm, scalars.Slope);
            ApplyForcedBiomes(new ForcedBiomeBoostArgs(
                ctx.Field, ctx.BiomeIndexById, cell, in scalars));

            // Structural edge mountains stay a bounded preference so the allocator still owns the
            // cell; the elevation/slope samples plus this boost keep the wall looking like Mountains.
            if (onMountainBarrier)
            {
                BoostBiome(
                    new ForcedBiomeBoostArgs(ctx.Field, ctx.BiomeIndexById, cell, in scalars),
                    6f,
                    WorldBiomeIds.Mountains);
            }

            NormalizeWeights(ctx.Field, cell);
            ComputeDominantBiome(ctx.Field, cell);
        }

        private static void FinalizeBuildability(
            ClassifyLoopContext ctx,
            int cell,
            WorldWaterClass waterClass,
            float depth,
            float edgeDist,
            float slope,
            bool onMountainBarrier)
        {
            var slopeSuit = Mathf.Clamp01(1f - slope / 35f);
            var waterSuit = waterClass == WorldWaterClass.None ? 1f : 0f;
            var edgeSuit = Mathf.Clamp01(edgeDist / Mathf.Max(1f, ctx.EdgeClearance));
            var baseValue = onMountainBarrier ? 0f : slopeSuit * waterSuit * edgeSuit;
            ctx.BaseBuildability[cell] = baseValue;

            var biomeMult = ctx.UseRegionAllocation
                ? 1f
                : SampleDominantBuildability(ctx.Field, ctx.Records, cell);
            ctx.Field.Buildability[cell] = Mathf.Clamp01(baseValue * biomeMult);
            ctx.Field.NoBuild[cell] = onMountainBarrier ||
                waterClass == WorldWaterClass.Lake ||
                (waterClass == WorldWaterClass.River && depth > 1.25f) ||
                edgeDist < 40f;
        }

        /// <summary>
        /// Re-derives buildability from the allocated biome, so the same authority that decides the
        /// visual biome also decides buildability and road costs.
        /// </summary>
        private static void ApplyAllocatedBuildability(ClassifyLoopContext ctx)
        {
            for (var cell = 0; cell < ctx.BaseBuildability.Length; cell++)
            {
                if (ctx.LockedCells[cell])
                    continue;

                var index = ctx.Field.DominantBiomeIndex[cell];
                var multiplier = index >= 0 && index < ctx.Records.Count
                    ? ctx.Records[index].BuildabilityMultiplier
                    : 1f;
                ctx.Field.Buildability[cell] = Mathf.Clamp01(ctx.BaseBuildability[cell] * multiplier);
            }
        }

        private static WorldWaterClass SampleWaterClass(HydrologyPlan hydrology, int cell) =>
            hydrology != null && cell < hydrology.WaterClass.Length
                ? hydrology.WaterClass[cell]
                : WorldWaterClass.None;

        private static float SampleWaterDist(HydrologyPlan hydrology, int cell) =>
            hydrology != null && cell < hydrology.DistanceToWaterMeters.Length
                ? hydrology.DistanceToWaterMeters[cell]
                : 9999f;

        private static float SampleFlow(HydrologyPlan hydrology, int cell) =>
            hydrology != null && cell < hydrology.FlowAccumulation.Length
                ? hydrology.FlowAccumulation[cell]
                : 1f;

        private static float SampleDepth(HydrologyPlan hydrology, int cell) =>
            hydrology != null && cell < hydrology.DepthMeters.Length
                ? hydrology.DepthMeters[cell]
                : 0f;

        private static void EvaluateWeights(
            BiomeField field,
            List<WorldBiomeRecord> records,
            int cell,
            float elevNorm,
            float slope)
        {
            var slopeNorm = Mathf.Clamp01(slope / 45f);
            for (var b = 0; b < records.Count; b++)
            {
                var record = records[b];
                var w = record.Priority;
                w *= Eval(record.TemperatureCurve, field.Temperature[cell]);
                w *= Eval(record.MoistureCurve, field.Moisture[cell]);
                w *= Eval(record.ElevationCurve, elevNorm);
                w *= Eval(record.SlopeCurve, slopeNorm);
                field.Weights[field.WeightIndex(cell, b)] = Mathf.Max(0f, w);
            }
        }

        private static void BlendExclusiveBiome(
            BiomeField field,
            Dictionary<string, int> biomeIndexById,
            int cell,
            float amount,
            params string[] stableIds)
        {
            amount = Mathf.Clamp01(amount);
            if (amount <= 0f)
                return;

            var target = -1;
            for (var i = 0; i < stableIds.Length; i++)
            {
                if (!biomeIndexById.TryGetValue(stableIds[i], out var b))
                    continue;
                target = b;
                break;
            }

            if (target < 0)
                return;

            var keep = 1f - amount;
            for (var b = 0; b < field.BiomeCount; b++)
                field.Weights[field.WeightIndex(cell, b)] *= keep;

            field.Weights[field.WeightIndex(cell, target)] += amount;
        }

        private static void ForceExclusiveBiome(
            BiomeField field,
            Dictionary<string, int> biomeIndexById,
            int cell,
            params string[] stableIds)
        {
            for (var b = 0; b < field.BiomeCount; b++)
                field.Weights[field.WeightIndex(cell, b)] = 0f;

            for (var i = 0; i < stableIds.Length; i++)
            {
                if (!biomeIndexById.TryGetValue(stableIds[i], out var b))
                    continue;
                field.Weights[field.WeightIndex(cell, b)] = 1f;
                field.DominantBiomeIndex[cell] = b;
                return;
            }

            field.Weights[field.WeightIndex(cell, 0)] = 1f;
            field.DominantBiomeIndex[cell] = 0;
        }

        private static void NormalizeWeights(BiomeField field, int cell)
        {
            var sum = 0f;
            for (var b = 0; b < field.BiomeCount; b++)
                sum += field.Weights[field.WeightIndex(cell, b)];

            if (sum <= 1e-6f)
            {
                field.Weights[field.WeightIndex(cell, 0)] = 1f;
                return;
            }

            for (var b = 0; b < field.BiomeCount; b++)
                field.Weights[field.WeightIndex(cell, b)] /= sum;
        }

        private static void ComputeDominantBiome(BiomeField field, int cell)
        {
            var best = 0;
            var bestW = float.NegativeInfinity;
            for (var b = 0; b < field.BiomeCount; b++)
            {
                var w = field.Weights[field.WeightIndex(cell, b)];
                if (w <= bestW) continue;
                bestW = w;
                best = b;
            }

            field.DominantBiomeIndex[cell] = best;
        }

        private static float SampleDominantBuildability(
            BiomeField field,
            List<WorldBiomeRecord> records,
            int cell)
        {
            var index = field.DominantBiomeIndex[cell];
            if (index < 0 || index >= records.Count)
                return 1f;
            return records[index].BuildabilityMultiplier;
        }

        private static float Eval(AnimationCurve curve, float t) =>
            curve != null ? Mathf.Max(0f, curve.Evaluate(t)) : 1f;
    }
}
