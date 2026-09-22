#if UNITY_EDITOR
// WorldProbeCatalog.LakeEntry.cs
// Cross-sections PERPENDICULAR to the river at its lake end, with attribution.
//
// WHY A PERPENDICULAR PROFILE AND NOT ANOTHER CENTRELINE TRACE. `river-trace` walks the centreline, so it can say
// the bed at the lake end is deep (it is) but it cannot say how WIDE the opening is, where the lake's rim is
// relative to the river, or whether the rim covers the lake's edge either side. Every question about the lake
// junction is a question about the cross-section, and it was being answered by reasoning about code.
//
// THE FOUR COLUMNS ARE THE POINT. For each sample:
//
//   FIELD     the coarse planning raster the carve wrote, cell-quantised (15 m)
//   RESOLV    what the heightmap overlay WOULD write there, re-evaluated live
//   BAKED     the terrain heightmap as it actually stands (1.95 m)
//   vsLake    BAKED against the lake's surface - negative is underwater, positive is dry land
//
// FIELD high + RESOLV low is the two writers disagreeing about the same ground, which is the shape of every
// junction defect this project has had. BAKED is the tie-breaker.
//
// RINGDIST is the signed distance to the lake's outline: negative inside the lake, positive on land.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string LakeEntryProbe = "lake-entry";

        /// <summary>Distance from the lake end at which a cross-section is taken, in metres.</summary>
        private static readonly float[] LakeEntryArcs = { 0f, 25f, 50f, 100f, 200f, 400f };

        /// <summary>Half-width of each cross-section, and the step between samples.</summary>
        private const float LakeEntryHalfSpanMeters = 60f;
        private const float LakeEntryStepMeters = 5f;

        private static EditorJobResult RunLakeEntry(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var plan = service != null && service.Artifacts != null ? service.Artifacts.Hydrology : null;
            var field = service != null && service.Artifacts != null ? service.Artifacts.Landforms : null;
            var overlay = service != null && service.Artifacts != null ? service.Artifacts.InlandWaterOverlay : null;
            var footprint = plan?.FootprintPlan;
            if (footprint == null || field == null)
                return EditorJobResult.Failure(
                    "no footprint plan or no field: build the world to CarveWaterFeatures first", builder.ToString());

            var river = FirstRiver(footprint);
            if (river == null)
                return EditorJobResult.Failure("no river feature in the footprint plan", builder.ToString());

            var lake = NearestLake(plan, river.Points[0].CenterXZ);
            if (lake == null)
                return EditorJobResult.Failure(
                    "no lake with a usable outline: cannot measure the junction", builder.ToString());

            AppendLakeEntry(builder, sampler, field, footprint, overlay, river, lake);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        private static InlandWaterFootprintPlan.Feature FirstRiver(InlandWaterFootprintPlan footprint)
        {
            for (var f = 0; f < footprint.Features.Count; f++)
            {
                var feature = footprint.Features[f];
                if (feature != null && feature.IsRiver && feature.Points.Count >= 2)
                    return feature;
            }

            return null;
        }

        /// <summary>The lake whose outline comes closest to the river's lake-end control.</summary>
        private static LakeRecord NearestLake(HydrologyPlan plan, Vector2 origin)
        {
            LakeRecord best = null;
            var bestDistance = float.MaxValue;
            if (plan?.Lakes == null)
                return null;

            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var candidate = plan.Lakes[i];
                if (candidate?.OutlineXZ == null || candidate.OutlineXZ.Length < 3)
                    continue;

                var distance = RingDistance(candidate.OutlineXZ, origin);
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = candidate;
            }

            return best;
        }

        private static void AppendLakeEntry(
            StringBuilder builder, TerrainGridSampler sampler, LandformField field,
            InlandWaterFootprintPlan footprint, InlandWaterHeightmapOverlay overlay,
            InlandWaterFootprintPlan.Feature river, LakeRecord lake)
        {
            var points = river.Points;
            var cum = CumulativeArc(points);
            var total = cum[points.Count - 1];
            var level = lake.SurfaceWorldY;
            var ring = lake.OutlineXZ;

            builder.Append("lake stableId=").Append(lake.StableId)
                .Append(" surfaceY=").Append(level.ToString("F2"))
                .Append(" outlineVertices=").Append(ring.Length)
                .Append(" areaM2=").Append(lake.AreaMetersSq.ToString("F0"))
                .AppendLine();
            builder.Append("river controls=").Append(points.Count)
                .Append(" length=").Append(total.ToString("F0")).Append("m lakeEndPoint=")
                .Append(points[0].CenterXZ.ToString("F0"))
                .Append(" overlay=").Append(overlay != null ? "live" : "NULL (field only)")
                .AppendLine();
            builder.Append("columns: NAT=pre-carve landform, FIELD=coarse raster cell, RESOLV=overlay's own answer,")
                .AppendLine();
            builder.AppendLine(
                "         BAKED=terrain heightmap, RIM=BAKED vs lake surface, ring=SIGNED distance to the outline " +
                "(- inside the lake)");

            var lastControl = -1;
            for (var s = 0; s < LakeEntryArcs.Length; s++)
            {
                var index = NearestControl(cum, Mathf.Min(LakeEntryArcs[s], total));
                if (index == lastControl)
                    continue;

                lastControl = index;
                AppendStation(builder, sampler, field, footprint, overlay, points, cum, ring, level, index);
            }

            AppendRingCoverage(builder, sampler, ring, points, level, points[0].TargetWetHalfWidthMeters);
        }

        /// <summary>
        ///     Walks the lake's OUTLINE and reports how much of it the terrain actually covers.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE OWNER'S REQUIREMENT AS A NUMBER: *"the lakespline to be covered except at the width of the
        ///     river spline."* A cross-section cannot answer it - a section is one slice, and it runs radially across
        ///     the outline, so most of its length is deep lake or deep valley BY DESIGN and reads as uncovered however
        ///     well the shore is built. Walking the ring measures the thing itself.
        ///     <para>
        ///     OPEN IS SPLIT IN TWO, because the two halves have opposite meanings. Ground below the water within the
        ///     river's own CHANNEL WIDTH is the mouth and must be open; ground below the water beyond that width is
        ///     the lake's edge left hanging in the air, which is the defect. The threshold is the half-width, not
        ///     `half + lip`, and that distinction is the whole requirement: the lip band is ground the carve shapes to
        ///     hold the water in, so it is the last place that may be open.
        ///     </para>
        /// </remarks>
        private static void AppendRingCoverage(
            StringBuilder builder, TerrainGridSampler sampler, Vector2[] ring,
            List<InlandWaterFootprintPlan.Point> points, float level, float mouthHalfWidth)
        {
            var perimeter = 0f;
            for (var i = 0; i < ring.Length; i++)
                perimeter += Vector2.Distance(ring[i], ring[(i + 1) % ring.Length]);

            var step = Mathf.Max(5f, perimeter / 200f);
            var openNearRiver = 0f;
            var openAway = 0f;
            var covered = 0f;
            var longestRun = 0f;
            var longestRunAt = Vector2.zero;
            var run = 0f;
            var runStart = Vector2.zero;
            var worstDeficit = 0f;
            var worstDeficitAt = Vector2.zero;
            var worstDeficitSpine = 0f;

            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Length];
                var subdivisions = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / step));
                // THE SUB-EDGE LENGTH, NOT `step`. Charging `step` per sample overshoots every edge by its own
                // rounding - 48 edges of ~72 m at a 17.4 m step bill 87 m each - and the first version of this
                // reported `covered = 3837 m` of a `3472 m` perimeter, which is 110.5 per cent and impossible.
                var along = Vector2.Distance(a, b) / subdivisions;
                for (var k = 0; k < subdivisions; k++)
                {
                    var point = Vector2.Lerp(a, b, k / (float)subdivisions);
                    if (!sampler.TrySampleHeight(point.x, point.y, out var baked))
                        continue;

                    var spine = DistanceToSpine(points, point, out var riverLevel);
                    if (spine <= mouthHalfWidth)
                    {
                        openNearRiver += along;
                        run = 0f;
                        continue;
                    }

                    // AGAINST THE LOCAL WATER, NOT ALWAYS AGAINST THE LAKE. Near the outlet the river's surface falls
                    // 10 m in its first 63 m, so ground correctly standing a few metres above the RIVER reads as 7 m
                    // under the LAKE. Comparing everything to the lake scored exactly that as a 7.74 m defect at 49 m
                    // from the spine - which is inside the river's own 70 m corridor, and is not the lake's shore.
                    var reference = spine <= InlandWaterFootprintPlan.RiverCorridorMarginMeters ? riverLevel : level;
                    var deficit = reference - baked;
                    if (deficit <= 0f)
                    {
                        covered += along;
                        run = 0f;
                        continue;
                    }

                    openAway += along;
                    if (run <= 0f)
                        runStart = point;
                    run += along;
                    if (run > longestRun)
                    {
                        longestRun = run;
                        longestRunAt = runStart;
                    }

                    if (deficit <= worstDeficit)
                        continue;
                    worstDeficit = deficit;
                    worstDeficitAt = point;
                    worstDeficitSpine = spine;
                }
            }

            builder.AppendLine();
            builder.AppendLine("RING COVERAGE (the owner's requirement): 'covered' = terrain at or above the lake surface");
            builder.Append("  perimeter=").Append(perimeter.ToString("F0")).Append("m  covered=")
                .Append(covered.ToString("F0")).Append("m (").Append(Percent(covered, perimeter)).Append("%)")
                .Append("  open within the river's ").Append(mouthHalfWidth.ToString("F1")).Append("m half-width=")
                .Append(openNearRiver.ToString("F0")).Append("m")
                .Append("  OPEN BEYOND THE RIVER'S WIDTH=").Append(openAway.ToString("F0")).Append("m (")
                .Append(Percent(openAway, perimeter)).AppendLine("%)");
            builder.Append("  longest open run away from the river: ").Append(longestRun.ToString("F0"))
                .Append("m starting ").Append(longestRunAt.ToString("F0")).AppendLine();
            builder.Append("  worst deficit away from the river: ").Append(worstDeficit.ToString("F2"))
                .Append("m at ").Append(worstDeficitAt.ToString("F0"))
                .Append(" (").Append(worstDeficitSpine.ToString("F0")).Append("m from the spine, ")
                .Append(RingDistance(ring, worstDeficitAt).ToString("F0")).AppendLine("m from the outline)");
            builder.Append("  self-check: covered + mouth + away = ")
                .Append((covered + openNearRiver + openAway).ToString("F0"))
                .Append("m vs perimeter ").Append(perimeter.ToString("F0")).AppendLine("m");
        }

        private static string Percent(float part, float whole) =>
            whole <= 0f ? "n/a" : (100f * part / whole).ToString("F1");

        /// <summary>Distance from a point to the river's control polyline, and the water level there.</summary>
        private static float DistanceToSpine(
            List<InlandWaterFootprintPlan.Point> points, Vector2 point, out float level)
        {
            var best = float.MaxValue;
            level = 0f;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var a = points[i].CenterXZ;
                var ab = points[i + 1].CenterXZ - a;
                var lengthSq = ab.sqrMagnitude;
                var t = lengthSq <= 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
                var distance = (point - (a + ab * t)).magnitude;
                if (distance >= best)
                    continue;

                best = distance;
                level = Mathf.Lerp(points[i].SurfaceWorldY, points[i + 1].SurfaceWorldY, t);
            }

            return best;
        }

        private static void AppendStation(
            StringBuilder builder, TerrainGridSampler sampler, LandformField field,
            InlandWaterFootprintPlan footprint, InlandWaterHeightmapOverlay overlay,
            List<InlandWaterFootprintPlan.Point> points, float[] cum, Vector2[] ring, float level, int index)
        {
            var centre = points[index].CenterXZ;
            var normal = NormalAt(points, index);

            builder.AppendLine();
            builder.Append("arc=").Append(cum[index].ToString("F0").PadLeft(4))
                .Append("m ctrl=").Append(index.ToString().PadLeft(3))
                .Append(" centre=").Append(centre.ToString("F0"))
                .Append(" surfY=").Append(points[index].SurfaceWorldY.ToString("F2"))
                .Append(" vsLake=").Append((points[index].SurfaceWorldY - level).ToString("+0.00;-0.00"))
                .Append(" ringDist=").Append(RingDistance(ring, centre).ToString("F1"))
                .Append(" inLake=").Append(RingContains(ring, centre) ? "yes" : "no")
                .AppendLine();
            builder.AppendLine("   off     NAT   FIELD   RESOLV   BAKED   RIM   ring   flags");

            var dry = 0;
            var wet = 0;
            for (var off = -LakeEntryHalfSpanMeters; off <= LakeEntryHalfSpanMeters; off += LakeEntryStepMeters)
            {
                var xz = centre + normal * off;
                if (!sampler.TrySampleHeight(xz.x, xz.y, out var baked))
                    continue;

                var cellIndex = field.Index(
                    Mathf.FloorToInt((xz.x - field.OriginXZ.x) / field.CellSize),
                    Mathf.FloorToInt((xz.y - field.OriginXZ.y) / field.CellSize));
                if (cellIndex < 0 || cellIndex >= field.WorldHeights.Length)
                    continue;

                var coarse = field.WorldHeights[cellIndex];
                var resolved = coarse;
                var inEnvelope = false;
                var lip = false;
                var segment = -1;
                if (overlay != null)
                {
                    resolved = overlay.Resolve(xz.x, xz.y, coarse, out inEnvelope);
                    lip = inEnvelope && overlay.LastWinningWasLip;
                    segment = inEnvelope ? overlay.LastWinningSegmentIndex : -1;
                }

                var natural = PreCarve(overlay, cellIndex);

                var rim = baked - level;
                if (rim >= 0f)
                    dry++;
                else
                    wet++;

                var ringSigned = RingDistance(ring, xz);
                if (RingContains(ring, xz))
                    ringSigned = -ringSigned;

                builder.Append(off.ToString("F0").PadLeft(6)).Append(' ')
                    .Append(natural.ToString("F2").PadLeft(7)).Append(' ')
                    .Append(coarse.ToString("F2").PadLeft(7)).Append(' ')
                    .Append(resolved.ToString("F2").PadLeft(8)).Append(' ')
                    .Append(baked.ToString("F2").PadLeft(7)).Append(' ')
                    .Append(rim.ToString("+0.00;-0.00").PadLeft(6)).Append(' ')
                    .Append(ringSigned.ToString("F0").PadLeft(5)).Append("  ")
                    .Append(inEnvelope ? "env " : "    ")
                    .Append(lip ? "LIP " : "    ")
                    .Append(footprint.WasCarvedAsChannel(cellIndex) ? "CARVED " : "       ")
                    .Append(segment >= 0 ? "seg" + segment : string.Empty)
                    .AppendLine();
            }

            var span = LakeEntryHalfSpanMeters * 2f + LakeEntryStepMeters;
            builder.Append("  covered (BAKED >= lake surface): ").Append((dry * LakeEntryStepMeters).ToString("F0"))
                .Append("m of ").Append(span.ToString("F0")).Append("m;  below surface (water can pass): ")
                .Append((wet * LakeEntryStepMeters).ToString("F0")).AppendLine("m");
        }

        private static float[] CumulativeArc(List<InlandWaterFootprintPlan.Point> points)
        {
            var cum = new float[points.Count];
            for (var i = 1; i < points.Count; i++)
                cum[i] = cum[i - 1] + Vector2.Distance(points[i - 1].CenterXZ, points[i].CenterXZ);
            return cum;
        }

        private static int NearestControl(float[] cum, float target)
        {
            var best = 0;
            var bestDelta = float.MaxValue;
            for (var i = 0; i < cum.Length; i++)
            {
                var delta = Mathf.Abs(cum[i] - target);
                if (delta >= bestDelta)
                    continue;
                bestDelta = delta;
                best = i;
            }

            return best;
        }

        /// <summary>Unit normal to the course at a control, from its neighbours so it is defined at both ends.</summary>
        private static Vector2 NormalAt(List<InlandWaterFootprintPlan.Point> points, int index)
        {
            var a = points[Mathf.Max(0, index - 1)].CenterXZ;
            var b = points[Mathf.Min(points.Count - 1, index + 1)].CenterXZ;
            var tangent = b - a;
            if (tangent.sqrMagnitude < 0.0001f)
                return new Vector2(1f, 0f);

            tangent.Normalize();
            return new Vector2(-tangent.y, tangent.x);
        }

        /// <summary>
        ///     The PRE-CARVE ground at a coarse cell - the landform's own answer before any water feature touched it.
        ///     This is the column that decides whether a rim ever existed at the junction and something removed it,
        ///     or whether no rim was ever built there.
        /// </summary>
        private static float PreCarve(InlandWaterHeightmapOverlay overlay, int cellIndex)
        {
            var heights = overlay != null ? overlay.PreCarveHeights : null;
            if (heights == null || cellIndex < 0 || cellIndex >= heights.Length)
                return float.NaN;

            return heights[cellIndex];
        }

        /// <summary>Unsigned distance from a point to the outline polyline.</summary>
        private static float RingDistance(Vector2[] ring, Vector2 point)
        {
            var best = float.MaxValue;
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i];
                var ab = ring[(i + 1) % ring.Length] - a;
                var lengthSq = ab.sqrMagnitude;
                var t = lengthSq <= 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
                var distance = (point - (a + ab * t)).magnitude;
                if (distance < best)
                    best = distance;
            }

            return best;
        }

        /// <summary>Ray-cast containment against the outline.</summary>
        private static bool RingContains(Vector2[] ring, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                if (ring[i].y > point.y == ring[j].y > point.y)
                    continue;

                var span = ring[j].y - ring[i].y;
                if (Mathf.Abs(span) < 0.0001f)
                    continue;

                var crossingX = (ring[j].x - ring[i].x) * (point.y - ring[i].y) / span + ring[i].x;
                if (point.x < crossingX)
                    inside = !inside;
            }

            return inside;
        }
    }
}
#endif
