using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    // Town streets over water: split at the water, and keep a short river gap as a bridge.
    public static partial class CityGroundModel
    {
        private const float WaterBridgeMaxMeters = 170f;
        private const float WaterBridgeSpacingMeters = 120f;

        public static List<RoadPolyline> TrimWaterRoads(IReadOnlyList<RoadPolyline> roads, HydrologyPlan water)
        {
            if (water?.WaterClass == null)
                return roads as List<RoadPolyline> ?? new List<RoadPolyline>(roads);
            var result = new List<RoadPolyline>(roads.Count);
            var bridgeMids = new List<Vector2>();
            foreach (var road in roads)
                if (road != null && road.isOrganicRiverBridge && road.pointsXZ.Count >= 2)
                    bridgeMids.Add((road.pointsXZ[0] + road.pointsXZ[^1]) * 0.5f);
            foreach (var road in roads)
            {
                if (road == null || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                if (road.isOrganicRiverBridge || road.isShoreAccess || road.roadClass == RoadClass.Highway ||
                    IsShoreEndLink(road, water))
                {
                    result.Add(road);
                    continue;
                }

                SplitAtWater(road, water, result, bridgeMids);
            }

            return result;
        }

        private static void SplitAtWater(RoadPolyline road, HydrologyPlan water, List<RoadPolyline> result,
            List<Vector2> bridgeMids)
        {
            _ribbonMargin = Mathf.Min(road.widthMeters * 0.5f, RibbonRoadMarginMaxMeters);
            var spans = new List<(List<Vector2> Points, List<float> Y)>();
            var bridges = new List<(Vector2 A, Vector2 B)>();
            var span = new List<Vector2>();
            var spanY = new List<float>();
            var profile = road.profileY != null && road.profileY.Count == road.pointsXZ.Count
                ? road.profileY : null;
            // A shore link (58xxxx) over open water still goes whole; only streets are sampled between vertices.
            var points = road.id >= 580000 && road.id < 590000
                ? road.pointsXZ
                : SampleWetSegments(water, road.pointsXZ, ref profile);
            Vector2? bank = null;
            var riverGap = false;
            (Vector2 A, Vector2 B)? pending = null;
            for (var i = 0; i < points.Count; i++)
            {
                var point = points[i];
                var index = WetIndexAt(water, span, point);
                if (index >= 0)
                {
                    if (span.Count > 0)
                    {
                        // A gap is bridged only from a street span that stays; a lone dry point is dropped.
                        // P9 (review Q1): a street that starts at a junction on the bank has one dry point, and that point is the bank.
                        bank = span.Count >= 2 || span.Count == i ? span[^1] : null;
                        riverGap = true;
                        CloseSpan(spans, bridges, span, spanY, ref pending);
                        span = new List<Vector2>();
                        spanY = new List<float>();
                    }

                    riverGap &= water.WaterClass[index] == WorldWaterClass.River || OnRibbon(point);
                    continue;
                }

                if (span.Count == 0 && bank.HasValue)
                {
                    pending = riverGap && Vector2.Distance(bank.Value, point) <= WaterBridgeMaxMeters
                        ? (bank.Value, point) : null;
                    bank = null;
                }

                span.Add(point);
                if (profile != null)
                    spanY.Add(profile[i]);
            }

            if (span.Count == 1 && pending.HasValue)
                bridges.Add(pending.Value); // P9: a street that ends at a junction on the far bank still lands its bridge
            CloseSpan(spans, bridges, span, spanY, ref pending);
            for (var s = 0; s < spans.Count; s++)
                result.Add(SpanCopy(road, s, spans.Count, spans[s].Points, profile != null ? spans[s].Y : null));
            for (var b = 0; b < bridges.Count; b++)
                AddBridge(road, road.id + (spans.Count + b) * 100000, bridges[b], result, bridgeMids);
        }

        // Only a road actually over water is split; the dry bank is a street, not a gap.
        private static int WetIndexAt(HydrologyPlan water, List<Vector2> span, Vector2 point)
        {
            var index = IndexAt(water, point);
            if (IsWaterCell(water, index) || OnRibbon(point))
                return index;
            if (span.Count == 0)
                return -1;
            index = IndexAt(water, (span[^1] + point) * 0.5f);
            return IsWaterCell(water, index) || OnRibbon((span[^1] + point) * 0.5f) ? index : -1;
        }

        /// <summary>P15 R11: a straight street can jump a pool narrower than its vertex spacing. A segment with
        /// any wet half-cell sample gets every sample, so both banks keep a dry point to bridge or end from.</summary>
        private static List<Vector2> SampleWetSegments(HydrologyPlan water, List<Vector2> points, ref List<float> profile)
        {
            var step = water.CellSizeMeters * 0.5f;
            var dense = new List<Vector2>(points.Count);
            var denseY = profile == null ? null : new List<float>(points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                if (i > 0)
                    AddWetSegmentSamples(water, points[i - 1], points[i], profile?[i - 1] ?? 0f, profile?[i] ?? 0f,
                        step, dense, denseY);
                dense.Add(points[i]);
                denseY?.Add(profile[i]);
            }

            if (denseY != null)
                profile = denseY;
            return dense;
        }

        private static void AddWetSegmentSamples(HydrologyPlan water, Vector2 a, Vector2 b, float ya, float yb,
            float step, List<Vector2> dense, List<float> denseY)
        {
            // A segment with a wet end is already split at that vertex; only the water the vertices skip is new.
            if (IsWaterCell(water, IndexAt(water, a)) || OnRibbon(a) || IsWaterCell(water, IndexAt(water, b)) || OnRibbon(b))
                return;
            var count = Mathf.FloorToInt(Vector2.Distance(a, b) / step);
            var wet = false;
            for (var s = 1; s < count && !wet; s++)
            {
                var p = Vector2.Lerp(a, b, s / (float)count);
                wet = IsWaterCell(water, IndexAt(water, p)) || OnRibbon(p);
            }

            if (!wet)
                return;
            for (var s = 1; s < count; s++)
            {
                var t = s / (float)count;
                dense.Add(Vector2.Lerp(a, b, t));
                denseY?.Add(Mathf.Lerp(ya, yb, t));
            }
        }

        private static void CloseSpan(List<(List<Vector2> Points, List<float> Y)> spans,
            List<(Vector2 A, Vector2 B)> bridges, List<Vector2> span, List<float> spanY,
            ref (Vector2 A, Vector2 B)? pending)
        {
            if (span.Count >= 2)
            {
                spans.Add((span, spanY));
                if (pending.HasValue)
                    bridges.Add(pending.Value);
            }

            pending = null;
        }

        private static RoadPolyline SpanCopy(RoadPolyline road, int s, int count, List<Vector2> points,
            List<float> profileY) => new RoadPolyline
        {
            id = road.id + s * 100000,
            roadClass = road.roadClass,
            widthMeters = road.widthMeters,
            curvedMarkers = road.curvedMarkers,
            isOrganicRiverBridge = road.isOrganicRiverBridge,
            isOrganicHarborAccess = road.isOrganicHarborAccess,
            isShoreAccess = road.isShoreAccess,
            isDirtTrack = road.isDirtTrack,
            isRegionalConnector = road.isRegionalConnector,
            turnaroundRadiusMeters = s == count - 1 ? road.turnaroundRadiusMeters : 0f,
            pointsXZ = points,
            profileY = profileY
        };

        // R3 (P15): a street cut by a short river channel keeps its crossing; review saw paired stubs ending in water.
        private static void AddBridge(RoadPolyline road, int id, (Vector2 A, Vector2 B) span,
            List<RoadPolyline> result, List<Vector2> bridgeMids)
        {
            var mid = (span.A + span.B) * 0.5f;
            if (bridgeMids.Exists(other => Vector2.Distance(other, mid) < WaterBridgeSpacingMeters))
                return;
            bridgeMids.Add(mid);
            var bridge = new RoadPolyline
            {
                id = id, roadClass = RoadClass.Local, widthMeters = road.widthMeters, isOrganicRiverBridge = true
            };
            bridge.pointsXZ.Add(span.A);
            bridge.pointsXZ.Add(span.B);
            result.Add(bridge);
        }
    }
}
