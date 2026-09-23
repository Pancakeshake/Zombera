#if UNITY_EDITOR
// WorldProbeCatalog.cs
// The named, bounded questions an agent may ask about the live world.
//
// RULE: probes are REGISTERED here, not hand-rolled in script-execute. A probe may only touch the world
// through TerrainGridSampler, whose budget is enforced inside every sample, so no probe can run long
// enough to exceed the MCP client timeout and be re-executed. Adding a question means adding a method
// here with a declared budget - not writing a loop in an MCP call.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string ListProbe = "list";
        public const string TerrainSummaryProbe = "terrain-summary";
        public const string ShorelineProbe = "shoreline";
        public const string CoastProfileProbe = "coast-profile";

        /// <summary>Every probe name plus the sample budget it needs.</summary>
        public static readonly (string Name, int Budget, string Description)[] Probes =
        {
            (ListProbe, 1, "Lists the available probes. No world access."),
            (TerrainSummaryProbe, 60000,
                "Terrain grid: tile count/size/resolution, height range, share below sea level."),
            (ShorelineProbe, 600000,
                "Traces the west shoreline: waviness, grid-lattice dominance, step histogram, beach profile."),
            (CoastProfileProbe, 5000,
                "Coast band sweep: straight vs warped edge distance, blend gate, predicted height and the " +
                "LIVE terrain height side by side. Uses the real landform/barrier seeds."),
            (ShoreBandsProbe, 600000,
                "Shelf and beach width at hundreds of points along the real coast, with spread. Near-constant " +
                "width means the band still hugs the map edge; high spread means it follows the contour."),
            (ShorePaintProbe, 600000,
                "Painted layer histogram bucketed by height relative to sea level and by shoreline shelter. " +
                "Needs a run that reaches PaintNaturalSurfaces."),
            (ShoreEdgesProbe, 900000,
                "Traces the coastline on ALL FOUR edges and reports articulation per side (path length ratio, " +
                "waviness, bay/headland count). The west-only trace cannot see a flat north edge."),
            (LakeSiteProbe, 200000,
                "Recommends a drainable lake site on the LIVE terrain: land above sea level, gentle slope, inland " +
                "and below the carve ceiling, with the bearing to the nearest sea for the river that must drain it."),
            (RiverClipProbe, 500000,
                "Measures the rendered river meshes against the terrain, split by ribbon lane. Edge burial is the " +
                "designed concealed band; CENTRE burial is a clip, where open water has gone under the ground."),
            (RiverCarveProbe, 200000,
                "The river carve's acceptance test: 200 centreline stations measured for minimum depth, and 400 edge " +
                "stations measured for terrain meeting the water rather than clipping through it."),
            (RiverBankProbe, 200000,
                "Cross-sections of the terrain either side of the river spline at the reach's highest and lowest " +
                "surface controls, 200 stations each, so the unevenness the carve has to blend into is a number."),
            (RiverTraceProbe, 200000,
                "Per-station three-way split - what the carve INTENDED, what the coarse field HOLDS, and what the " +
                "terrain BAKED - so a wrong channel can be attributed to the carve, the bake, or the design."),
            (RiverBlendProbe, 200000,
                "What the carve DID to the ground, measured against the pre-carve heights: fill vs cut, how wide, how " +
                "tall, and how steep the flank - the embankment as a number rather than as a render."),
            (LakeEntryProbe, 60000,
                "Cross-sections PERPENDICULAR to the river at its lake end, with attribution: coarse FIELD, the " +
                "overlay's own RESOLVed answer, the BAKED terrain, and the signed distance to the lake outline. " +
                "Answers how wide the mouth is open and whether the rim covers the lake's edge either side."),
            (TerrainSnapshotProbe, 200000,
                "SNAPSHOT the terrain around the river spine, the lake ring and the ocean join, with the geometry, to " +
                "artifacts/probes/terrain-snapshot.csv. Run BEFORE a hand edit, then 'terrain-diff' after it."),
            (TerrainDiffProbe, 200000,
                "Re-reads the LIVE terrain and reports what a HAND EDIT moved, by how much, at what distance from the " +
                "feature line - the shape of the edit, so the rule behind it can be recovered. Do not rebuild first."),
            (PaintBlendProbe, 1300,
                "Measures the SHAPE of painted surface transitions: crossfade width in texels and metres, largest " +
                "single-texel weight step, which layers take over at boundaries, the live painter's mode/coarse-res/" +
                "soften state, and every control texture's real resolution. Distinguishes a hard cut from a ramp - " +
                "the one thing a render cannot tell you."),
            (MicroSplatPerTexProbe, 1,
                "Dumps MicroSplat's PER-TEXTURE settings (interpolation contrast, tint, brightness/contrast/" +
                "saturation, height offset/contrast, noise + anti-tile strengths) straight from the live terrain's " +
                "propData, plus the authoritative layer-to-texture mapping. No world sampling; budget unused."),
            (SurfaceRenderProbe, 1,
                "FIXED-RIG top-down render of the terrain material with luma statistics: sparkle share (>215 luma) " +
                "and edge hardness (adjacent-pixel luma deltas). Writes artifacts/surface/sparkle-<tile>.png. " +
                "The only probe that measures what the SHADER produces, which is where a smooth alpha turns hard.")
        };

        /// <summary>Runs one probe. Never throws; a failure comes back as <see cref="EditorJobResult"/>.</summary>
        public static EditorJobResult Run(string probeName, int sampleBudget)
        {
            try
            {
                return probeName switch
                {
                    ListProbe => EditorJobResult.Success(DescribeProbes()),
                    TerrainSummaryProbe => RunTerrainSummary(sampleBudget),
                    ShorelineProbe => RunShoreline(sampleBudget),
                    CoastProfileProbe => RunCoastProfile(sampleBudget),
                    ShoreBandsProbe => RunShoreBands(sampleBudget),
                    ShorePaintProbe => RunShorePaint(),
                    ShoreEdgesProbe => RunShoreEdges(sampleBudget),
                    LakeSiteProbe => RunLakeSite(sampleBudget),
                    RiverClipProbe => RunRiverClip(sampleBudget),
                    RiverCarveProbe => RunRiverCarve(sampleBudget),
                    RiverBankProbe => RunRiverBank(sampleBudget),
                    RiverTraceProbe => RunRiverTrace(sampleBudget),
                    RiverBlendProbe => RunRiverBlend(sampleBudget),
                    LakeEntryProbe => RunLakeEntry(sampleBudget),
                    TerrainSnapshotProbe => RunTerrainSnapshot(sampleBudget),
                    TerrainDiffProbe => RunTerrainDiff(sampleBudget),
                    PaintBlendProbe => RunPaintBlend(sampleBudget),
                    MicroSplatPerTexProbe => RunMicroSplatPerTex(sampleBudget),
                    SurfaceRenderProbe => RunSurfaceRender(sampleBudget),
                    _ => EditorJobResult.Failure(
                        "Unknown probe '" + probeName + "'. Known: " + KnownNames())
                };
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>Z spacing of the coarse shoreline pass; also the spacing inflections are measured on.</summary>
        private const float CrossingZStepMeters = 25f;

        /// <summary>
        ///     Detrended displacement a shoreline inflection must reach to count as a bay or headland. Without a
        ///     threshold the count measures trace noise rather than shape.
        /// </summary>
        private const float InflectionMinAmplitudeMeters = 40f;

        private static string KnownNames()
        {
            var builder = new StringBuilder();
            for (var i = 0; i < Probes.Length; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(Probes[i].Name);
            }

            return builder.ToString();
        }

        private static string DescribeProbes()
        {
            var builder = new StringBuilder();
            builder.AppendLine("probe | budget | description");
            for (var i = 0; i < Probes.Length; i++)
            {
                var probe = Probes[i];
                builder.AppendLine(probe.Name + " | " + probe.Budget + " | " + probe.Description);
            }

            return builder.ToString();
        }

        // ---------------------------------------------------------------- terrain summary

        private static EditorJobResult RunTerrainSummary(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason,
                    builder.ToString());

            var terrain = Terrain.activeTerrains[0].terrainData;
            builder.AppendLine("heightmapResolution=" + terrain.heightmapResolution +
                               " sizeY=" + terrain.size.y.ToString("F0") +
                               " alphamapLayers=" + terrain.alphamapLayers);

            const int Axis = 110;
            var bounds = sampler.Bounds;
            float min = float.MaxValue, max = float.MinValue;
            var below = 0;
            var counted = 0;
            for (var row = 0; row < Axis && !sampler.Exhausted; row++)
            {
                var z = bounds.min.z + (row + 0.5f) / Axis * bounds.size.z;
                for (var column = 0; column < Axis; column++)
                {
                    var x = bounds.min.x + (column + 0.5f) / Axis * bounds.size.x;
                    if (!sampler.TrySampleHeight(x, z, out var metres))
                        continue;
                    if (metres < min) min = metres;
                    if (metres > max) max = metres;
                    counted++;
                    if (metres < 0f) below++;
                }
            }

            builder.AppendLine("sampled=" + counted + " minY=" + min.ToString("F1") +
                               " maxY=" + max.ToString("F1") +
                               " belowSea=" + (counted > 0 ? (100f * below / counted).ToString("F1") : "n/a") + "%");
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        // ---------------------------------------------------------------- shoreline

        /// <summary>Crossing found by the coarse pass, refined by the fine pass.</summary>
        private struct Crossing
        {
            public float Z;
            public float CoarseX;
            public float FineX;
            public bool Found;
        }

        private static EditorJobResult RunShoreline(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason,
                    builder.ToString());

            var bounds = sampler.Bounds;
            var crossings = new List<Crossing>(600);
            CoarsePass(sampler, bounds, crossings);
            FinePass(sampler, bounds, crossings);

            var found = 0;
            float minX = float.MaxValue, maxX = float.MinValue, sum = 0f;
            var distinct = new HashSet<int>();
            for (var i = 0; i < crossings.Count; i++)
            {
                if (!crossings[i].Found)
                    continue;
                var x = crossings[i].FineX;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                sum += x;
                distinct.Add(Mathf.RoundToInt(x * 4f));
                found++;
            }

            if (found == 0)
                return EditorJobResult.Failure(
                    "no shoreline crossing found on the west edge (searched " +
                    (bounds.min.x + 1200f).ToString("F0") + "m inward); world may be all-ocean or all-land",
                    builder.ToString());

            builder.AppendLine("crossings=" + found + "/" + crossings.Count +
                               " minX=" + minX.ToString("F1") + " maxX=" + maxX.ToString("F1") +
                               " meanX=" + (sum / found).ToString("F1") +
                               " waviness=" + (maxX - minX).ToString("F0") + "m");
            builder.AppendLine("distinctCrossingsAt0.25m=" + distinct.Count +
                               " (a smooth coast gives hundreds; a 16m lattice gives ~" +
                               ((maxX - minX) / 16f).ToString("F0") + ")");
            AppendLattice(builder, crossings);
            AppendStepHistogram(builder, crossings);
            AppendInflections(builder, crossings);
            AppendBeachProfile(builder, sampler, bounds, minX);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>Coarse pass: locate the west shoreline for each row so the fine pass can stay narrow.</summary>
        private static void CoarsePass(TerrainGridSampler sampler, Bounds bounds, List<Crossing> crossings)
        {
            var xFrom = bounds.min.x;
            var xTo = bounds.min.x + 1200f;
            for (var z = bounds.min.z + 500f; z <= bounds.max.z - 500f; z += CrossingZStepMeters)
            {
                if (sampler.Exhausted)
                    return;

                var found = sampler.TryFindCrossing(z, xFrom, xTo, 4f, 0f, out var x, out _);
                crossings.Add(new Crossing { Z = z, CoarseX = x, Found = found });
            }
        }

        /// <summary>Fine pass: re-find each crossing at 0.25 m inside a +/-40 m window.</summary>
        private static void FinePass(TerrainGridSampler sampler, Bounds bounds, List<Crossing> crossings)
        {
            for (var i = 0; i < crossings.Count; i++)
            {
                if (!crossings[i].Found || sampler.Exhausted)
                    continue;

                var entry = crossings[i];
                var from = Mathf.Max(bounds.min.x, entry.CoarseX - 40f);
                var to = entry.CoarseX + 40f;
                if (sampler.TryFindCrossing(entry.Z, from, to, 0.25f, 0f, out var x, out _))
                {
                    entry.FineX = x;
                    crossings[i] = entry;
                }
                else
                {
                    entry.Found = false;
                    crossings[i] = entry;
                }
            }
        }

        /// <summary>
        /// Dominance of each candidate lattice modulus. If the shoreline is quantised to the landform
        /// field grid, one bucket of mod-16 holds most samples and mod-16 beats mod-4/8/32.
        /// </summary>
        private static void AppendLattice(StringBuilder builder, List<Crossing> crossings)
        {
            builder.AppendLine("lattice dominance (max single-bucket share); a smooth coast scores ~1/modulus:");
            var moduli = new[] { 4, 8, 16, 32 };
            for (var m = 0; m < moduli.Length; m++)
                builder.AppendLine("  mod-" + moduli[m] + " = " + Dominance(crossings, moduli[m]).ToString("F1") + "%");
        }

        private static float Dominance(List<Crossing> crossings, int modulus)
        {
            var buckets = new int[modulus];
            var total = 0;
            var origin = Mathf.RoundToInt(crossings.Count > 0 ? crossings[0].FineX : 0f);
            for (var i = 0; i < crossings.Count; i++)
            {
                if (!crossings[i].Found)
                    continue;
                var rel = Mathf.RoundToInt(crossings[i].FineX) - origin;
                var bucket = ((rel % modulus) + modulus) % modulus;
                buckets[bucket]++;
                total++;
            }

            if (total == 0)
                return 0f;

            var best = 0;
            for (var i = 0; i < modulus; i++)
                if (buckets[i] > best)
                    best = buckets[i];

            return 100f * best / total;
        }

        /// <summary>
        ///     Counts bays and headlands directly. A cove IS an inflection of the shoreline, so neither
        ///     waviness (a min-max range, blind to how many times the coast turns) nor the 64 m shelter
        ///     high-pass (local curvature) measures one.
        ///     <para>
        ///     A sign change alone is NOT a bay: an unthresholded count on a noisy trace changes sign every
        ///     few samples and measures noise. Each inflection therefore has to clear
        ///     <see cref="InflectionMinAmplitudeMeters"/> of detrended displacement to count, and the total
        ///     shoreline PATH LENGTH is reported alongside as a measure that needs no threshold at all - a
        ///     more articulated coast is simply longer over the same span.
        ///     </para>
        /// </summary>
        private static void AppendInflections(StringBuilder builder, List<Crossing> crossings)
        {
            AppendPathLength(builder, crossings);
            var windows = new[] { 300f, 1200f };
            for (var w = 0; w < windows.Length; w++)
            {
                var window = windows[w];
                var half = Mathf.Max(1, Mathf.RoundToInt(window * 0.5f / CrossingZStepMeters));
                var signChanges = 0;
                var valid = 0;
                var previous = 0;
                for (var i = 0; i < crossings.Count; i++)
                {
                    if (!crossings[i].Found)
                        continue;

                    var sum = 0f;
                    var count = 0;
                    for (var k = Mathf.Max(0, i - half); k <= Mathf.Min(crossings.Count - 1, i + half); k++)
                    {
                        if (!crossings[k].Found)
                            continue;
                        sum += crossings[k].FineX;
                        count++;
                    }

                    if (count == 0)
                        continue;

                    var residual = crossings[i].FineX - sum / count;
                    if (Mathf.Abs(residual) < InflectionMinAmplitudeMeters)
                    {
                        previous = 0;
                        continue;
                    }

                    var sign = residual > 0f ? 1 : -1;
                    valid++;
                    if (previous != 0 && sign != previous)
                        signChanges++;
                    previous = sign;
                }

                builder.AppendLine(
                    "inflections @" + window.ToString("F0", CultureInfo.InvariantCulture) +
                    "m window, >= " + InflectionMinAmplitudeMeters.ToString("F0", CultureInfo.InvariantCulture) +
                    "m amplitude: " + signChanges + " over " + valid +
                    " samples -> ~" + (signChanges / 2) + " bay/headland pairs");
            }
        }

        /// <summary>
        ///     Total travelled length of the traced shoreline. Threshold-free articulation measure: a coast
        ///     that is moved inward without gaining bays keeps its length, while one that gains coves and
        ///     headlands gets longer.
        /// </summary>
        private static void AppendPathLength(StringBuilder builder, List<Crossing> crossings)
        {
            var length = 0f;
            var previousX = float.NaN;
            for (var i = 0; i < crossings.Count; i++)
            {
                if (!crossings[i].Found)
                {
                    previousX = float.NaN;
                    continue;
                }

                if (!float.IsNaN(previousX))
                {
                    var dx = crossings[i].FineX - previousX;
                    length += Mathf.Sqrt(dx * dx + CrossingZStepMeters * CrossingZStepMeters);
                }

                previousX = crossings[i].FineX;
            }

            builder.AppendLine("shorelinePathLength=" + length.ToString("F0", CultureInfo.InvariantCulture) +
                               "m (straight span would be " +
                               ((crossings.Count - 1) * CrossingZStepMeters)
                               .ToString("F0", CultureInfo.InvariantCulture) + "m)");
        }

        private static void AppendStepHistogram(StringBuilder builder, List<Crossing> crossings)
        {
            var buckets = new Dictionary<int, int>();
            float biggest = 0f, biggestZ = 0f;
            for (var i = 1; i < crossings.Count; i++)
            {
                if (!crossings[i].Found || !crossings[i - 1].Found)
                    continue;
                var delta = Mathf.Abs(crossings[i].FineX - crossings[i - 1].FineX);
                var bucket = Mathf.RoundToInt(delta);
                buckets.TryGetValue(bucket, out var count);
                buckets[bucket] = count + 1;
                if (delta > biggest)
                {
                    biggest = delta;
                    biggestZ = crossings[i].Z;
                }
            }

            builder.AppendLine("largest step=" + biggest.ToString("F2") + "m at z=" + biggestZ.ToString("F0"));
            builder.AppendLine("step histogram (1m buckets, count>=4):");
            var keys = new List<int>(buckets.Keys);
            keys.Sort();
            for (var i = 0; i < keys.Count; i++)
                if (buckets[keys[i]] >= 4)
                    builder.AppendLine("  " + keys[i] + "m -> " + buckets[keys[i]]);
        }

        /// <summary>Beach cross-section at 1 m: a shelf-then-ramp discontinuity shows up as a flat run and a jump.</summary>
        private static void AppendBeachProfile(
            StringBuilder builder, TerrainGridSampler sampler, Bounds bounds, float shoreX)
        {
            builder.AppendLine("beach profile at z=mid, 1m steps (x:height):");
            var z = (bounds.min.z + bounds.max.z) * 0.5f;
            var from = Mathf.Max(bounds.min.x, shoreX - 60f);
            var builder2 = new StringBuilder("  ");
            for (var x = from; x <= shoreX + 80f; x += 1f)
            {
                if (sampler.Exhausted)
                {
                    builder2.Append("[budget exhausted]");
                    break;
                }

                builder2.Append(sampler.TrySampleHeight(x, z, out var metres)
                    ? metres.ToString("F1", CultureInfo.InvariantCulture)
                    : "n/a");
                builder2.Append(' ');
            }

            builder.AppendLine(builder2.ToString());
        }
    }
}
#endif
