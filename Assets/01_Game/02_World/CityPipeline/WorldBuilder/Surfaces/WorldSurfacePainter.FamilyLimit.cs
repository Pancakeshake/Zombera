using System;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Caps how many members of ONE <see cref="SurfaceLayerFamily"/> may hold weight at a single texel.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. The paint census measured the typical texel holding FIVE natural layers above
    ///     0.05 weight, FOUR of them from the same family - and that is the mode of the distribution, not an
    ///     outlier. It follows from the data: the authored biome stacks overlap heavily (GrassGreen is in
    ///     four biomes, MeadowGrass in three) and the soft blend loop applies every record above
    ///     <c>BiomeBlendMinWeight</c>, so a Plains/Hills texel accumulates up to seven grasses.
    ///     <para>
    ///     Four grasses at comparable partial weight is unblendable whichever mode is chosen. A linear blend
    ///     mixes all four, and their pale speckled albedos average into the measured 1.848% sparkle that
    ///     forced HeightBlended; height blending instead picks ONE winner per texel, and because the winner
    ///     is decided by the textures' own albedo height it flips with texture noise rather than geography.
    ///     That is the hard, mottled boundary the eye sees, and it is produced downstream of an alphamap
    ///     that is perfectly smooth - the transition probe found zero hard cuts and an 11% maximum step.
    ///     </para>
    ///     <para>
    ///     ⚠️ MEASURED NEGATIVE — DO NOT ENABLE THIS THINKING IT FIXES THE BLENDING. capping at 1 was built,
    ///     baked into a full 144-tile rebuild and measured: edge hardness got dramatically WORSE, not better.
    ///     </para>
    ///     <list type="table">
    ///     <item><description>meanAbsLumaDelta 3.450 -> 4.446 (+28.9%)</description></item>
    ///     <item><description>hard adjacent pairs (>=25 luma) 0.168% -> 0.602% (+258%)</description></item>
    ///     <item><description>severe pairs (>=40 luma) 0.020% -> 0.040% (+106%)</description></item>
    ///     <item><description>94.9% of the frame changed, so this was a real global change, not noise</description></item>
    ///     </list>
    ///     <para>
    ///     WHY IT BACKFIRED, and what that teaches. Dropping the lower-weighted same-family members and
    ///     renormalizing leaves the survivor holding MORE of the texel, so the splat moves TOWARD one-hot
    ///     (the census confirmed it: the most-common partial-layer count fell from 5 to 2). A one-hot splat
    ///     has no ramp to blend along, so every biome crossover becomes a step between two whole layers.
    ///     </para>
    ///     <para>
    ///     The multi-layer mush was therefore the SYMPTOM of a smooth weight ramp, not the cause of the hard
    ///     boundary. The cause is downstream: height blending collapses that smooth ramp into a per-texel
    ///     winner, and the winner flips with texture noise rather than geography. Fixing the blend means
    ///     changing how that ramp is RENDERED (blend mode, per-texture interpolation contrast), not thinning
    ///     the ramp out. See <c>docs/terrain-blend-log.md</c> P4.
    ///     </para>
    ///     <para>
    ///     Kept as a diagnostic instrument: it is a predictable dial between mush and hardness, so it can be
    ///     used to test claims about that trade-off. It must stay at 0 in shipping profiles.
    ///     </para>
    /// </remarks>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>Largest cap the insertion sort below can hold per family.</summary>
        public const int MaxFamilyLayerCap = 3;

        /// <summary>Family per alphamap layer, built from the palette; Unknown where unmapped.</summary>
        private SurfaceLayerFamily[] _layerFamilyByIndex;

        /// <summary>
        ///     Builds the layer to family table. Called with the same palette that fills
        ///     <c>_layerIndexBySemantic</c>, so the two can never drift.
        /// </summary>
        private void EnsureLayerFamilyTable(
            System.Collections.Generic.IReadOnlyList<WorldSurfaceLayerMapping> mappings)
        {
            var required = WorldSurfacePalette.MaxLayerIndex + 1;
            if (_layerFamilyByIndex == null || _layerFamilyByIndex.Length < required)
                _layerFamilyByIndex = new SurfaceLayerFamily[required];
            else
                Array.Clear(_layerFamilyByIndex, 0, _layerFamilyByIndex.Length);

            if (mappings == null)
                return;

            for (var i = 0; i < mappings.Count; i++)
            {
                var mapping = mappings[i];
                if (mapping == null || mapping.LayerIndex < 0 || mapping.LayerIndex >= _layerFamilyByIndex.Length)
                    continue;
                _layerFamilyByIndex[mapping.LayerIndex] =
                    mapping.IsInfrastructure
                        ? SurfaceLayerFamily.Infrastructure
                        : SurfaceLayerFamilies.Of(mapping.SemanticName);
            }
        }

        /// <summary>Family of a layer, or Unknown when there is no table or no mapping.</summary>
        private SurfaceLayerFamily FamilyOfLayer(int layer)
        {
            var table = _layerFamilyByIndex;
            if (table == null || layer < 0 || layer >= table.Length)
                return SurfaceLayerFamily.Unknown;
            return table[layer];
        }

        /// <summary>
        ///     Keeps only the heaviest <c>cap</c> members of each family and zeroes the rest. Must run BEFORE
        ///     <see cref="NormalizeNatural"/>, because zeroing lowers the texel's total and the weights have
        ///     to be renormalized or the splatmap is handed to MicroSplat under-weighted.
        /// </summary>
        private void LimitSameFamilyLayers(float[,,] map, int z, int x, int layers)
        {
            var requested = _sameFamilyLayerCap;
            if (requested <= 0 || _layerFamilyByIndex == null || layers <= 0)
                return;

            var cap = Mathf.Clamp(requested, 1, MaxFamilyLayerCap);
            var slots = SurfaceLayerFamilies.Count * MaxFamilyLayerCap;

            // stackalloc: allocation-free and thread-safe by construction, which matters because this runs
            // on the parallel paint workers.
            Span<int> keptLayer = stackalloc int[slots];
            Span<float> keptWeight = stackalloc float[slots];
            for (var i = 0; i < slots; i++)
            {
                keptLayer[i] = -1;
                keptWeight[i] = -1f;
            }

            KeepFamilyTops(map, z, x, layers, cap, keptLayer, keptWeight);
            ZeroUnkeptFamilyLayers(map, z, x, layers, cap, keptLayer);
        }

        /// <summary>One pass over the natural layers, keeping each family's heaviest <c>cap</c> in sorted slots.</summary>
        private void KeepFamilyTops(
            float[,,] map, int z, int x, int layers, int cap, Span<int> keptLayer, Span<float> keptWeight)
        {
            var coreMax = Mathf.Min(layers, CoreNaturalLayerCount);
            for (var l = 0; l < coreMax; l++)
                KeepFamilyTop(map[z, x, l], l, cap, keptLayer, keptWeight);

            var extMin = WorldSurfacePalette.ExtendedNaturalMinIndex;
            var extMax = Mathf.Min(layers - 1, WorldSurfacePalette.ExtendedNaturalMaxIndex);
            for (var l = extMin; l <= extMax; l++)
                KeepFamilyTop(map[z, x, l], l, cap, keptLayer, keptWeight);
        }

        private void KeepFamilyTop(float weight, int layer, int cap, Span<int> keptLayer, Span<float> keptWeight)
        {
            if (weight <= 0f)
                return;
            var family = FamilyOfLayer(layer);
            if (family == SurfaceLayerFamily.Unknown)
                return;

            var slot = (int)family * MaxFamilyLayerCap;
            for (var s = 0; s < cap; s++)
            {
                if (weight <= keptWeight[slot + s])
                    continue;
                for (var t = cap - 1; t > s; t--)
                {
                    keptWeight[slot + t] = keptWeight[slot + t - 1];
                    keptLayer[slot + t] = keptLayer[slot + t - 1];
                }

                keptWeight[slot + s] = weight;
                keptLayer[slot + s] = layer;
                return;
            }
        }

        /// <summary>Second pass: anything the family kept nothing of is dropped.</summary>
        private void ZeroUnkeptFamilyLayers(
            float[,,] map, int z, int x, int layers, int cap, Span<int> keptLayer)
        {
            var coreMax = Mathf.Min(layers, CoreNaturalLayerCount);
            for (var l = 0; l < coreMax; l++)
                ZeroIfUnkept(map, z, x, l, cap, keptLayer);

            var extMin = WorldSurfacePalette.ExtendedNaturalMinIndex;
            var extMax = Mathf.Min(layers - 1, WorldSurfacePalette.ExtendedNaturalMaxIndex);
            for (var l = extMin; l <= extMax; l++)
                ZeroIfUnkept(map, z, x, l, cap, keptLayer);
        }

        private void ZeroIfUnkept(float[,,] map, int z, int x, int layer, int cap, Span<int> keptLayer)
        {
            if (map[z, x, layer] <= 0f)
                return;
            var family = FamilyOfLayer(layer);
            if (family == SurfaceLayerFamily.Unknown)
                return;

            var slot = (int)family * MaxFamilyLayerCap;
            for (var s = 0; s < cap; s++)
            {
                if (keptLayer[slot + s] == layer)
                    return;
            }

            map[z, x, layer] = 0f;
        }

        // ---------------------------------------------------------------- global per-texel layer cap

        /// <summary>Largest number of layers the global cap can keep per texel. Fixed, so the stack buffers below are.</summary>
        public const int MaxLayersPerTexelCap = 12;

        /// <summary>
        ///     Keeps only the heaviest <c>maxLayers</c> natural layers at a texel, regardless of family, and
        ///     zeroes the rest. Must run BEFORE <see cref="NormalizeNatural" /> for the same reason the family
        ///     cap must: zeroing lowers the texel total.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS NOT THE SAME EXPERIMENT AS THE FAMILY CAP, which was measured NEGATIVE (+258% hard
        ///     edges) and must stay off. That cap kept each family's top members and dropped the rest, which at
        ///     cap=1 drove every texel to a single winner - a one-hot splat with no ramp left to blend along.
        ///     <para>
        ///     This is a GLOBAL cap and the failure mode is different in kind. Sampling the live world at the
        ///     reported camera position found ELEVEN layers in one texel: 23=0.196, 29=0.216, 0=0.149, 6=0.145,
        ///     26=0.098, 12=0.051, 31=0.051, 28=0.027, 9=0.024, 5=0.020, 7=0.020. The top two differ by 0.02 -
        ///     a coin toss - and the bottom five together hold 0.142, which is less than the second layer alone.
        ///     At a cap of 4 the top four hold 0.706 against a total of 0.940, so the ramp between the real
        ///     contenders survives and only the sub-0.05 speckle is removed.
        ///     </para>
        ///     <para>
        ///     The threshold question this exists to answer: the weak layers contribute almost no weight but do
        ///     make the albedo a wider average, and eleven albedos averaged is grey mush. If the mush is caused
        ///     by that breadth rather than by the top-two near-tie, culling the tail fixes it; if the near-tie is
        ///     the cause, it will not, and that is worth knowing either way.
        ///     </para>
        /// </remarks>
        private void LimitLayersPerTexel(float[,,] map, int z, int x, int layers)
        {
            var requested = _maxLayersPerTexel;
            if (requested <= 0 || layers <= 1)
                return;

            var cap = Mathf.Clamp(requested, 1, MaxLayersPerTexelCap);
            if (layers <= cap)
                return;

            // Descending insertion into a fixed buffer: allocation-free and thread-safe by construction, which
            // matters because this runs on the parallel paint workers. Same pattern as the family cap above.
            Span<int> topLayer = stackalloc int[MaxLayersPerTexelCap];
            Span<float> topWeight = stackalloc float[MaxLayersPerTexelCap];
            for (var i = 0; i < cap; i++)
            {
                topLayer[i] = -1;
                topWeight[i] = -1f;
            }

            var coreMax = Mathf.Min(layers, CoreNaturalLayerCount);
            for (var l = 0; l < coreMax; l++)
                KeepGlobalTop(map[z, x, l], l, cap, topLayer, topWeight);

            var extMin = WorldSurfacePalette.ExtendedNaturalMinIndex;
            var extMax = Mathf.Min(layers - 1, WorldSurfacePalette.ExtendedNaturalMaxIndex);
            for (var l = extMin; l <= extMax; l++)
                KeepGlobalTop(map[z, x, l], l, cap, topLayer, topWeight);

            for (var l = 0; l < coreMax; l++)
                ZeroIfNotGlobalTop(map, z, x, l, cap, topLayer);

            for (var l = extMin; l <= extMax; l++)
                ZeroIfNotGlobalTop(map, z, x, l, cap, topLayer);
        }

        private static void KeepGlobalTop(
            float weight, int layer, int cap, Span<int> topLayer, Span<float> topWeight)
        {
            if (weight <= 0f)
                return;

            for (var s = 0; s < cap; s++)
            {
                if (weight <= topWeight[s])
                    continue;

                for (var t = cap - 1; t > s; t--)
                {
                    topWeight[t] = topWeight[t - 1];
                    topLayer[t] = topLayer[t - 1];
                }

                topWeight[s] = weight;
                topLayer[s] = layer;
                return;
            }
        }

        private static void ZeroIfNotGlobalTop(
            float[,,] map, int z, int x, int layer, int cap, Span<int> topLayer)
        {
            if (map[z, x, layer] <= 0f)
                return;

            for (var s = 0; s < cap; s++)
            {
                if (topLayer[s] == layer)
                    return;
            }

            map[z, x, layer] = 0f;
        }
    }
}
