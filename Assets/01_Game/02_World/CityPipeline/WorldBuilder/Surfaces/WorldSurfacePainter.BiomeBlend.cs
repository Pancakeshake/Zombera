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
        /// <summary>
        ///     Resolves the one-hot dominant when its weight genuinely clears the threshold, measuring that
        ///     weight with the SAME bilinear sample the soft loop uses.
        /// </summary>
        /// <remarks>
        ///     WHY THE BILINEAR SAMPLE, AND WHY THIS WAS THE SEAM. This test used to read
        ///     <c>Weights[WeightIndex(cell, maxIndex)]</c> - the RAW per-cell value, a discrete 0/1 lookup -
        ///     while <see cref="ApplySoftBiomeBlendLoop"/> read <c>Coords.SampleWeight</c>, a bilinear sample.
        ///     The two regimes were therefore chosen from DIFFERENT data, and that choice is what selects
        ///     between "one record at full weight" and "a blend of several" - i.e. between sand and grass.
        ///     <para>
        ///     Measured at the Terrain_0_6 -> Terrain_1_6 seam: the two boundary texels are 1.95 m apart on a
        ///     16 m field, so they lie between the SAME two field cells and resolve the SAME
        ///     <c>DominantBiomeIndex</c> - but at bilinear lerp 0.378 and 0.622. That 25% shift moved one
        ///     texel's max across 0.88 and flipped the regime, painting a sand stack on one side and grass on
        ///     the other: 0.678 of a layer in one texel, in 94 of 512 rows, in three runs.
        ///     </para>
        ///     <para>
        ///     Testing the continuous sample means the threshold can only be crossed by the same value that
        ///     drives the blend, so the regimes hand over smoothly instead of jumping.
        ///     </para>
        /// </remarks>
        private static bool TryGetStrongDominantStableId(
            BiomeField biomes,
            int cell,
            in BiomeBilinearCoords coords,
            float dominantThreshold,
            out string stableId)
        {
            stableId = null;
            if (biomes?.DominantBiomeIndex == null || biomes.BiomeCount <= 0)
                return false;
            var maxIndex = biomes.DominantBiomeIndex[cell];
            if (maxIndex < 0 || maxIndex >= biomes.BiomeCount)
                return false;
            var max = coords.SampleWeight(biomes, maxIndex);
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
            // Branch census kept: it is what showed the soft blend runs on only 1.5% of texels, which rules the
            // regime threshold OUT as the cause of the seam. Two attempts to smooth this seam were inert and
            // both times the reason had to be guessed - this number is why the third guess was not made.
            RecordBiomeRegime(0);
            if (TryApplyFastOrStrongDominant(in args))
                return;
            RecordBiomeRegime(1);
            ApplySoftBiomeBlendLoop(in args);
        }

        /// <summary>0 = dominant path attempted, 1 = fell through and blended, 2 = dominant REJECTED on the threshold.</summary>
        public const int BiomeRegimeSlots = 3;

        private static readonly long[] BiomeRegimeCounts = new long[BiomeRegimeSlots];

        private static void RecordBiomeRegime(int slot)
        {
            if (slot < 0 || slot >= BiomeRegimeSlots)
                return;
            System.Threading.Interlocked.Increment(ref BiomeRegimeCounts[slot]);
        }

        public static void ResetBiomeRegimeCounts() => System.Array.Clear(BiomeRegimeCounts, 0, BiomeRegimeSlots);

        public static string DescribeBiomeRegimeCounts() =>
            "biome-regime dominantPathTexels=" + System.Threading.Interlocked.Read(ref BiomeRegimeCounts[0]) +
            " softBlendTexels=" + System.Threading.Interlocked.Read(ref BiomeRegimeCounts[1]);

        private bool TryApplyFastOrStrongDominant(in BiomeBlendPaintArgs args)
        {
            if (!TryResolveDominantStableId(in args, out var dominantStableId, out var dominantSampleWeight))
            {
                RecordBiomeRegime(2);
                return false;
            }
            if (TryApplyFeatheredBorder(in args, dominantStableId, dominantSampleWeight))
                return true;
            // REVERTED: applying this record at the SAMPLED field weight instead of a hard 1f was tried and moved
            // the measured seam the WRONG way (94 -> 96 rows over the 0.25 step bar). Restored to 1f. Before
            // re-applying anything here, read the branch census: the dominant path covers 98.5% of texels
            // (6,867,723 of 6,975,851), so a change at this line is a MAP-WIDE change to the ground, not a seam
            // fix, and it will be judged on how it alters every biome boundary in the world.
            ApplyBiomeRecordWithElevation(
                BuildRecordElevationArgs(in args, dominantStableId, 1f, dominantSampleWeight));
            return true;
        }

        /// <summary>
        /// Resolves the one-hot dominant stable id exactly as the hard-cut path did: the fast sampler
        /// first, then the authored strong-dominant threshold. Returns false when neither applies, in
        /// which case the caller falls through to the soft multi-biome blend loop.
        /// </summary>
        /// <remarks>
        ///     <paramref name="dominantSampleWeight"/> is the BILINEAR-sampled weight the resolution was made
        ///     from, and it is reported rather than recomputed so the boundary ledger records the same number the
        ///     regime decision used. On the fast path the sampler is a discrete per-cell lookup, so the weight is
        ///     reported as 1f - the value that path effectively assumed.
        /// </remarks>
        private bool TryResolveDominantStableId(
            in BiomeBlendPaintArgs args,
            out string dominantStableId,
            out float dominantSampleWeight)
        {
            dominantStableId = null;
            dominantSampleWeight = 0f;
            if (UseFastPaintSampling &&
                args.Biomes.TryGetDominantStableId(args.Cell, out var fastDominant) &&
                !string.IsNullOrEmpty(fastDominant))
            {
                dominantStableId = fastDominant;
                dominantSampleWeight = 1f;
                return true;
            }

            if (!TryGetStrongDominantStableId(
                    args.Biomes, args.Cell, args.Coords, StrongDominantBiomeThreshold, out dominantStableId))
                return false;

            var maxIndex = args.Biomes.DominantBiomeIndex[args.Cell];
            dominantSampleWeight = args.Coords.SampleWeight(args.Biomes, maxIndex);
            return true;
        }

        /// <summary>
        /// Feathers an allocated region seam. Inside <see cref="BiomeBorderFeatherCells"/> cells of a
        /// foreign biome the cell paints BOTH authored records, the dominant with weight
        /// <c>w = 0.5 + 0.5 * distance / (feather + 1)</c> and the nearest foreign biome with
        /// <c>1 - w</c>, so the seam becomes a gradient of the two ground stacks instead of a cut.
        /// Returns false for interior cells so the fast path stays untouched.
        /// </summary>
        private bool TryApplyFeatheredBorder(
            in BiomeBlendPaintArgs args, string dominantStableId, float dominantSampleWeight)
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
            // Tagged: this feather writes the dominant AND a neighbour in complementary shares, and both go
            // through the same accumulation, so without the tags a feathered texel is indistinguishable from a
            // plain one in the census. `borderDistance[cell]` is printed because it is the discrete field value
            // that decides whether the feather engages at all - and it is per-CELL, so two tiles sampling the
            // same world position can in principle disagree about it.
            //
            // MEASURED: this branch does NOT run at the X=1000 seam. Added specifically to test it, and no
            // `borderDominant:` tag ever appeared in the census - the reason being that this path is only
            // reached when the dominant is resolved, and BiomeBorderDistance/BiomeBorderNeighbor are populated
            // on just 7.5% of cells (1294 of 17341 sampled), reading INTERIOR/255 everywhere at the reported
            // camera. So a feather keyed off those arrays has no band to work with there.
            ApplyBiomeRecordWithElevation(
                BuildRecordElevationArgs(in args, "borderDominant:" + dominantStableId + ":bd" + borderDistance[cell],
                    weight, dominantSampleWeight));
            ApplyBiomeRecordWithElevation(
                BuildRecordElevationArgs(in args, "borderNeighbour:" + neighbourId + ":bd" + borderDistance[cell],
                    1f - weight, dominantSampleWeight));
            return true;
        }
        private void ApplySoftBiomeBlendLoop(in BiomeBlendPaintArgs args)
        {
            // NOTE: an attempt to feather this loop toward the biome across a border band was MEASURED INERT
            // and reverted. It keyed off BiomeBorderDistance/BiomeBorderNeighbor, and those are only populated
            // on 7.5% of cells (sampled 17341: 1294 bordered). At the reported camera every cell reads
            // borderDist=255 INTERIOR with borderNeighbor=-1 even where the neighbour is a different biome, so
            // there was no band to feather and a full bake came back byte-identical. The seam it was meant to
            // fix turned out to need a different fix entirely - see the coarse-grid note in
            // ApplySoftBlendWeights/WorldSurfacePainter.CellResolutionPaint.cs.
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
                // On the soft path the applied weight IS the sampled weight, so the ledger reports it as both -
                // which is what lets a single ledger row name its regime without a second field.
                ApplyBiomeRecordWithElevation(
                    BuildRecordElevationArgs(in args, record.StableId, weight, weight));
            }
        }

        private static BiomeRecordElevationArgs BuildRecordElevationArgs(
            in BiomeBlendPaintArgs args,
            string stableId,
            float weight,
            float sampleWeight) =>
            new()
            {
                Target = args.Target,
                NaturalRecords = args.NaturalRecords,
                StableId = stableId,
                ElevAbove = args.ElevAbove,
                Slope = args.Slope,
                Weight = weight,
                SampleWeight = sampleWeight,
                Coords = args.Coords,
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

            // Record which record painted this texel, at what scale, and carrying what weight. P21j showed the
            // coarse boundary columns hold the same layer SET at the same total weight with a 0.297 per-layer
            // difference - i.e. weight is being traded between records. This names the record, and separates
            // `ComputeBiomeSurfaceScale` from the incoming weight, which the layer census cannot.
            var column = _currentPaintCellX;
            CaptureRecordApply(column, _currentPaintCellZ, effectiveId, scale, args.Weight);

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
                    // Tagged, because both branches of this feather write the SAME effectiveId's stack in
                    // complementary shares and the census otherwise cannot tell a feathered texel from a plain
                    // one. This is what shows the feather firing on one tile and not its neighbour.
                    CaptureRecordApply(column, _currentPaintCellZ, "featherHost:" + featherHostId,
                        hostScale * (1f - coastalShare), args.Weight);
                    ApplyExplicitSurfaceWeights(
                        target0.Map, target0.Z, target0.X, target0.Layers, host,
                        hostScale * (1f - coastalShare));
                    CaptureRecordApply(column, _currentPaintCellZ,
                        "featherCoast:" + effectiveId, scale * coastalShare, args.Weight);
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
                    // NOT recorded in the boundary ledger: this is a second, implicit record in the same texel and
                    // the question the ledger answers is which record was SELECTED, so tagging this one would make
                    // a single-record texel read as a two-record one.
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

