#if UNITY_EDITOR
// WorldProbeCatalog.LakeSite.cs
// Recommends where an authored lake can go on the LIVE terrain.
//
// WHY THIS IS A PROBE rather than a loop in an MCP call: it samples the whole terrain grid, so it has to run
// under TerrainGridSampler's enforced budget or a slow sample could hold the editor past the MCP client
// timeout and be re-executed. It also answers a question the shoreline probes cannot: those describe the
// COAST, and a lake needs inland ground that a river can still drain to that coast.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string LakeSiteProbe = "lake-site";

        /// <summary>
        ///     Sea level assumed when judging the terrain, in metres. Fixed because the probe has no profile
        ///     reference, and it matches the shipped <c>HydrologyProfile.seaLevelWorldY</c> of 0. A profile that
        ///     moved sea level would make this probe's "land" test wrong, so it is stated rather than buried.
        /// </summary>
        private const float LakeSeaLevelMeters = 0f;

        /// <summary>Side of the square scan grid. 140 x 140 is 19,600 samples, inside the declared budget.</summary>
        private const int LakeSiteAxis = 140;

        /// <summary>Half-extent of the basin footprint a site is judged on, in metres.</summary>
        private const float LakeRingHalfExtentMeters = 300f;

        /// <summary>
        ///     How far the centre must sit BELOW the mean of its own ring, in metres, for the site to count as a basin.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE PAD TEST, and it replaced a flatness test that could not work. A city pad is a FROZEN flat,
        ///     so it is the flattest ground on the map - ranking by flatness therefore recommends pads by
        ///     construction. Measured here: two recommended sites were rejected by <c>HydrologyPadProtection</c> at
        ///     100% and 92% coverage, and the build named the pad sitting 70 m from the second one. A natural basin is
        ///     a DEPRESSION: its centre is lower than its rim, while a pad's centre is level with it.
        /// </remarks>
        private const float LakeSiteMinBowlDropMeters = 4f;

        /// <summary>Height range the basin footprint may span. Wide, because a bowl is the discriminator now.</summary>
        private const float LakeSiteMinRingRangeMeters = 3f;

        private const float LakeSiteMaxRingRangeMeters = 60f;

        /// <summary>
        ///     Preferences, NOT filters, for a carved lake's footprint relief.
        /// </summary>
        /// <remarks>
        ///     This started as a hard 22 m ceiling and returned ZERO candidates on seed 1. The map runs from -80 m to
        ///     1049 m, so a 600 m-wide ring with under 22 m of relief is rare and insisting on one threw away every
        ///     usable site. Relief is the excavation cost, so it belongs in the RANKING - and in the report, where a
        ///     human can see what the best available trade actually is - not in a gate that can empty the list.
        /// </remarks>
        private const float LakeSitePreferredRingRangeMeters = 30f;

        /// <summary>Above this the footprint is a hillside, not a lake shelf, and is dropped as unusable.</summary>
        private const float LakeSiteShelfMaxRingRangeMeters = 140f;

        /// <summary>How far the pad-clearance search runs before giving up, in scan cells (1 cell = 85.7 m here).</summary>
        private const int LakeSitePadClearanceSearchCells = 20;

        /// <summary>Ground at or below this above sea level is coast, not somewhere to put a lake.</summary>
        private const float LakeSiteMinLandMeters = 40f;

        /// <summary>
        ///     Ground above this is refused by the carve, so a lake authored there is classified and then never
        ///     excavated. Matches the shipped ceiling of 950 m with room to spare.
        /// </summary>
        private const float LakeSiteMaxLandMeters = 500f;

        /// <summary>Fraction of each map edge kept clear, so a reported site is genuinely inland.</summary>
        private const float LakeSiteEdgeMarginFraction = 0.12f;

        /// <summary>
        ///     How many basin candidates are carried into the second stage, where distance to the sea decides.
        /// </summary>
        /// <remarks>
        ///     Distance to the sea needs a full-grid scan per candidate, so it cannot run on every cell. The cheapest
        ///     route to a buildable lake is the one closest to the coast, because a shorter river has far less ground
        ///     on which to trip the raster-limited bed-clearance cap - which is exactly what a longer authored river
        ///     did on this map.
        /// </remarks>
        private const int LakeSiteShortlistSize = 40;

        /// <summary>One site carried from the shape stage into the sea-distance stage.</summary>
        private readonly struct Site
        {
            public readonly int Index;
            public readonly float Range;
            public readonly float BowlDrop;

            /// <summary>
            ///     Metres from this candidate to the nearest pad-protected scan cell, or -1 when the mask was
            ///     unavailable. Reported because "away from pads" is the owner's actual requirement, and a site that
            ///     merely misses the mask by one cell is not away from anything.
            /// </summary>
            public readonly float PadClearance;

            public Site(int index, float range, float bowlDrop, float padClearance = -1f)
            {
                Index = index;
                Range = range;
                BowlDrop = bowlDrop;
                PadClearance = padClearance;
            }
        }

        private static EditorJobResult RunLakeSite(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var bounds = sampler.Bounds;
            var stepX = bounds.size.x / LakeSiteAxis;
            var stepZ = bounds.size.z / LakeSiteAxis;
            var heights = new float[LakeSiteAxis * LakeSiteAxis];
            var valid = new bool[heights.Length];
            SampleGrid(sampler, bounds, stepX, stepZ, heights, valid, builder);
            if (sampler.Exhausted)
                builder.AppendLine("WARNING: sampling budget exhausted; the scan below is partial.");

            var sea = LakeSeaLevelMeters;
            var radius = Mathf.Max(1, Mathf.RoundToInt(LakeRingHalfExtentMeters / Mathf.Max(stepX, stepZ)));

            var padFree = SamplePadFree(bounds, stepX, stepZ, out var padNote);
            builder.AppendLine(padNote);

            var shortlist = CollectBasins(heights, valid, padFree, bounds, stepX, stepZ, radius, sea);

            // TIER 2 EXISTS BECAUSE TIER 1 CAN BE EMPTY. Requiring a natural basin AND pad clearance is a conjunction
            // that had no solution on this map, and the owner's requirement is a CARVED lake clear of the pads, not a
            // natural one. Falls through only when the basin route genuinely found nothing.
            var tier = "basin";
            if (shortlist.Count == 0)
            {
                shortlist = CollectPadFreeShelves(heights, valid, padFree, bounds, stepX, stepZ, radius, sea);
                tier = "carved-shelf";
            }

            builder.AppendLine("seaLevel=" + F(sea) + "m scanGrid=" + LakeSiteAxis + "x" + LakeSiteAxis +
                               " step=" + F(stepX) + "x" + F(stepZ) + "m ringRadius=" + radius + " cells (" +
                               F(LakeRingHalfExtentMeters) + "m) padAware=" + (padFree != null) +
                               " tier=" + tier + " candidates=" + shortlist.Count);
            if (shortlist.Count == 0)
            {
                builder.AppendLine("NO DRAINABLE LAKE SITE: no sampled cell is land between " +
                                   F(LakeSiteMinLandMeters) + "m and " + F(LakeSiteMaxLandMeters) +
                                   "m above sea level, clear of the map edges, with a footprint clear of pad " +
                                   "protection, and either a basin centre at least " + F(LakeSiteMinBowlDropMeters) +
                                   "m below its rim or a shelf of at most " + F(LakeSiteShelfMaxRingRangeMeters) + "m relief.");
                return EditorJobResult.Success(builder.ToString());
            }

            var best = ChooseBySeaDistance(shortlist, heights, valid, bounds, stepX, stepZ, sea,
                out var bestSeaDistance, out var bestBearing);
            AppendRecommendation(builder, heights, valid, bounds, stepX, stepZ, best, radius, sea,
                bestSeaDistance, bestBearing);
            AppendShortlist(builder, shortlist, heights, valid, bounds, stepX, stepZ, sea);
            AppendPadAwareShortlist(builder, shortlist, heights, bounds, stepX, stepZ);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     Reads the hydrology plan's pad-protection mask onto the probe's own scan grid. Null when the world has
        ///     not been built to SolveHydrology, in which case the pad test simply cannot run and the report says so.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE MASK THAT ACTUALLY REJECTS A LAKE, not a distance to a pad centre. `HydrologyPlanFilter`
        ///     prunes water cells inside pad protection and the carve refuses protected cells outright, so a site whose
        ///     footprint touches the mask cannot become a lake however good its shape is. Two earlier lake sites on this
        ///     map were rejected at 100% and 92% coverage by exactly this raster.
        /// </remarks>
        private static bool[] SamplePadFree(Bounds bounds, float stepX, float stepZ, out string note)
        {
            note = "pads: mask unavailable (world not built to SolveHydrology)";
            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var field = service != null && service.Artifacts != null ? service.Artifacts.Landforms : null;
            var mask = service != null && service.Artifacts != null && service.Artifacts.Hydrology != null
                ? service.Artifacts.Hydrology.PadProtectionMask
                : null;
            if (field == null || mask == null || mask.Length != field.Width * field.Height)
                return null;

            var free = new bool[LakeSiteAxis * LakeSiteAxis];
            var protectedCells = 0;
            for (var r = 0; r < LakeSiteAxis; r++)
            {
                for (var c = 0; c < LakeSiteAxis; c++)
                {
                    var x = bounds.min.x + (c + 0.5f) * stepX;
                    var z = bounds.min.z + (r + 0.5f) * stepZ;
                    var fx = Mathf.FloorToInt((x - field.OriginXZ.x) / field.CellSize);
                    var fz = Mathf.FloorToInt((z - field.OriginXZ.y) / field.CellSize);
                    var outside = fx < 0 || fz < 0 || fx >= field.Width || fz >= field.Height;
                    var blocked = !outside && mask[fz * field.Width + fx];
                    if (blocked)
                        protectedCells++;
                    free[r * LakeSiteAxis + c] = !blocked;
                }
            }

            note = "pads: mask " + field.Width + "x" + field.Height + " cell=" + field.CellSize +
                   "m, blocked sample cells=" + protectedCells + "/" + (LakeSiteAxis * LakeSiteAxis);
            return free;
        }

        /// <summary>
        ///     True when every scan cell whose centre lies within <paramref name="radiusCells" /> of this candidate is
        ///     clear of pad protection - i.e. the whole lake footprint, not just its centre.
        /// </summary>
        private static bool FootprintPadFree(bool[] padFree, int row, int column, int radiusCells)
        {
            if (padFree == null)
                return true;

            var radiusSq = radiusCells * radiusCells;
            for (var r = row - radiusCells; r <= row + radiusCells; r++)
            {
                if (r < 0 || r >= LakeSiteAxis)
                    return false;
                for (var c = column - radiusCells; c <= column + radiusCells; c++)
                {
                    if (c < 0 || c >= LakeSiteAxis)
                        return false;
                    var dr = r - row;
                    var dc = c - column;
                    if (dr * dr + dc * dc > radiusSq)
                        continue;
                    if (!padFree[r * LakeSiteAxis + c])
                        return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     Pad-free land in the carveable band, WITHOUT requiring a natural depression.
        /// </summary>
        /// <remarks>
        ///     The basin test is a good site test and a bad sole test. Measured on seed 1 there are exactly TWO natural
        ///     basins on the whole 12 km map and both sit within 250 m of the pad at (1894, 6003), so insisting on a
        ///     basin while also insisting on pad clearance leaves no site at all. The project owner's requirement is a
        ///     lake CARVED somewhere clear of the pads, so this tier ranks by how cheap the site is to excavate -
        ///     gentle relief across its own footprint - with no bowl requirement.
        /// </remarks>
        private static List<Site> CollectPadFreeShelves(
            float[] heights, bool[] valid, bool[] padFree, Bounds bounds, float stepX, float stepZ,
            int radius, float sea)
        {
            var minX = bounds.min.x + bounds.size.x * LakeSiteEdgeMarginFraction;
            var maxX = bounds.max.x - bounds.size.x * LakeSiteEdgeMarginFraction;
            var minZ = bounds.min.z + bounds.size.z * LakeSiteEdgeMarginFraction;
            var maxZ = bounds.max.z - bounds.size.z * LakeSiteEdgeMarginFraction;

            var found = new List<Site>(256);
            for (var r = radius; r < LakeSiteAxis - radius; r++)
            {
                for (var c = radius; c < LakeSiteAxis - radius; c++)
                {
                    if (!IsCandidate(heights, valid, bounds, stepX, stepZ, r, c, minX, maxX, minZ, maxZ, sea, out _))
                        continue;
                    if (!FootprintPadFree(padFree, r, c, radius))
                        continue;

                    RingBand(heights, valid, r, c, radius, out var ringMin, out var ringMax, out _, out var samples);
                    if (samples == 0)
                        continue;

                    // Relief across the footprint is the excavation cost: a flat shelf needs a rim raised, a broken one
                    // needs a rim and a floor. bowlDrop is reported as the ring mean minus the centre so a genuine
                    // hollow still shows as positive.
                    var range = ringMax - ringMin;
                    if (range > LakeSiteShelfMaxRingRangeMeters)
                        continue;

                    found.Add(new Site(
                        r * LakeSiteAxis + c, range, 0f, PadClearanceCells(padFree, r, c, stepX, stepZ)));
                }
            }

            // Cheapest to carve first: least relief across the footprint. Sites under the preferred relief float to the
            // top of the printed list without anything being excluded for missing it.
            found.Sort((a, b) => a.Range.CompareTo(b.Range));
            return found;
        }

        /// <summary>
        ///     Metres from one scan cell to the nearest pad-protected scan cell, searched outward in rings and capped at
        ///     <see cref="LakeSitePadClearanceSearchCells" />. Returns -1 when the mask is unavailable, so a missing
        ///     mask can never be mistaken for a large clearance.
        /// </summary>
        private static float PadClearanceCells(bool[] padFree, int row, int column, float stepX, float stepZ)
        {
            if (padFree == null)
                return -1f;

            var cell = Mathf.Max(stepX, stepZ);
            for (var ring = 1; ring <= LakeSitePadClearanceSearchCells; ring++)
            {
                for (var r = row - ring; r <= row + ring; r++)
                {
                    for (var c = column - ring; c <= column + ring; c++)
                    {
                        // Only the new outer ring is tested; the interior was already found clear.
                        if (Mathf.Abs(r - row) != ring && Mathf.Abs(c - column) != ring)
                            continue;
                        if (r < 0 || c < 0 || r >= LakeSiteAxis || c >= LakeSiteAxis)
                            continue;
                        if (!padFree[r * LakeSiteAxis + c])
                            return ring * cell;
                    }
                }
            }

            return LakeSitePadClearanceSearchCells * cell;
        }

        /// <summary>
        ///     The best pad-free sites with the two numbers the owner's requirement turns on: how far the footprint is
        ///     from pad protection, and how much relief the carve would have to deal with.
        /// </summary>
        /// <remarks>
        ///     Printed unconditionally rather than only for the carved tier, because "the recommended site is 248 m from
        ///     a pad" is exactly the fact that made two earlier lake sites unusable, and it was invisible in every
        ///     report until this line existed.
        /// </remarks>
        private static void AppendPadAwareShortlist(
            StringBuilder builder, List<Site> sites, float[] heights, Bounds bounds, float stepX, float stepZ)
        {
            if (sites.Count == 0)
                return;

            const int Shown = 10;
            builder.AppendLine();
            builder.AppendLine("best pad-free sites (relief across a " + F(LakeRingHalfExtentMeters) +
                               "m ring; padClearance is metres to the nearest pad-protected cell):");
            var limit = Mathf.Min(Shown, sites.Count);
            for (var i = 0; i < limit; i++)
            {
                var site = sites[i];
                var row = site.Index / LakeSiteAxis;
                var column = site.Index % LakeSiteAxis;
                var x = bounds.min.x + (column + 0.5f) * stepX;
                var z = bounds.min.z + (row + 0.5f) * stepZ;
                var clearance = site.PadClearance < 0f ? "n/a" : F(site.PadClearance) + "m";
                builder.Append("  ").Append(F(x)).Append(", ").Append(F(z))
                    .Append("  groundY=").Append(F(heights[site.Index])).Append("m")
                    .Append("  relief=").Append(F(site.Range)).Append("m")
                    .Append("  padClearance=").Append(clearance)
                    .Append("  bowlDrop=").Append(F(site.BowlDrop)).Append("m")
                    .Append(site.Range <= LakeSitePreferredRingRangeMeters ? "  (gentle)" : string.Empty)
                    .AppendLine();
            }
        }

        /// <summary>
        ///     Every cell that reads as a natural basin: land, clear of the map edges, and a depression whose centre
        ///     sits below the mean of its own ring.
        /// </summary>
        private static List<Site> CollectBasins(
            float[] heights, bool[] valid, bool[] padFree, Bounds bounds, float stepX, float stepZ, int radius, float sea)
        {
            var minX = bounds.min.x + bounds.size.x * LakeSiteEdgeMarginFraction;
            var maxX = bounds.max.x - bounds.size.x * LakeSiteEdgeMarginFraction;
            var minZ = bounds.min.z + bounds.size.z * LakeSiteEdgeMarginFraction;
            var maxZ = bounds.max.z - bounds.size.z * LakeSiteEdgeMarginFraction;

            var found = new List<Site>(256);
            for (var r = radius; r < LakeSiteAxis - radius; r++)
            {
                for (var c = radius; c < LakeSiteAxis - radius; c++)
                {
                    if (!IsCandidate(heights, valid, bounds, stepX, stepZ, r, c, minX, maxX, minZ, maxZ, sea,
                            out _))
                        continue;
                    if (!FootprintPadFree(padFree, r, c, radius))
                        continue;

                    var index = r * LakeSiteAxis + c;
                    RingBand(heights, valid, r, c, radius, out var ringMin, out var ringMax, out var ringMean, out var samples);
                    if (samples == 0)
                        continue;

                    var range = ringMax - ringMin;
                    if (range < LakeSiteMinRingRangeMeters || range > LakeSiteMaxRingRangeMeters)
                        continue;

                    var bowlDrop = ringMean - heights[index];
                    if (bowlDrop < LakeSiteMinBowlDropMeters)
                        continue;

                    found.Add(new Site(index, range, bowlDrop));
                }
            }

            return found;
        }

        /// <summary>
        ///     Of the basins, the one nearest the sea. A shorter river exposes far less ground to the raster-limited
        ///     bed-clearance cap, and that cap is what a long authored river pushed over on this map.
        /// </summary>
        private static Site ChooseBySeaDistance(
            List<Site> basins,
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            float sea,
            out float seaDistance,
            out float bearing)
        {
            // Deepest bowls first, then the nearest sea among them: a shallow scrape beside the coast is a worse lake
            // than a real basin a little further in. Relief breaks the tie, which matters for the CARVED tier where
            // every candidate has a bowlDrop of zero and the sort would otherwise be arbitrary - and `List.Sort` is
            // unstable, so an arbitrary order means the shortlist is not the cheapest sites at all.
            basins.Sort((a, b) =>
            {
                var byBowl = b.BowlDrop.CompareTo(a.BowlDrop);
                return byBowl != 0 ? byBowl : a.Range.CompareTo(b.Range);
            });
            var limit = Mathf.Min(LakeSiteShortlistSize, basins.Count);

            var best = basins[0];
            seaDistance = -1f;
            bearing = 0f;
            var bestScore = float.MinValue;
            for (var i = 0; i < limit; i++)
            {
                var site = basins[i];
                var row = site.Index / LakeSiteAxis;
                var column = site.Index % LakeSiteAxis;
                FindNearestSea(heights, valid, bounds, stepX, stepZ, sea, row, column,
                    out var seaX, out var seaZ, out var distance);
                if (distance < 0f)
                    continue;

                var x = bounds.min.x + (column + 0.5f) * stepX;
                var z = bounds.min.z + (row + 0.5f) * stepZ;
                var score = site.BowlDrop * 2f - distance * 0.02f;
                if (score <= bestScore)
                    continue;

                bestScore = score;
                best = site;
                seaDistance = distance;
                bearing = Mathf.Atan2(seaZ - z, seaX - x) * Mathf.Rad2Deg;
            }

            return best;
        }

        /// <summary>Cheap per-cell filters, run before the ring scan so the expensive test sees few cells.</summary>
        private static bool IsCandidate(
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            int row,
            int column,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float sea,
            out float above)
        {
            above = 0f;
            var i = row * LakeSiteAxis + column;
            if (!valid[i])
                return false;

            var x = bounds.min.x + (column + 0.5f) * stepX;
            var z = bounds.min.z + (row + 0.5f) * stepZ;
            if (x < minX || x > maxX || z < minZ || z > maxZ)
                return false;

            above = heights[i] - sea;
            return above >= LakeSiteMinLandMeters && above <= LakeSiteMaxLandMeters;
        }

        /// <summary>One sampling pass over the scan grid; all later analysis runs on the array, not the sampler.</summary>
        private static void SampleGrid(
            TerrainGridSampler sampler,
            Bounds bounds,
            float stepX,
            float stepZ,
            float[] heights,
            bool[] valid,
            StringBuilder builder)
        {
            float min = float.MaxValue;
            float max = float.MinValue;
            var below = 0;
            var counted = 0;
            for (var r = 0; r < LakeSiteAxis; r++)
            {
                for (var c = 0; c < LakeSiteAxis; c++)
                {
                    if (sampler.Exhausted)
                        break;
                    var x = bounds.min.x + (c + 0.5f) * stepX;
                    var z = bounds.min.z + (r + 0.5f) * stepZ;
                    if (!sampler.TrySampleHeight(x, z, out var metres))
                        continue;
                    var i = r * LakeSiteAxis + c;
                    heights[i] = metres;
                    valid[i] = true;
                    counted++;
                    if (metres < min) min = metres;
                    if (metres > max) max = metres;
                    if (metres < LakeSeaLevelMeters) below++;
                }
            }

            builder.AppendLine("terrain sampled=" + counted + " minY=" + F(min) + " maxY=" + F(max) +
                               " belowSea=" +
                               (counted > 0
                                   ? (100f * below / counted).ToString("F1", CultureInfo.InvariantCulture)
                                   : "n/a") + "%");
        }

        /// <summary>Height range and mean across a square basin footprint, or an empty band when any sample is invalid.</summary>
        private static void RingBand(
            float[] heights, bool[] valid, int row, int column, int radius,
            out float min, out float max, out float mean, out int samples)
        {
            min = float.MaxValue;
            max = float.MinValue;
            mean = 0f;
            samples = 0;
            var sum = 0f;
            for (var r = row - radius; r <= row + radius; r++)
            {
                for (var c = column - radius; c <= column + radius; c++)
                {
                    if (r < 0 || c < 0 || r >= LakeSiteAxis || c >= LakeSiteAxis)
                        continue;
                    var i = r * LakeSiteAxis + c;
                    if (!valid[i])
                        continue;
                    samples++;
                    sum += heights[i];
                    if (heights[i] < min) min = heights[i];
                    if (heights[i] > max) max = heights[i];
                }
            }

            if (samples == 0)
            {
                min = 0f;
                max = 0f;
                return;
            }

            mean = sum / samples;
        }

        /// <summary>Slope of the central sample against its four neighbours, in degrees. Informational only.</summary>
        private static float LocalSlopeDegrees(
            float[] heights, bool[] valid, int row, int column, float stepX, float stepZ)
        {
            var centre = heights[row * LakeSiteAxis + column];
            var steepest = 0f;
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row, column + 1, centre, stepX));
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row, column - 1, centre, stepX));
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row + 1, column, centre, stepZ));
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row - 1, column, centre, stepZ));
            return steepest;
        }

        private static float SlopeTo(
            float[] heights, bool[] valid, int row, int column, float centre, float distance)
        {
            if (row < 0 || column < 0 || row >= LakeSiteAxis || column >= LakeSiteAxis)
                return 0f;
            var i = row * LakeSiteAxis + column;
            if (!valid[i] || distance <= 0.001f)
                return 0f;
            return Mathf.Atan(Mathf.Abs(heights[i] - centre) / distance) * Mathf.Rad2Deg;
        }

        private static void AppendRecommendation(
            StringBuilder builder,
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            Site best,
            int radius,
            float sea,
            float seaDistance,
            float bearing)
        {
            var row = best.Index / LakeSiteAxis;
            var column = best.Index % LakeSiteAxis;
            var siteX = bounds.min.x + (column + 0.5f) * stepX;
            var siteZ = bounds.min.z + (row + 0.5f) * stepZ;
            RingBand(heights, valid, row, column, radius, out var ringMin, out var ringMax, out var ringMean, out var samples);
            var slope = LocalSlopeDegrees(heights, valid, row, column, stepX, stepZ);

            builder.AppendLine();
            builder.AppendLine("RECOMMENDED LAKE SITE");
            builder.AppendLine("  centreXZ = " + F(siteX) + ", " + F(siteZ));
            builder.AppendLine("  groundY = " + F(heights[best.Index]) + "m  localSlope = " + F(slope) + "deg");
            builder.AppendLine("  basin: ringGround=" + F(ringMin) + ".." + F(ringMax) + "m mean=" + F(ringMean) +
                               "m range=" + F(best.Range) + "m bowlDrop=" + F(best.BowlDrop) + "m over " +
                               samples + " samples");
            builder.AppendLine("  suggestedSurfaceY = " + F(ringMin) + "m  ringHalfExtent = " +
                               F(LakeRingHalfExtentMeters) + "m");
            builder.AppendLine("  nearestSea at " + F(seaDistance) + "m, bearing " + F(bearing) + "deg");
        }

        /// <summary>The deepest few basins, so a site can be judged against the real spread.</summary>
        private static void AppendShortlist(
            StringBuilder builder,
            List<Site> basins,
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            float sea)
        {
            builder.AppendLine();
            builder.AppendLine("deepest basin candidates (land " + F(LakeSiteMinLandMeters) + ".." +
                               F(LakeSiteMaxLandMeters) + "m, bowlDrop >= " + F(LakeSiteMinBowlDropMeters) +
                               "m, ring range " + F(LakeSiteMinRingRangeMeters) + ".." +
                               F(LakeSiteMaxRingRangeMeters) + "m):");
            basins.Sort((a, b) => b.BowlDrop.CompareTo(a.BowlDrop));
            var count = Mathf.Min(10, basins.Count);
            for (var i = 0; i < count; i++)
            {
                var site = basins[i];
                var row = site.Index / LakeSiteAxis;
                var column = site.Index % LakeSiteAxis;
                FindNearestSea(heights, valid, bounds, stepX, stepZ, sea, row, column,
                    out _, out _, out var distance);
                builder.AppendLine("  " + F(bounds.min.x + (column + 0.5f) * stepX) + ", " +
                                   F(bounds.min.z + (row + 0.5f) * stepZ) +
                                   "  groundY=" + F(heights[site.Index]) + "m  bowlDrop=" + F(site.BowlDrop) +
                                   "m  ringRange=" + F(site.Range) + "m  sea=" + F(distance) + "m");
            }
        }

        /// <summary>Nearest sampled cell at or below sea level, as a straight-line stand-in for the coast.</summary>
        private static void FindNearestSea(
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            float sea,
            int fromRow,
            int fromColumn,
            out float seaX,
            out float seaZ,
            out float distance)
        {
            seaX = 0f;
            seaZ = 0f;
            distance = -1f;
            var bestSq = float.MaxValue;
            for (var r = 0; r < LakeSiteAxis; r++)
            {
                for (var c = 0; c < LakeSiteAxis; c++)
                {
                    var i = r * LakeSiteAxis + c;
                    if (!valid[i] || heights[i] > sea)
                        continue;
                    var dr = r - fromRow;
                    var dc = c - fromColumn;
                    var sq = (float)(dr * dr + dc * dc);
                    if (sq >= bestSq)
                        continue;
                    bestSq = sq;
                    seaX = bounds.min.x + (c + 0.5f) * stepX;
                    seaZ = bounds.min.z + (r + 0.5f) * stepZ;
                }
            }

            if (bestSq < float.MaxValue)
                distance = Mathf.Sqrt(bestSq) * Mathf.Max(stepX, stepZ);
        }

        private static string F(float value) => value.ToString("F1", CultureInfo.InvariantCulture);
    }
}
#endif
