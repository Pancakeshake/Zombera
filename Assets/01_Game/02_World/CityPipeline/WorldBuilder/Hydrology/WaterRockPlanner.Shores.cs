using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WaterRockPlanner
    {
        // ---- B. Lake shores -----------------------------------------------------------------

        private static void PlanLakes(
            HydrologyPlan plan, LandformField field, int seed, List<RockPlacement> rocks)
        {
            var lakes = plan.Lakes;
            if (lakes == null || lakes.Length == 0)
                return;

            var ordered = new List<LakeRecord>(lakes.Length);
            for (var i = 0; i < lakes.Length; i++)
            {
                if (lakes[i] != null)
                    ordered.Add(lakes[i]);
            }

            ordered.Sort((a, b) => a.StableId.CompareTo(b.StableId));

            var added = 0;
            var sampleIndex = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (added >= LakeCap)
                    return;

                var lake = ordered[i];
                var outline = lake.OutlineXZ;
                if (outline == null || outline.Length < 3)
                    continue;

                var perimeter = ClosedLength(outline);
                if (!float.IsFinite(perimeter) || perimeter <= 0f)
                    continue;

                var centroid = Centroid(outline);
                AddLakeSamples(field, seed, lake, outline, centroid, perimeter,
                    $"Lake_{lake.StableId}", rocks, ref added, ref sampleIndex);
            }
        }

        private static void AddLakeSamples(
            LandformField field, int seed, LakeRecord lake, Vector2[] outline, Vector2 centroid,
            float perimeter, string area, List<RockPlacement> rocks, ref int added, ref int sampleIndex)
        {
            var count = outline.Length;
            var edge = 0;
            var edgeStart = 0f;
            var edgeLength = Vector2.Distance(outline[0], outline[1]);
            for (var distance = 0f; distance < perimeter; distance += 6f)
            {
                var id = sampleIndex++;
                while (edge < count - 1 && distance > edgeStart + edgeLength)
                {
                    edgeStart += edgeLength;
                    edge++;
                    var next = edge + 1 < count ? edge + 1 : 0;
                    edgeLength = Vector2.Distance(outline[edge], outline[next]);
                }

                if (edgeLength <= 0f)
                    continue;

                var nextIndex = edge + 1 < count ? edge + 1 : 0;
                var t = Mathf.Clamp01((distance - edgeStart) / edgeLength);
                var point = Vector2.Lerp(outline[edge], outline[nextIndex], t);
                var tangent = outline[nextIndex] - outline[edge];
                var length = tangent.magnitude;
                if (length <= 0f)
                    continue;

                tangent /= length;
                AddLakeSample(field, seed, lake, point, tangent, centroid, id, area, rocks, ref added);
            }
        }

        private static void AddLakeSample(
            LandformField field, int seed, LakeRecord lake, Vector2 point, Vector2 tangent,
            Vector2 centroid, int id, string area, List<RockPlacement> rocks, ref int added)
        {
            if (Hash01(seed, 41, id) >= 0.3f)
                return;

            var radial = point - centroid;
            var distance = radial.magnitude;
            var outward = distance > 1e-4f ? point + radial / distance : point;
            if (!IsFinite(outward))
                return;

            var slope = LandformFieldSampling.EstimateSlopeDegreesBilinear(field, outward.x, outward.y);
            if (!float.IsFinite(slope))
                return;

            var yaw = Mathf.Atan2(tangent.x, tangent.y) * Mathf.Rad2Deg;
            if (slope >= 10f)
            {
                AddCapped(rocks, ref added, LakeCap, "SM_Shore_Platform_B",
                    new Vector3(outward.x, lake.SurfaceWorldY, outward.y), yaw, 1f, area);
                return;
            }

            var prefab = Hash01(seed, 42, id) < 0.6f
                ? "SM_Shore_Boulder_Round_S"
                : "SM_Shore_Boulder_Round_M";
            var ground = LandformFieldSampling.SampleBilinear(field, outward.x, outward.y);
            AddCapped(rocks, ref added, LakeCap, prefab,
                new Vector3(outward.x, ground, outward.y), yaw, 1f, area);
        }

        // ---- C. River stones ----------------------------------------------------------------

        private static void PlanRivers(
            HydrologyPlan plan, LandformField field, int seed, List<RockPlacement> rocks)
        {
            var rivers = RiverLines(plan);
            if (rivers == null || rivers.Length == 0)
                return;

            var ordered = new List<RiverPolyline>(rivers.Length);
            // Log-flow range over all reaches: accumulation is heavy-tailed, so size classes split on log(flow).
            var flowRange = new Vector2(float.MaxValue, float.MinValue);
            for (var i = 0; i < rivers.Length; i++)
            {
                var river = rivers[i];
                if (river == null)
                    continue;
                ordered.Add(river);
                if (!float.IsFinite(river.FlowAccumulation) || river.FlowAccumulation <= 0f)
                    continue;
                var logFlow = Mathf.Log10(1f + river.FlowAccumulation);
                flowRange = new Vector2(Mathf.Min(flowRange.x, logFlow), Mathf.Max(flowRange.y, logFlow));
            }

            ordered.Sort((a, b) => a.StableId.CompareTo(b.StableId));

            var spacing = RiverSpacing(ordered);
            var planned = PlanRiverPass(field, seed, ordered, flowRange, spacing);
            // A full cap means the highest StableIds got nothing: widen the spacing until every river fits.
            for (var attempt = 0; attempt < 4 && planned.Count >= RiverCap; attempt++)
            {
                spacing *= 2f;
                planned = PlanRiverPass(field, seed, ordered, flowRange, spacing);
            }

            rocks.AddRange(planned);
        }

        private static List<RockPlacement> PlanRiverPass(LandformField field, int seed, List<RiverPolyline> ordered,
            Vector2 flowRange, float spacing)
        {
            var rocks = new List<RockPlacement>();
            var added = 0;
            var sampleIndex = 0;
            var stoneIndex = 0;
            for (var r = 0; r < ordered.Count && added < RiverCap; r++)
                AddRiver(field, seed, ordered[r], flowRange, spacing, rocks, ref added, ref sampleIndex, ref stoneIndex);
            return rocks;
        }

        private static void AddRiver(LandformField field, int seed, RiverPolyline river, Vector2 flowRange, float spacing,
            List<RockPlacement> rocks, ref int added, ref int sampleIndex, ref int stoneIndex)
        {
            var points = river.PointsXZ;
            var widths = river.WidthMeters;
            if (points == null || points.Length < 2)
                return;

            var area = $"River_{river.StableId}";
            var carry = 0f;
            for (var i = 0; i + 1 < points.Length; i++)
            {
                if (IsInOcean(river, i) || IsInOcean(river, i + 1))
                    continue;
                AddRiverSegment(field, seed, river, i, points[i], points[i + 1], WidthAt(widths, i), WidthAt(widths, i + 1),
                    flowRange, spacing, ref carry, area, rocks, ref added, ref sampleIndex, ref stoneIndex);
                if (added >= RiverCap)
                    return;
            }
        }

        private static void AddRiverSegment(
            LandformField field, int seed, RiverPolyline river, int pointIndex, Vector2 start, Vector2 end,
            float startWidth, float endWidth, Vector2 flowRange, float spacing, ref float carry, string area, List<RockPlacement> rocks,
            ref int added, ref int sampleIndex, ref int stoneIndex)
        {
            var length = Vector2.Distance(start, end);
            if (!float.IsFinite(length) || length <= 0f)
                return;

            var direction = (end - start) / length;
            var side = new Vector2(-direction.y, direction.x);
            // carry = arc distance into this segment of the next sample, so spacing holds across short segments.
            var distance = carry;
            for (; distance < length; distance += spacing)
            {
                var t = distance / length;
                var point = Vector2.Lerp(start, end, t);
                var width = Mathf.Lerp(startWidth, endWidth, t);
                // FlowAccumulation is one value per reach, so its linear interpolation is that reach value.
                var flow = river.FlowAccumulation;
                AddRiverSample(field, seed, point, direction, side, width, flow, flowRange,
                    sampleIndex++, area, rocks, ref added, ref stoneIndex);
            }

            carry = distance - length;
        }

        private static void AddRiverSample(
            LandformField field, int seed, Vector2 point, Vector2 direction, Vector2 side,
            float width, float flow, Vector2 flowRange, int sampleIndex, string area,
            List<RockPlacement> rocks, ref int added, ref int stoneIndex)
        {
            if (!IsFinite(point) || !IsFinite(side))
                return;
            // A reach with no usable width or flow still gets the narrowest bed and the smallest stones.
            if (!float.IsFinite(width) || width < MinRiverWidth)
                width = MinRiverWidth;

            var f = FlowFraction(flow, flowRange);
            var sizeClass = BaseClass(f);
            if (sizeClass > 0 && Hash01(seed, 51, sampleIndex) < 0.3f)
                sizeClass--;

            var scale = (0.8f + 0.4f * Hash01(seed, 52, sampleIndex)) * (1f + 0.3f * f);
            var halfWidth = width * 0.5f;
            var bedCount = 1 + Mathf.FloorToInt(Hash01(seed, 53, sampleIndex) * width / 6f);
            for (var k = 0; k < bedCount; k++)
            {
                var id = stoneIndex++;
                var u = Hash01(seed, 54, id) * 1.8f - 0.9f;
                var position = point + side * (u * halfWidth);
                var ground = LandformFieldSampling.SampleBilinear(field, position.x, position.y);
                var yaw = Hash01(seed, 55, id) * 360f;
                AddCapped(rocks, ref added, RiverCap, RiverPrefab(sizeClass),
                    new Vector3(position.x, ground, position.y), yaw, scale, area);
            }

            AddRiverBanks(field, seed, point, direction, side, halfWidth, sizeClass, scale,
                area, rocks, ref added, ref stoneIndex);
        }

        private static void AddRiverBanks(
            LandformField field, int seed, Vector2 point, Vector2 direction, Vector2 side,
            float halfWidth, int baseClass, float scale, string area, List<RockPlacement> rocks,
            ref int added, ref int stoneIndex)
        {
            for (var sign = -1; sign <= 1; sign += 2)
            {
                var bank = point + side * (sign * (halfWidth + 1.5f));
                if (!IsFinite(bank))
                    continue;

                var slope = LandformFieldSampling.EstimateSlopeDegreesBilinear(field, bank.x, bank.y);
                if (!float.IsFinite(slope) || slope < 15f)
                    continue;

                var count = slope >= 30f ? 2 : 1;
                var bankClass = baseClass < 2 ? baseClass + 1 : 2;
                var bankScale = scale * 1.2f;
                for (var k = 0; k < count; k++)
                {
                    var id = stoneIndex++;
                    var offset = Hash01(seed, 56, id) * 2f - 1f;
                    var position = bank + direction * offset;
                    var ground = LandformFieldSampling.SampleBilinear(field, position.x, position.y);
                    var yaw = Hash01(seed, 57, id) * 360f;
                    AddCapped(rocks, ref added, RiverCap, RiverPrefab(bankClass),
                        new Vector3(position.x, ground, position.y), yaw, bankScale, area);
                }
            }
        }

        // 4 m between samples, widened so ~1.5 stones per sample spread RiverCap over every river instead of the first few.
        private static float RiverSpacing(List<RiverPolyline> rivers)
        {
            var total = 0f;
            foreach (var river in rivers)
            {
                var points = river.PointsXZ;
                for (var i = 0; points != null && i + 1 < points.Length; i++)
                    total += Vector2.Distance(points[i], points[i + 1]);
            }

            var spacing = total * 1.5f / RiverCap;
            return float.IsFinite(spacing) && spacing > 4f ? spacing : 4f;
        }

        private const float MinRiverWidth = 2f;

        private static float WidthAt(float[] widths, int index) =>
            widths != null && index < widths.Length ? widths[index] : MinRiverWidth;

        // The drawn and carved rivers are the footprint features; plan.Rivers is the raw solve and can sit far off them.
        private static RiverPolyline[] RiverLines(HydrologyPlan plan)
        {
            var features = plan.FootprintPlan?.Features;
            if (features == null || features.Count == 0)
                return plan.Rivers;

            var lines = new List<RiverPolyline>(features.Count);
            foreach (var feature in features)
            {
                if (feature != null && feature.IsRiver && feature.Points.Count >= 2)
                    lines.Add(FromFeature(plan.Rivers, feature));
            }

            return lines.ToArray();
        }

        private static RiverPolyline FromFeature(RiverPolyline[] rivers, InlandWaterFootprintPlan.Feature feature)
        {
            var id = feature.SourceRiverStableId != 0UL ? feature.SourceRiverStableId : feature.StableId;
            var source = rivers == null ? null : System.Array.Find(rivers, r => r != null && r.StableId == id);
            var count = feature.Points.Count;
            var line = new RiverPolyline
            {
                StableId = feature.StableId, FlowAccumulation = source?.FlowAccumulation ?? 0f,
                PointsXZ = new Vector2[count], WidthMeters = new float[count],
            };
            for (var p = 0; p < count; p++)
            {
                var point = feature.Points[p];
                line.PointsXZ[p] = point?.CenterXZ ?? new Vector2(float.NaN, float.NaN);
                line.WidthMeters[p] = 2f * (point?.TargetWetHalfWidthMeters ?? 0f);
            }

            return line;
        }

        private static bool IsInOcean(RiverPolyline river, int index) =>
            river.InOceanAtPoint != null && index < river.InOceanAtPoint.Length &&
            river.InOceanAtPoint[index];

        private static float FlowFraction(float flow, Vector2 flowRange)
        {
            if (!(flow > 0f))
                return 0f;
            var span = flowRange.y - flowRange.x;
            if (!(span > 0f))
                return 0.5f;
            var f = (Mathf.Log10(1f + flow) - flowRange.x) / span;
            return float.IsFinite(f) ? Mathf.Clamp01(f) : 0f;
        }

        private static int BaseClass(float f) => f < 0.33f ? 0 : f < 0.66f ? 1 : 2;

        private static string RiverPrefab(int sizeClass)
        {
            if (sizeClass <= 0)
                return "SM_Rock_River_A";
            return sizeClass == 1 ? "SM_Rock_River_B" : "SM_Rock_River_C";
        }
    }
}
