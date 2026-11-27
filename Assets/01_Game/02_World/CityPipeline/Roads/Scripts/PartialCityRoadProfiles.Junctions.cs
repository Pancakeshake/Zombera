using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Junction intersections, level approaches and station sampling in XZ.
    public static partial class PartialCityRoadProfiles
    {
        private static (int Count, double Reach) FindJunctions(List<Path> paths)
        {
            var junctions = new Dictionary<Point, Junction>();
            var cells = new Dictionary<(int, int), List<Segment>>();
            foreach (var path in paths)
            foreach (var segment in path.Segments)
                FindSegmentJunctions(segment, cells, junctions);

            var reach = 0d;
            foreach (var junction in junctions.Values)
            {
                reach = Math.Max(reach, junction.Radius);
                foreach (var entry in junction.Stations)
                    entry.Key.Junctions.Add(new JunctionStation(entry.Value.Station, junction.Radius, entry.Value.Point));
            }
            return (junctions.Count, reach);
        }

        private static void FindSegmentJunctions(Segment segment, Dictionary<(int, int), List<Segment>> cells,
            Dictionary<Point, Junction> junctions)
        {
            var seen = new HashSet<Segment>();
            var minX = Cell(Math.Min(segment.A.X, segment.B.X));
            var maxX = Cell(Math.Max(segment.A.X, segment.B.X));
            var minZ = Cell(Math.Min(segment.A.Z, segment.B.Z));
            var maxZ = Cell(Math.Max(segment.A.Z, segment.B.Z));
            for (var x = minX; x <= maxX; x++)
            for (var z = minZ; z <= maxZ; z++)
                CheckCell((x, z), segment, seen, cells, junctions);
        }

        private static int Cell(double value) => (int)Math.Floor(value / JunctionCellMetres);

        private static void CheckCell((int, int) key, Segment segment, HashSet<Segment> seen,
            Dictionary<(int, int), List<Segment>> cells, Dictionary<Point, Junction> junctions)
        {
            if (!cells.TryGetValue(key, out var candidates))
                cells.Add(key, candidates = new List<Segment>());
            foreach (var other in candidates)
            {
                if (other.Path != segment.Path && seen.Add(other))
                    RecordIntersections(other, segment, junctions);
            }
            candidates.Add(segment);
        }

        private static void RecordIntersections(Segment first, Segment second, Dictionary<Point, Junction> junctions)
        {
            var offset = second.A - first.A;
            var determinant = Point.Cross(first.Delta, second.Delta);
            if (Math.Abs(determinant) > 1e-9)
            {
                var a = Point.Cross(offset, second.Delta) / determinant;
                var b = Point.Cross(offset, first.Delta) / determinant;
                if (a >= -1e-8 && a <= 1d + 1e-8 && b >= -1e-8 && b <= 1d + 1e-8)
                    AddJunction(first, second, ClampFraction(a), ClampFraction(b), determinant, junctions);
                return;
            }
            if (Math.Abs(Point.Cross(first.Delta, offset)) > 1e-7) return;
            RecordSharedEndpoint(first.A, first, second, junctions);
            RecordSharedEndpoint(first.B, first, second, junctions);
            RecordSharedEndpoint(second.A, first, second, junctions);
            RecordSharedEndpoint(second.B, first, second, junctions);
        }

        private static void RecordSharedEndpoint(Point point, Segment first, Segment second,
            Dictionary<Point, Junction> junctions)
        {
            var a = first.Project(point);
            var b = second.Project(point);
            if (a >= -1e-8 && a <= 1d + 1e-8 && b >= -1e-8 && b <= 1d + 1e-8)
                AddJunction(first, second, ClampFraction(a), ClampFraction(b), 0d, junctions);
        }

        private static double ClampFraction(double value) => Math.Min(1d, Math.Max(0d, value));

        private static void AddJunction(Segment first, Segment second, double a, double b, double determinant,
            Dictionary<Point, Junction> junctions)
        {
            var point = first.At(a).Rounded;
            if (!junctions.TryGetValue(point, out var junction))
                junctions.Add(point, junction = new Junction());
            var sine = Math.Abs(determinant) / (first.Length * second.Length);
            var width = Math.Max(first.Path.Road.widthMeters, second.Path.Road.widthMeters);
            var reach = width * 0.5d / (sine > 1e-5 ? sine : 1d);
            junction.Radius = Math.Max(junction.Radius, reach + JunctionMarginMetres);
            junction.Stations[first.Path] = (first.Start + a * first.Length, point);
            junction.Stations[second.Path] = (second.Start + b * second.Length, point);
        }

        private static List<Station> SamplePath(Path path)
        {
            var knots = new SortedDictionary<double, Point>();
            foreach (var segment in path.Segments) knots[segment.Start] = segment.A.Rounded;
            knots[path.Length] = path.Segments[path.Segments.Count - 1].B.Rounded;
            AddJunctionKnots(path, knots);

            var result = new List<Station>();
            var segmentIndex = 0;
            var previous = 0d;
            foreach (var knot in knots)
            {
                var steps = Math.Max(1, (int)Math.Ceiling((knot.Key - previous) / MaxStationMetres));
                for (var i = 1; i < steps; i++)
                {
                    var metres = previous + (knot.Key - previous) * i / steps;
                    AddStation(result, metres, PointAt(path, metres, ref segmentIndex));
                }
                AddStation(result, knot.Key, knot.Value);
                previous = knot.Key;
            }
            return result;
        }

        private static void AddJunctionKnots(Path path, SortedDictionary<double, Point> knots)
        {
            var segmentIndex = 0;
            path.Junctions.Sort((a, b) => a.Station.CompareTo(b.Station));
            foreach (var junction in path.Junctions)
            {
                var start = Math.Max(0d, junction.Station - junction.Radius);
                var end = Math.Min(path.Length, junction.Station + junction.Radius);
                path.Flats.Add((start, end));
                if (!knots.ContainsKey(start)) knots[start] = PointAt(path, start, ref segmentIndex);
                if (!knots.ContainsKey(end)) knots[end] = PointAt(path, end, ref segmentIndex);
                knots[junction.Station] = junction.Point;
            }
            path.Flats.Sort((a, b) => a.Start.CompareTo(b.Start));
            MergeFlats(path.Flats);
        }

        private static void MergeFlats(List<(double Start, double End)> flats)
        {
            if (flats.Count == 0) return;
            var write = 0;
            for (var i = 1; i < flats.Count; i++)
            {
                var current = flats[write];
                var next = flats[i];
                if (next.Start <= current.End + 1e-7) flats[write] = (current.Start, Math.Max(current.End, next.End));
                else flats[++write] = next;
            }
            flats.RemoveRange(write + 1, flats.Count - write - 1);
        }

        private static Point PointAt(Path path, double metres, ref int index)
        {
            while (index > 0 && path.Segments[index].Start > metres) index--;
            while (index + 1 < path.Segments.Count && path.Segments[index + 1].Start < metres) index++;
            var segment = path.Segments[index];
            return segment.At((metres - segment.Start) / segment.Length).Rounded;
        }

        private static void AddStation(List<Station> stations, double metres, Point point)
        {
            if (stations.Count == 0 || !stations[stations.Count - 1].Point.Vector.Equals(point.Vector))
                stations.Add(new Station(metres, point));
        }

        private sealed class Path
        {
            public readonly RoadPolyline Road;
            public readonly List<Segment> Segments = new();
            public readonly List<JunctionStation> Junctions = new();
            public readonly List<(double Start, double End)> Flats = new();
            public readonly double Length;

            public Path(RoadPolyline road)
            {
                Road = road;
                if (road.pointsXZ == null || road.pointsXZ.Count < 2)
                    throw new ArgumentException($"Road {road.id} needs at least two points.");
                var previous = ToPoint(road.pointsXZ[0]);
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var point = ToPoint(road.pointsXZ[i]);
                    var segment = new Segment(this, previous, point, Length);
                    if (segment.Length <= 1e-5) continue;
                    Segments.Add(segment);
                    Length += segment.Length;
                    previous = point;
                }
                if (Segments.Count == 0)
                    throw new ArgumentException($"Road {road.id} has no usable segments.");
            }

            private static Point ToPoint(Vector2 point)
            {
                if (!IsFinite(point.x) || !IsFinite(point.y))
                    throw new ArgumentException("Road positions must be finite.");
                return new Point(point.x, point.y);
            }
        }

        private sealed class Segment
        {
            public readonly Path Path;
            public readonly Point A;
            public readonly Point B;
            public readonly Point Delta;
            public readonly double Length;
            public readonly double Start;

            public Segment(Path path, Point a, Point b, double start)
            {
                Path = path;
                A = a;
                B = b;
                Delta = b - a;
                Length = Delta.Length;
                Start = start;
            }

            public Point At(double fraction) => new(A.X + Delta.X * fraction, A.Z + Delta.Z * fraction);

            public double Project(Point point)
            {
                var offset = point - A;
                return (offset.X * Delta.X + offset.Z * Delta.Z) / (Length * Length);
            }
        }

        private sealed class Junction
        {
            public readonly Dictionary<Path, (double Station, Point Point)> Stations = new();
            public double Radius;
        }

        private readonly struct JunctionStation
        {
            public readonly double Station;
            public readonly double Radius;
            public readonly Point Point;

            public JunctionStation(double station, double radius, Point point)
            {
                Station = station;
                Radius = radius;
                Point = point;
            }
        }

        private readonly struct Station
        {
            public readonly double Metres;
            public readonly Point Point;

            public Station(double metres, Point point)
            {
                Metres = metres;
                Point = point;
            }
        }

        private readonly struct Point : IEquatable<Point>
        {
            public readonly double X;
            public readonly double Z;

            public Point(double x, double z)
            {
                X = x;
                Z = z;
            }

            public Vector2 Vector => new((float)X, (float)Z);
            public Point Rounded => new(Math.Round(X, 5), Math.Round(Z, 5));
            public double Length => Math.Sqrt(X * X + Z * Z);
            public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Z - b.Z);
            public static double Cross(Point a, Point b) => a.X * b.Z - a.Z * b.X;
            public bool Equals(Point other) => X.Equals(other.X) && Z.Equals(other.Z);
            public override bool Equals(object other) => other is Point point && Equals(point);
            public override int GetHashCode() => HashCode.Combine(X, Z);
        }
    }
}
