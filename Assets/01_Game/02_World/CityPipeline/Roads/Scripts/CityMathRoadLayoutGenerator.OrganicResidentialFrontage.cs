using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Subdivides the street verge into frontage parcels with shared side boundaries.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const int OrganicCollectorFrontageRow = 101;
        private const int OrganicTurnaroundFrontageRow = 102;
        private const int OrganicStreetEndFrontageRow = 103;
        private const int OrganicSpineFrontageRow = 104;
        private const int OrganicEdgeFrontageRow = 105;
        private const float ResidentialParcelDepth = 40f;

        private static void AddOrganicResidentialFrontages(
            OrganicStreetLayout streets, CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved,
            float width, float setback, OrganicRow[] spine)
        {
            var half = new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters);
            if (Mathf.Min(half.x, half.y) < 120f)
                return;

            var bounds = new Rect(layout.centerXZ - half, half * 2f);
            var collectorIndex = 0;
            var turnaroundIndex = 0;
            foreach (var road in streets.DetailStreets)
            {
                if (road.turnaroundRadiusMeters > 0f)
                    AddTurnaroundFrontages(streets, bounds, road, width, setback, ref turnaroundIndex);
                else if (road.pointsXZ.Count > 4)
                    AddCollectorFrontages(streets, bounds, road, width, setback, ref collectorIndex);
            }

            AddOuterRowFrontages(streets, spine, bounds, width, setback);
            AddStreetEndFrontages(streets, layout, resolved, bounds, width, setback);
            AddSpineFrontages(streets, spine, bounds, width, setback);
        }

        private static void AddOuterRowFrontages(OrganicStreetLayout streets, OrganicRow[] rows,
            Rect bounds, float width, float setback)
        {
            var index = 0;
            var approachClearance = Mathf.Max(16f, width * 1.8f);
            AddOuterRowFrontage(streets, bounds, rows[0], width, setback, approachClearance, south: true, ref index);
            AddOuterRowFrontage(streets, bounds, rows[^1], width, setback, approachClearance, south: false, ref index);
        }

        private static void AddOuterRowFrontage(OrganicStreetLayout streets, Rect bounds, OrganicRow row,
            float width, float setback, float approachClearance, bool south, ref int index)
        {
            var direction = south ? -1f : 1f;
            var west = row.Point(row.West + width);
            var east = row.Point(row.East - width);
            var westApproach = row.Point(row.Main - approachClearance);
            var eastApproach = row.Point(row.Main + approachClearance);

            if (westApproach.x - west.x >= 24f)
                AddOuterFrontageSpan(streets, bounds, west, westApproach, direction, width, setback, ref index);
            if (east.x - eastApproach.x >= 24f)
                AddOuterFrontageSpan(streets, bounds, eastApproach, east, direction, width, setback, ref index);
        }

        private static void AddOuterFrontageSpan(OrganicStreetLayout streets, Rect bounds,
            Vector2 start, Vector2 end, float direction, float width, float setback, ref int index)
        {
            var tangent = (end - start).normalized;
            var normal = new Vector2(-tangent.y, tangent.x) * direction;
            var count = Mathf.Clamp(Mathf.RoundToInt(Vector2.Distance(start, end) / 32f), 1, 128);
            for (var i = 0; i < count; i++)
            {
                var a = Vector2.Lerp(start, end, i / (float)count);
                var b = Vector2.Lerp(start, end, (i + 1) / (float)count);
                if (direction < 0f)
                    (a, b) = (b, a);

                TryAddStreetSideParcel(streets, bounds, a, b, normal, normal,
                    width, setback, OrganicEdgeFrontageRow, ref index);
            }
        }

        private static void AddSpineFrontages(OrganicStreetLayout streets, OrganicRow[] spine,
            Rect bounds, float width, float setback)
        {
            var index = 0;
            for (var i = 1; i < spine.Length; i++)
            {
                var start = spine[i - 1].Point(spine[i - 1].Main);
                var end = spine[i].Point(spine[i].Main);
                var direction = (end - start).normalized;
                var buffer = Mathf.Max(width * 2f, 18f);
                if (Vector2.Distance(start, end) - buffer * 2f < 24f)
                    continue;

                AddStraightFrontageRow(streets, bounds, start + direction * buffer, end - direction * buffer,
                    width, setback, OrganicSpineFrontageRow, ref index, minimumDepth: 16f);
            }
        }

        private static void AddStreetEndFrontages(OrganicStreetLayout streets, CityMathRoadLayout layout,
            CityMathRoadLayoutResolved resolved, Rect bounds, float width, float setback)
        {
            var anchors = ResolveOrganicApproachAnchors(layout, resolved);
            var ends = CollectCulDeSacCandidates(streets, new HashSet<Vector2>());
            var index = 0;
            foreach (var (end, inward) in ends)
            {
                var length = Vector2.Distance(inward, end);
                var outerBuffer = anchors.Contains(end) ? Mathf.Max(width * 3f, 24f) : 0f;
                var innerBuffer = Mathf.Max(width * 2.5f, 20f);
                var usable = length - innerBuffer - outerBuffer;
                if (usable < 24f)
                    continue;

                var direction = (end - inward) / length;
                var start = inward + direction * innerBuffer;
                var finish = end - direction * outerBuffer;
                AddStraightFrontageRow(streets, bounds, start, finish, width, setback,
                    OrganicStreetEndFrontageRow, ref index);
            }
        }

        private static void AddStraightFrontageRow(OrganicStreetLayout streets, Rect bounds, Vector2 start,
            Vector2 end, float width, float setback, int row, ref int index, float minimumDepth = 24f)
        {
            var normal = new Vector2(start.y - end.y, end.x - start.x).normalized;
            var divisions = Mathf.Clamp(Mathf.RoundToInt(Vector2.Distance(start, end) / 30f), 1, 12);
            for (var i = 0; i < divisions; i++)
            {
                var a = Vector2.Lerp(start, end, i / (float)divisions);
                var b = Vector2.Lerp(start, end, (i + 1) / (float)divisions);
                TryAddStreetSideParcel(streets, bounds, a, b, normal, normal,
                    width, setback, row, ref index, minimumDepth);
                TryAddStreetSideParcel(streets, bounds, b, a, -normal, -normal,
                    width, setback, row, ref index, minimumDepth);
            }
        }

        private static void AddTurnaroundFrontages(
            OrganicStreetLayout streets, Rect bounds, RoadPolyline road, float width, float setback, ref int index)
        {
            var end = road.pointsXZ[^1];
            var forward = (end - road.pointsXZ[^2]).normalized;
            var side = new Vector2(-forward.y, forward.x);
            var sidewalk = Mathf.Max(width * 0.25f, setback - width * 0.5f);
            var near = (road.turnaroundRadiusMeters + sidewalk) / Mathf.Cos(32.5f * Mathf.Deg2Rad);
            var stemAngle = 180f - Mathf.Asin(Mathf.Clamp01(setback / near)) * Mathf.Rad2Deg;
            const int parcelCount = 5;
            for (var i = 0; i < parcelCount; i++)
            {
                var a = TurnaroundRay(forward, side, Mathf.Lerp(-stemAngle, stemAngle, i / (float)parcelCount) * Mathf.Deg2Rad);
                var b = TurnaroundRay(forward, side, Mathf.Lerp(-stemAngle, stemAngle, (i + 1) / (float)parcelCount) * Mathf.Deg2Rad);
                var outline = new List<Vector2>
                {
                    end + b * near, end + b * (near + ResidentialParcelDepth),
                    end + a * (near + ResidentialParcelDepth), end + a * near
                };
                if (TryAddOrganicResidentialFrontage(streets, bounds, outline, width, OrganicTurnaroundFrontageRow, ref index))
                    continue;

                const float shallowDepth = 25f;
                outline[1] = end + b * (near + shallowDepth);
                outline[2] = end + a * (near + shallowDepth);
                TryAddOrganicResidentialFrontage(streets, bounds, outline, width, OrganicTurnaroundFrontageRow, ref index);
            }
        }

        private static Vector2 TurnaroundRay(Vector2 forward, Vector2 side, float angle) =>
            forward * Mathf.Cos(angle) + side * Mathf.Sin(angle);

        private static void AddCollectorFrontages(
            OrganicStreetLayout streets, Rect bounds, RoadPolyline road, float width, float setback, ref int index)
        {
            var points = road.pointsXZ;
            var stations = new List<Vector2>();
            var normals = new List<Vector2>();
            SampleCollectorStations(points, stations, normals);
            for (var i = 1; i < stations.Count; i++)
            {
                AddCollectorParcel(streets, bounds, stations, normals, i, width, setback, 1f, ref index);
                AddCollectorParcel(streets, bounds, stations, normals, i, width, setback, -1f, ref index);
            }
        }

        private static void SampleCollectorStations(
            List<Vector2> points, List<Vector2> stations, List<Vector2> normals)
        {
            var last = points.Count - 2;
            var distances = new float[last + 1];
            for (var i = 2; i <= last; i++)
                distances[i] = distances[i - 1] + Vector2.Distance(points[i - 1], points[i]);

            var span = distances[last];
            var count = Mathf.Max(1, Mathf.RoundToInt(span / 30f));
            var segment = 2;
            for (var i = 0; i <= count; i++)
            {
                var distance = span * i / count;
                while (segment < last && distances[segment] < distance)
                    segment++;

                var t = Mathf.InverseLerp(distances[segment - 1], distances[segment], distance);
                stations.Add(Vector2.Lerp(points[segment - 1], points[segment], t));
                normals.Add(Vector2.Lerp(CollectorNormal(points, segment - 1), CollectorNormal(points, segment), t));
            }
        }

        private static Vector2 CollectorNormal(List<Vector2> points, int index)
        {
            var incoming = (points[index] - points[index - 1]).normalized;
            var outgoing = (points[index + 1] - points[index]).normalized;
            var normal = new Vector2(-incoming.y - outgoing.y, incoming.x + outgoing.x).normalized;
            var projection = Mathf.Max(0.75f, Vector2.Dot(normal, new Vector2(-incoming.y, incoming.x)));
            return normal / projection;
        }

        private static void AddCollectorParcel(OrganicStreetLayout streets, Rect bounds, List<Vector2> stations,
            List<Vector2> normals, int i, float width, float setback, float side, ref int index)
        {
            var first = side > 0f ? i - 1 : i;
            var last = side > 0f ? i : i - 1;
            TryAddStreetSideParcel(streets, bounds, stations[first], stations[last],
                normals[first] * side, normals[last] * side, width, setback,
                OrganicCollectorFrontageRow, ref index, minimumDepth: 20f);
        }

        private static void TryAddStreetSideParcel(OrganicStreetLayout streets, Rect bounds,
            Vector2 a, Vector2 b, Vector2 normalA, Vector2 normalB, float width, float setback, int row, ref int index,
            float minimumDepth = 24f)
        {
            var frontA = a + normalA * setback;
            var frontB = b + normalB * setback;
            var outline = new List<Vector2>
            {
                frontA, frontA + normalA * ResidentialParcelDepth,
                frontB + normalB * ResidentialParcelDepth, frontB
            };
            if (TryAddOrganicResidentialFrontage(streets, bounds, outline, width, row, ref index))
                return;

            // Retain the shared boundary where a full-depth yard would cross an existing block.
            outline[1] = frontA + normalA * minimumDepth;
            outline[2] = frontB + normalB * minimumDepth;
            TryAddOrganicResidentialFrontage(streets, bounds, outline, width, row, ref index);
        }

        private static bool TryAddOrganicResidentialFrontage(OrganicStreetLayout streets, Rect bounds,
            List<Vector2> outline, float width, int row, ref int index)
        {
            if (!OrganicResidentialFrontageIsClear(streets, bounds, outline, width * 0.5f))
                return false;

            var block = new OrganicStreetBlock(index++, row, outline) { IsResidentialFrontage = true };
            for (var i = 0; i < 3; i++)
                block.OpenEdges.Add((outline[i], outline[i + 1]));
            streets.Blocks.Add(block);
            return true;
        }

        private static bool OrganicResidentialFrontageIsClear(
            OrganicStreetLayout streets, Rect bounds, List<Vector2> outline, float roadClearance)
        {
            var box = CityNamedAreaPolygonUtility.ComputeBounds(outline);
            if (box.width < 20f || box.height < 20f || CityNamedAreaPolygonUtility.ComputePolygonArea(outline) <= 400f)
                return false;

            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                var c = outline[(i + 2) % outline.Count];
                if (!bounds.Contains(a) || OrganicCross(b - a, c - b) >= -0.01f ||
                    !OrganicFrontageEdgeClearsRoads(streets, a, b, roadClearance))
                    return false;
            }

            foreach (var block in streets.Blocks)
                if (box.Overlaps(CityNamedAreaPolygonUtility.ComputeBounds(block.Outline)) &&
                    !HasFrontageSeparatingEdge(outline, block.Outline) &&
                    !HasFrontageSeparatingEdge(block.Outline, outline))
                    return false;
            return true;
        }

        private static bool OrganicFrontageEdgeClearsRoads(OrganicStreetLayout streets,
            Vector2 a, Vector2 b, float clearance)
        {
            // Allow contact with the road reserve, within tolerance for the polyline offset.
            var tolerance = Mathf.Max(0.01f, clearance - 0.06f);
            foreach (var (start, end) in streets.Streets)
                if (OrganicSegmentsTooClose(a, b, start, end, tolerance))
                    return false;

            foreach (var road in streets.DetailStreets)
                if (!OrganicSegmentClearOfRoad(road, a, b, tolerance))
                    return false;
            return true;
        }

        private static bool HasFrontageSeparatingEdge(List<Vector2> outline, List<Vector2> other)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var start = outline[i];
                var edge = (outline[(i + 1) % outline.Count] - start).normalized;
                if (FrontagePolygonIsOutside(start, edge, other))
                    return true;
            }
            return false;
        }

        private static bool FrontagePolygonIsOutside(Vector2 start, Vector2 edge, List<Vector2> polygon)
        {
            foreach (var vertex in polygon)
                if (OrganicCross(edge, vertex - start) < -0.02f)
                    return false;
            return true;
        }
    }
}
