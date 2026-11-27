using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Fits connected city road elevations to terrain with shared, level intersections.</summary>
    public static partial class PartialCityRoadProfiles
    {
        public const double MaxStationMetres = 5d;
        private const double JunctionMarginMetres = 1d;
        private const double JunctionCellMetres = 32d;
        private const double GradeMarginDegrees = 0.01d;
        private const double CurvaturePerMetre = 0.012d;
        private const int SmoothingSweeps = 96;

        public readonly struct Diagnostics
        {
            public readonly int JunctionCount;
            public readonly double MaxJunctionReachMetres;
            public readonly double BeforeSmoothingMaxPitchChangeDegrees;

            // WB-FIX 17: roads the cap removed, and over-cap roads kept only because dropping them
            // would disconnect the road graph. Ids are the RoadPolyline ids.
            public readonly IReadOnlyList<int> GradeDroppedRoads;
            public readonly IReadOnlyList<int> GradeKeptForAccessRoads;
            public readonly IReadOnlyList<int> GradeOverHardRoads;
            public readonly double StreetMaxCutMeters;
            public readonly double StreetMaxFillMeters;
            public readonly int SettleSweeps;
            public readonly double SettleThirdMeters;
            public readonly double SettleLastMeters;
            public readonly double SettleThirdSeconds;
            public readonly double SettleSeconds;

            internal Diagnostics(int junctionCount, double maxJunctionReach, double pitchChange,
                IReadOnlyList<int> gradeDroppedRoads = null,
                IReadOnlyList<int> gradeKeptForAccessRoads = null,
                double streetMaxCutMeters = 0d, double streetMaxFillMeters = 0d,
                IReadOnlyList<int> gradeOverHardRoads = null, int settleSweeps = 0,
                double settleThirdMeters = 0d, double settleLastMeters = 0d,
                double settleThirdSeconds = 0d, double settleSeconds = 0d)
            {
                JunctionCount = junctionCount;
                MaxJunctionReachMetres = maxJunctionReach;
                BeforeSmoothingMaxPitchChangeDegrees = pitchChange;
                GradeDroppedRoads = gradeDroppedRoads ?? Array.Empty<int>();
                GradeKeptForAccessRoads = gradeKeptForAccessRoads ?? Array.Empty<int>();
                GradeOverHardRoads = gradeOverHardRoads ?? Array.Empty<int>();
                StreetMaxCutMeters = streetMaxCutMeters;
                StreetMaxFillMeters = streetMaxFillMeters;
                SettleSweeps = settleSweeps;
                SettleThirdMeters = settleThirdMeters;
                SettleLastMeters = settleLastMeters;
                SettleThirdSeconds = settleThirdSeconds;
                SettleSeconds = settleSeconds;
            }
        }

        /// <summary>
        /// Samples the road graph without changing its source polylines or terrain. Returns world-space
        /// stations by road ID. A custom deck-length resolver can supply one nonnegative pavement
        /// run per station interval if the caller uses a different road deck cross-section.
        /// </summary>
        public static Dictionary<int, List<Vector3>> Solve(IReadOnlyList<RoadPolyline> roads,
            Func<Vector2, float> heightAt, Func<RoadPolyline, float> maxGradeDegrees = null,
            Func<RoadPolyline, IReadOnlyList<Vector2>, IReadOnlyList<float>> deckLengths = null,
            float maxFillMeters = float.PositiveInfinity, float maxCutMeters = float.PositiveInfinity,
            StreetGradeCap streetGradeCap = default, Func<RoadPolyline, float> streetHardPercentOverride = null,
            bool settleJunctions = false)
            => Solve(roads, heightAt, out _, maxGradeDegrees, deckLengths, maxFillMeters, maxCutMeters,
                streetGradeCap, streetHardPercentOverride, settleJunctions);

        public static Dictionary<int, List<Vector3>> Solve(IReadOnlyList<RoadPolyline> roads,
            Func<Vector2, float> heightAt, out Diagnostics diagnostics, Func<RoadPolyline, float> maxGradeDegrees = null,
            Func<RoadPolyline, IReadOnlyList<Vector2>, IReadOnlyList<float>> deckLengths = null,
            float maxFillMeters = float.PositiveInfinity, float maxCutMeters = float.PositiveInfinity,
            StreetGradeCap streetGradeCap = default, Func<RoadPolyline, float> streetHardPercentOverride = null,
            bool settleJunctions = false)
        {
            if (roads == null) throw new ArgumentNullException(nameof(roads));
            if (heightAt == null) throw new ArgumentNullException(nameof(heightAt));
            var paths = BuildSegments(roads);
            var (junctions, reach) = FindJunctions(paths);
            var graph = BuildGraph(paths, heightAt, maxGradeDegrees, deckLengths, streetGradeCap, streetHardPercentOverride);
            var balanced = BalanceCutAndFill(graph, graph.Natural);
            var solved = Smooth(graph, balanced, settleJunctions, out var sweep);
            StreetGradeReport report = null;
            if (streetGradeCap.Enabled)
            {
                // Layout pruning marks the roads it had to keep for lot access, and a lane kept
                // for its lots is held to its own cap, so it must survive the street-cap drop too.
                var keepForAccess = new HashSet<int>();
                foreach (var road in roads)
                    if (road != null && (road.isGradeKeptForAccess || road.isStreetGradeLane))
                        keepForAccess.Add(road.id);
                solved = ApplyStreetGradeCap(graph, solved, maxFillMeters, maxCutMeters, streetGradeCap,
                    keepForAccess, out report);
            }

            diagnostics = new Diagnostics(junctions, reach, MaxPitchChange(graph, solved),
                report?.Dropped, report?.KeptForAccess, report?.MaxCut ?? 0d, report?.MaxFill ?? 0d,
                report?.OverHard, sweep.Sweeps, sweep.ThirdMeters, sweep.LastMeters,
                sweep.ThirdSeconds, sweep.Seconds);
            return ExportProfiles(graph, solved, report?.DroppedSet);
        }

        private static double MaxPitchChange(ProfileGraph graph, double[] heights)
        {
            var maximum = 0d;
            foreach (var path in graph.Paths.Values)
            {
                var previous = Pitch(graph, heights, path[0], path[1]);
                for (var i = 2; i < path.Length; i++)
                {
                    var current = Pitch(graph, heights, path[i - 1], path[i]);
                    maximum = Math.Max(maximum, Math.Abs(current - previous));
                    previous = current;
                }
            }
            return maximum * 180d / Math.PI;
        }

        private static double Pitch(ProfileGraph graph, double[] heights, int from, int to) =>
            Math.Atan2(heights[to] - heights[from], (graph.Points[to] - graph.Points[from]).Length);

        private static List<Path> BuildSegments(IReadOnlyList<RoadPolyline> roads)
        {
            var paths = new List<Path>(roads.Count);
            var ids = new HashSet<int>();
            foreach (var road in roads)
            {
                if (road == null || !ids.Add(road.id) || !IsFinite(road.widthMeters) || road.widthMeters <= 0)
                    throw new ArgumentException("Expected valid roads with unique IDs and positive widths.", nameof(roads));
                if (!HasUsableSegment(road)) continue;
                paths.Add(new Path(road));
            }
            return paths;
        }

        // A repaired layout can leave a street whose endpoints coincide; grading it would only throw,
        // and a road with no length has nothing to grade.
        private static bool HasUsableSegment(RoadPolyline road)
        {
            if (road.pointsXZ == null) return false;
            for (var i = 1; i < road.pointsXZ.Count; i++)
                if ((road.pointsXZ[i] - road.pointsXZ[i - 1]).sqrMagnitude > 1e-10f) return true;
            return false;
        }

        private static ProfileGraph BuildGraph(List<Path> paths, Func<Vector2, float> heightAt,
            Func<RoadPolyline, float> maxGradeDegrees,
            Func<RoadPolyline, IReadOnlyList<Vector2>, IReadOnlyList<float>> deckLengths,
            StreetGradeCap streetGradeCap, Func<RoadPolyline, float> streetHardPercentOverride)
        {
            var graph = new ProfileGraph(heightAt);
            foreach (var path in paths)
            {
                var stations = SamplePath(path);
                var road = path.Road;
                if (stations.Count < 2)
                    throw new ArgumentException($"Road {road.id} has no usable emitted stations.");
                var grade = maxGradeDegrees?.Invoke(road) ?? DefaultGrade(road.roadClass);
                if (!IsFinite(grade) || grade <= 0f || grade >= 90f)
                    throw new ArgumentOutOfRangeException(nameof(maxGradeDegrees), "Road grade must be between 0 and 90 degrees.");
                var slope = Math.Tan(Math.Max(0d, grade - GradeMarginDegrees) * Math.PI / 180d);
                var hardPercent = streetGradeCap.Enabled
                    ? streetHardPercentOverride?.Invoke(road) ?? streetGradeCap.HardPercent
                    : 0f;
                if (hardPercent <= 0f) hardPercent = streetGradeCap.HardPercent;
                var hardSlope = streetGradeCap.Enabled ? Math.Max(0d, hardPercent * 0.01d) : 0d;
                var points = ExportPoints(stations);
                var lengths = deckLengths == null ? DeckRuns(road, points) : deckLengths(road, points);
                if (lengths != null && lengths.Count != stations.Count - 1)
                    throw new ArgumentException("Expected a deck length for every road station interval.", nameof(deckLengths));
                graph.AddPath(path, stations, lengths, slope, hardSlope);
            }
            return graph;
        }

        private static List<Vector2> ExportPoints(List<Station> stations)
        {
            var result = new List<Vector2>(stations.Count);
            foreach (var station in stations) result.Add(station.Point.Vector);
            return result;
        }

        private static float[] DeckRuns(RoadPolyline road, IReadOnlyList<Vector2> points)
        {
            var sections = new (Vector2 Left, Vector2 Right)[points.Count];
            var outgoing = (points[1] - points[0]).normalized;
            for (var i = 0; i < points.Count; i++)
            {
                var incoming = outgoing;
                if (i + 1 < points.Count) outgoing = (points[i + 1] - points[i]).normalized;
                var scale = road.widthMeters / (2f * Math.Max(0.5f, 1f + Vector2.Dot(incoming, outgoing)));
                var side = new Vector2(-incoming.y - outgoing.y, incoming.x + outgoing.x) * scale;
                sections[i] = (points[i] + side, points[i] - side);
            }
            var result = new float[points.Count - 1];
            for (var i = 0; i < result.Length; i++)
            {
                var a = sections[i];
                var b = sections[i + 1];
                result[i] = Math.Min(PerpendicularRun(a, b.Left), PerpendicularRun(b, a.Right));
            }
            return result;
        }

        private static float PerpendicularRun((Vector2 Left, Vector2 Right) section, Vector2 point)
        {
            var tangent = (section.Right - section.Left).normalized;
            var offset = point - section.Left;
            return Math.Abs(tangent.x * offset.y - tangent.y * offset.x);
        }

        private static Dictionary<int, List<Vector3>> ExportProfiles(ProfileGraph graph, double[] heights,
            HashSet<int> dropped = null)
        {
            var profiles = new Dictionary<int, List<Vector3>>();
            foreach (var path in graph.Paths)
            {
                if (dropped != null && dropped.Contains(path.Key)) continue;
                var points = new List<Vector3>(path.Value.Length);
                foreach (var index in path.Value)
                {
                    var point = graph.Points[index].Vector;
                    points.Add(new Vector3(point.x, (float)heights[index], point.y));
                }
                profiles.Add(path.Key, points);
            }
            return profiles;
        }

        private static float DefaultGrade(RoadClass roadClass) => roadClass switch
        {
            RoadClass.Local => 8f,
            RoadClass.Arterial => 10f,
            _ => throw new ArgumentException("Non-city roads require an explicit grade limit.", nameof(roadClass))
        };

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private sealed class ProfileGraph
        {
            private readonly Func<Vector2, float> _heightAt;
            private readonly Dictionary<Point, int> _nodeIds = new();
            public readonly List<Point> Points = new();
            public readonly List<double> Natural = new();
            public readonly List<List<Edge>> Neighbors = new();
            public readonly Dictionary<int, int[]> Paths = new();
            public readonly Dictionary<int, double> PathHardSlope = new();

            public ProfileGraph(Func<Vector2, float> heightAt) => _heightAt = heightAt;

            public void AddPath(Path path, List<Station> stations, IReadOnlyList<float> deckLengths,
                double slope, double hardSlope)
            {
                var nodes = new int[stations.Count];
                for (var i = 0; i < nodes.Length; i++)
                    nodes[i] = GetNode(stations[i].Point);
                Paths.Add(path.Road.id, nodes);
                PathHardSlope[path.Road.id] = hardSlope;

                var flatIndex = 0;
                for (var i = 1; i < nodes.Length; i++)
                {
                    var a = stations[i - 1];
                    var b = stations[i];
                    while (flatIndex < path.Flats.Count && path.Flats[flatIndex].End < b.Metres - 1e-7)
                        flatIndex++;
                    var flat = flatIndex < path.Flats.Count && path.Flats[flatIndex].Start <= a.Metres + 1e-7;
                    var distance = (Points[nodes[i]] - Points[nodes[i - 1]]).Length;
                    if (deckLengths != null) distance = CheckDeckLength(distance, deckLengths[i - 1]);
                    var limit = flat ? 0d : slope * distance;
                    var hardLimit = flat ? 0d : hardSlope * distance;
                    Neighbors[nodes[i - 1]].Add(new Edge(nodes[i], limit, hardLimit, distance));
                    Neighbors[nodes[i]].Add(new Edge(nodes[i - 1], limit, hardLimit, distance));
                }
            }

            private int GetNode(Point point)
            {
                if (_nodeIds.TryGetValue(point, out var node)) return node;
                var height = _heightAt(point.Vector);
                if (!IsFinite(height)) throw new InvalidOperationException("Road terrain height is nonfinite.");
                node = Points.Count;
                _nodeIds.Add(point, node);
                Points.Add(point);
                Natural.Add(height);
                Neighbors.Add(new List<Edge>());
                return node;
            }

            private static double CheckDeckLength(double centreline, float deck)
            {
                if (!IsFinite(deck) || deck < 0f)
                    throw new ArgumentOutOfRangeException(nameof(deck), "Deck length must be finite and nonnegative.");
                return Math.Min(centreline, deck);
            }
        }

        private readonly struct Edge
        {
            public readonly int Node;
            public readonly double Limit;
            public readonly double HardLimit;
            public readonly double Length;

            public Edge(int node, double limit, double hardLimit, double length)
            {
                Node = node;
                Limit = limit;
                HardLimit = hardLimit;
                Length = length;
            }
        }
    }
}
