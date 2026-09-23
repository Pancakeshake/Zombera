using System.Collections.Generic;
using UnityEngine;
namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Soft multi-biome surface blending for <see cref="WorldSurfacePainter"/>.</summary>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>
        ///     Per-session blend floor, owned by <see cref="TerrainPaintProfile"/>. Biome records holding less
        ///     than this share of a texel contribute NOTHING to it.
        /// </summary>
        /// <remarks>
        ///     MEASURED WHY THIS MATTERS. Sampling the alphamap at the points actually visible from a
        ///     coastal camera found ELEVEN layers present over 50-80% of the frame with no dominant
        ///     surface at all: the heaviest was 0.167 and the rest ran 0.03-0.14. At that point every
        ///     renderer must still pick something per texel, and with eleven near-equal candidates the
        ///     pick is arbitrary - which is what the hard-edged dark patches are.
        ///     <para>
        ///     The 0.08 default is what lets that happen, and the repo already had it written down:
        ///     <c>biome-coverage-handoff.md</c> - "falls to a soft blend of every biome &gt;= 0.08 weight
        ///     - averaging biome identity away."
        ///     </para>
        /// </remarks>
        private float _biomeBlendMinWeight = 0.08f;
        private float StrongDominantBiomeThreshold => BiomeDominantThreshold;
        private static bool TryGetStrongDominantStableId(
            BiomeField biomes,
            int cell,
            float dominantThreshold,
            out string stableId)
        {
            stableId = null;
            if (biomes?.DominantBiomeIndex == null || biomes.BiomeCount <= 0)
                return false;
            var maxIndex = biomes.DominantBiomeIndex[cell];
            if (maxIndex < 0 || maxIndex >= biomes.BiomeCount)
                return false;
            var max = biomes.Weights[biomes.WeightIndex(cell, maxIndex)];
            if (max < dominantThreshold)
                return false;
            stableId = maxIndex < biomes.BiomeStableIds.Length
                ? biomes.BiomeStableIds[maxIndex]
                : null;
            return !string.IsNullOrEmpty(stableId);
        }
        private void ApplyBlendedBiomeSurfaces(in BiomeBlendPaintArgs args)
        {
            if (args.Biomes == null || args.NaturalRecords == null || args.Landforms == null)
                return;
            if (TryApplyFastOrStrongDominant(in args))
                return;
            ApplySoftBiomeBlendLoop(in args);
        }
        private bool TryApplyFastOrStrongDominant(in BiomeBlendPaintArgs args)
        {
            if (!TryResolveDominantStableId(in args, out var dominantStableId))
                return false;
            if (TryApplyFeatheredBorder(in args, dominantStableId))
                return true;
            ApplyBiomeRecordWithElevation(BuildRecordElevationArgs(in args, dominantStableId, 1f));
            return true;
        }

        /// <summary>
        /// Resolves the one-hot dominant stable id exactly as the hard-cut path did: the fast sampler
        /// first, then the authored strong-dominant threshold. Returns false when neither applies, in
        /// which case the caller falls through to the soft multi-biome blend loop.
        /// </summary>
        private bool TryResolveDominantStableId(
            in BiomeBlendPaintArgs args,
            out string dominantStableId)
        {
            dominantStableId = null;
            if (UseFastPaintSampling &&
                args.Biomes.TryGetDominantStableId(args.Cell, out var fastDominant) &&
                !string.IsNullOrEmpty(fastDominant))
            {
                dominantStableId = fastDominant;
                return true;
            }

            return TryGetStrongDominantStableId(
                args.Biomes, args.Cell, StrongDominantBiomeThreshold, out dominantStableId);
        }

        /// <summary>
        /// Feathers an allocated region seam. Inside <see cref="BiomeBorderFeatherCells"/> cells of a
        /// foreign biome the cell paints BOTH authored records, the dominant with weight
        /// <c>w = 0.5 + 0.5 * distance / (feather + 1)</c> and the nearest foreign biome with
        /// <c>1 - w</c>, so the seam becomes a gradient of the two ground stacks instead of a cut.
        /// Returns false for interior cells so the fast path stays untouched.
        /// </summary>
        private bool TryApplyFeatheredBorder(in BiomeBlendPaintArgs args, string dominantStableId)
        {
            var feather = BiomeBorderFeatherCells;
            if (feather <= 0 || args.Biomes == null)
                return false;
            var borderDistance = args.Biomes.BiomeBorderDistance;
            var borderNeighbor = args.Biomes.BiomeBorderNeighbor;
            var cell = args.Cell;
            if (borderDistance == null || borderNeighbor == null ||
                cell < 0 || cell >= borderDistance.Length || cell >= borderNeighbor.Length)
                return false;
            if (borderDistance[cell] > feather)
                return false;
            var neighbourIndex = borderNeighbor[cell];
            if (neighbourIndex < 0 || neighbourIndex >= args.Biomes.BiomeStableIds.Length)
                return false;
            var neighbourId = args.Biomes.BiomeStableIds[neighbourIndex];
            if (string.IsNullOrEmpty(neighbourId) || neighbourId == dominantStableId)
                return false;

            var weight = 0.5f + 0.5f * borderDistance[cell] / (feather + 1f);
            ApplyBiomeRecordWithElevation(BuildRecordElevationArgs(in args, dominantStableId, weight));
            ApplyBiomeRecordWithElevation(BuildRecordElevationArgs(in args, neighbourId, 1f - weight));
            return true;
        }
        private void ApplySoftBiomeBlendLoop(in BiomeBlendPaintArgs args)
        {
            for (var i = 0; i < args.NaturalRecords.Count; i++)
            {
                var record = args.NaturalRecords[i];
                if (record == null)
                    continue;
                var biomeIndex = _naturalRecordBiomeIndices != null && i < _naturalRecordBiomeIndices.Length
                    ? _naturalRecordBiomeIndices[i]
                    : -1;
                if (biomeIndex < 0)
                    continue;
                var weight = args.Coords.SampleWeight(args.Biomes, biomeIndex);
                if (weight < _biomeBlendMinWeight)
                    continue;
                ApplyBiomeRecordWithElevation(BuildRecordElevationArgs(in args, record.StableId, weight));
            }
        }
        private static BiomeRecordElevationArgs BuildRecordElevationArgs(
            in BiomeBlendPaintArgs args,
            string stableId,
            float weight) =>
            new()
            {
                Target = args.Target,
                NaturalRecords = args.NaturalRecords,
                StableId = stableId,
                ElevAbove = args.ElevAbove,
                Slope = args.Slope,
                Weight = weight,
                InteriorMask = args.InteriorMask,
                WorldX = args.WorldX,
                WorldZ = args.WorldZ,
                Biomes = args.Biomes,
                Cell = args.Cell,
                NearOceanCoast = args.NearOceanCoast
            };

        /// <summary>
        ///     Resolves the record that actually paints this cell, turning the shore into a beach REGION.
        /// </summary>
        /// <remarks>
        ///     THE SHORE'S OWN STACK IS THE SAND YOU SEE. Its authored weights are Sand 0.6 / WetSand 0.2 /
        ///     BlackSand 0.1 / Dirt 0.1, and they are applied to every Shore cell the classifier produces, so
        ///     the coast is sanded by a HEIGHT rule (low ground near water) rather than by a regional one - the
        ///     coastal blend's own sand is a smaller addition on top, which is why gating only the blend left
        ///     the coastline unchanged. Where this stretch carries no beach, the cell paints the biome BEHIND
        ///     the shore instead - the same host the sand resolution already borrows from - so rock and grass
        ///     run down to the waterline and only some stretches of coast read as beach.
        /// </remarks>
        private string ResolveBeachlessShoreId(in BiomeRecordElevationArgs args) =>
            ResolveBeachlessShoreId(
                args.Biomes, args.Cell, args.StableId, args.WorldX, args.WorldZ, args.NearOceanCoast);

        /// <summary>
        ///     The beach-region decision, in a form both the blended-biome path and the sparse-fill path can
        ///     use. They are the two ways a Shore cell gets painted, and gating only the first left the sand
        ///     in place: measured 26.41% -> 25.63% of the coastline when the sparse path still ignored it.
        /// </summary>
        private string ResolveBeachlessShoreId(
            BiomeField biomes,
            int cell,
            string stableId,
            float worldX,
            float worldZ,
            bool nearOceanCoast)
        {
            if (biomes == null)
                return stableId;
            // OCEAN COUNTS AS A COASTAL SAND BIOME HERE, and leaving it out is what put sand on inland low
            // ground. The soft blend applies EVERY record holding at least 0.08 weight, and Ocean's authored
            // elevation curve is LowBelow(0.2) - so on low interior ground Ocean still qualified and painted
            // its own stack, which is Sand 0.7. Measured: 416,375 inland cells dominated by beach sand, and
            // not one by the dry biome's own DesertSand or SandCracks.
            if (stableId != WorldBiomeIds.Shore && stableId != WorldBiomeIds.Ocean)
                return stableId;
            if (!nearOceanCoast)
                return ResolveInlandHostId(biomes, cell, stableId);
            if (SampleBeachPresence(worldX, worldZ) >= _beachPresenceBareBelow)
                return stableId;
            return ResolveInlandHostId(biomes, cell, stableId);
        }

        /// <summary>
        ///     The biome that should paint a cell instead of a coastal sand stack: the classifier's recorded
        ///     shore host when there is one, otherwise whatever biome actually dominates the cell. The second
        ///     fallback matters because an inland cell carrying stray Ocean weight has no shore host at all,
        ///     so falling back to the original id would leave the sand exactly where it was.
        /// </summary>
        private static string ResolveInlandHostId(BiomeField biomes, int cell, string fallback)
        {
            if (biomes.TryGetShoreHostStableId(cell, out var hostId) && !string.IsNullOrEmpty(hostId))
                return hostId;
            var dominant = biomes.DominantBiomeIndex;
            var ids = biomes.BiomeStableIds;
            if (dominant == null || ids == null || cell < 0 || cell >= dominant.Length)
                return fallback;
            var index = dominant[cell];
            if (index < 0 || index >= ids.Length)
                return fallback;
            var id = ids[index];
            return string.IsNullOrEmpty(id) || id == fallback ? fallback : id;
        }
        /// <summary>
        ///     Feathers the beach-presence decision across a band around the threshold.
        /// </summary>
        /// <remarks>
        ///     WHY. <see cref="ResolveBeachlessShoreId"/> tests <c>presence &gt;= _beachPresenceBareBelow</c> and
        ///     swaps an ENTIRE biome stack on the result - the coastal sand family against the inland host.
        ///     A hard test on a continuous noise field draws that swap along a contour, and a contour between
        ///     two whole surfaces is a visible edge. This is the same shape of defect as the splat weight
        ///     curve (which made a smooth alpha render as hard regions, and whose removal was this lane's only
        ///     large win): a binary decision applied to a graded field.
        ///     <para>
        ///     This does NOT move the threshold, so the design is untouched - a beach still only exists where
        ///     presence is high. It only stops the boundary being a step: inside the band both stacks are laid
        ///     down with complementary weights, which is the same construction
        ///     <c>TryApplyFeatheredBorder</c> already uses for biome seams.
        ///     </para>
        ///     <para>
        ///     ⚠️ <c>Mathf.SmoothStep(from, to, t)</c> interpolates BETWEEN from and to - it is NOT a
        ///     smoothstep of t. Using it here would return a value in [lo, hi] instead of [0, 1]. The
        ///     smoothstep is therefore applied explicitly to the normalised position.
        ///     </para>
        /// </remarks>
        private bool TryResolveBeachFeather(
            in BiomeRecordElevationArgs args,
            string effectiveId,
            out string hostId,
            out float coastalShare)
        {
            hostId = null;
            coastalShare = 1f;
            var band = _beachPresenceFeatherBand;
            if (band <= 0.0001f)
                return false;
            if (effectiveId != WorldBiomeIds.Shore && effectiveId != WorldBiomeIds.Ocean)
                return false;
            if (!args.NearOceanCoast)
                return false;

            var presence = SampleBeachPresence(args.WorldX, args.WorldZ);
            var lo = _beachPresenceBareBelow - band;
            var hi = _beachPresenceBareBelow + band;
            var k = Mathf.Clamp01(Mathf.InverseLerp(lo, hi, presence));
            coastalShare = k * k * (3f - 2f * k);
            if (coastalShare >= 0.999f)
                return false;

            hostId = ResolveInlandHostId(args.Biomes, args.Cell, effectiveId);
            return !string.IsNullOrEmpty(hostId) && hostId != effectiveId;
        }

        private void ApplyBiomeRecordWithElevation(in BiomeRecordElevationArgs args)
        {
            // Resolved ONCE: everything below keys off the record that actually paints, not the one the
            // classifier named, or a beachless shore would be scaled and underpainted as if it were Shore.
            var effectiveId = ResolveBeachlessShoreId(in args);
            var record = FindBiomeRecord(args.NaturalRecords, effectiveId);
            if (record == null || args.Weight <= 0f)
                return;
            var scale = ComputeBiomeSurfaceScale(
                effectiveId, args.ElevAbove, args.Slope, args.InteriorMask) * args.Weight;
            if (scale <= 0.01f)
                return;

            // Feather the beach-presence stack swap BEFORE anything else paints. Both stacks go down with
            // complementary shares, so the sand-to-host transition is a gradient across the band instead of
            // a step along a contour. Nothing else about the decision changes.
            if (TryResolveBeachFeather(in args, effectiveId, out var featherHostId, out var coastalShare))
            {
                var host = FindBiomeRecord(args.NaturalRecords, featherHostId);
                if (host != null)
                {
                    var hostScale = ComputeBiomeSurfaceScale(
                        featherHostId, args.ElevAbove, args.Slope, args.InteriorMask) * args.Weight;
                    var target0 = args.Target;
                    ApplyExplicitSurfaceWeights(
                        target0.Map, target0.Z, target0.X, target0.Layers, host,
                        hostScale * (1f - coastalShare));
                    ApplyExplicitSurfaceWeights(
                        target0.Map, target0.Z, target0.X, target0.Layers, record,
                        scale * coastalShare);
                    return;
                }
            }

            var paintMin = InteriorMountainPaintMinMask;
            var interiorGate = Mathf.SmoothStep(paintMin, 0.92f, args.InteriorMask);
            var target = args.Target;
            // Forest underpaint only on coastal foothills — interior tiers own cliff layers.
            if (effectiveId == WorldBiomeIds.Mountains && scale < 0.92f && interiorGate < 0.25f)
            {
                var forest = FindBiomeRecord(args.NaturalRecords, WorldBiomeIds.Forest);
                if (forest != null)
                {
                    ApplyExplicitSurfaceWeights(
                        target.Map, target.Z, target.X, target.Layers,
                        forest, args.Weight * (1f - scale * 0.85f));
                }
            }
            ApplyExplicitSurfaceWeights(target.Map, target.Z, target.X, target.Layers, record, scale);
        }
        private float ComputeBiomeSurfaceScale(
            string stableId,
            float elevAbove,
            float slope,
            float interiorMask)
        {
            if (stableId == WorldBiomeIds.Mountains)
            {
                var slopeFactor = Mathf.InverseLerp(8f, 28f, slope);
                var elevFactor = elevAbove <= _rockMinElevationMeters
                    ? 0f
                    : Mathf.InverseLerp(_rockMinElevationMeters - 50f, _rockFullElevationMeters, elevAbove);
                var scale = Mathf.Clamp01(Mathf.Max(slopeFactor * 0.7f, elevFactor));
                var paintMin = InteriorMountainPaintMinMask;
                var interiorGate = Mathf.SmoothStep(paintMin, 0.92f, interiorMask);
                return scale * (1f - interiorGate * 0.85f);
            }
            return 1f;
        }
    }
}

