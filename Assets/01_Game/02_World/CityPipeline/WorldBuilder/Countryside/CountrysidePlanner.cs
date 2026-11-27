using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Pure countryside planner: raw fine arrays in, coarse plan out.</summary>
    public static partial class CountrysidePlanner
    {
        public static CountrysidePlan Plan(CountrysideInput input, CountrysideSettings settings)
        {
            if (input == null || input.Width < 1 || input.Height < 1 || input.Heights == null ||
                input.Heights.Length < input.Width * input.Height)
                return new CountrysidePlan();
            if (settings == null)
                settings = new CountrysideSettings();

            var context = new Context(input, settings);
            BuildTerrain(context);
            BuildRoads(context);
            PlaceFarmsteads(context);
            BuildTerritories(context);
            BuildFields(context);
            BuildBoundaries(context);
            BuildTracks(context);
            PlaceHouses(context);
            FinishStats(context);
            return context.Plan;
        }

        private sealed class Context
        {
            public readonly CountrysideInput In;
            public readonly CountrysideSettings Set;
            public readonly int Scale;
            public readonly int Cw;
            public readonly int Ch;
            public readonly float Cell;
            public readonly float[] H;
            public readonly float[] Slope;
            public readonly bool[] IsWater;
            public readonly bool[] IsSettled;
            public readonly bool[] Floodplain;
            public readonly bool[] Blocked;
            public readonly bool[] Eligible;
            public readonly bool[] RoadCell;
            public readonly bool[] YardCell;
            public readonly byte[] Cover;
            public readonly float[] TownDist;
            public readonly float[] WaterDist;
            public readonly int[] FarmOf;
            public readonly int[] FieldOf;
            public readonly long[] FieldKey;
            public readonly byte[] Use;
            public readonly List<CountrysideRoad> Roads = new List<CountrysideRoad>();
            public readonly List<Segment> Segments = new List<Segment>();
            public readonly List<int>[] Buckets;
            public readonly int BucketW;
            public readonly int BucketH;
            public readonly float BucketSize = 200f;
            public readonly List<Farm> Farms = new List<Farm>();
            public readonly List<Edge> Edges = new List<Edge>();
            public readonly CountrysidePlan Plan;
            public int FarmSample;
            public int HouseSample;

            public Context(CountrysideInput input, CountrysideSettings settings)
            {
                In = input;
                Set = settings;
                var fine = input.CellSize > 0.01f ? input.CellSize : 15f;
                var coarse = settings.CoarseCellMeters > fine ? settings.CoarseCellMeters : fine;
                Scale = Mathf.Max(1, Mathf.RoundToInt(coarse / fine));
                Cell = Scale * fine;
                Cw = Mathf.Max(1, (input.Width + Scale - 1) / Scale);
                Ch = Mathf.Max(1, (input.Height + Scale - 1) / Scale);

                var count = Cw * Ch;
                H = new float[count];
                Slope = new float[count];
                IsWater = new bool[count];
                IsSettled = new bool[count];
                Floodplain = new bool[count];
                Blocked = new bool[count];
                Eligible = new bool[count];
                RoadCell = new bool[count];
                YardCell = new bool[count];
                Cover = new byte[count];
                TownDist = new float[count];
                WaterDist = new float[count];
                FarmOf = new int[count];
                FieldOf = new int[count];
                FieldKey = new long[count];
                for (var i = 0; i < count; i++)
                {
                    FarmOf[i] = -1;
                    FieldOf[i] = -1;
                }

                BucketW = Mathf.Max(1, Mathf.CeilToInt(input.Width * fine / BucketSize) + 2);
                BucketH = Mathf.Max(1, Mathf.CeilToInt(input.Height * fine / BucketSize) + 2);
                Buckets = new List<int>[BucketW * BucketH];
                for (var i = 0; i < Buckets.Length; i++)
                    Buckets[i] = new List<int>();

                Plan = new CountrysidePlan
                {
                    Seed = input.Seed,
                    Width = Cw,
                    Height = Ch,
                    CellSizeMeters = Cell,
                    OriginXZ = input.OriginXZ
                };
                Use = new byte[count];
                Plan.Use = Use;
            }
        }

        private sealed class Segment
        {
            public int RoadId;
            public int Rank;
            public float HalfWidth;
            public Vector2 A;
            public Vector2 B;
        }

        private sealed class Farm
        {
            public int Id;
            public int RoadId;
            public Vector2 RoadPoint;
            public Vector2 Center;
            public Vector2 U;
            public Vector2 V;
            public float YawDeg;
            public Vector2[] Lane;
            public List<CountrysideBuilding> Buildings;
            public List<int> YardCells;
            public float FieldWidth;
            public float FieldDepth;
            public int Cells;
            public float MeanSlope;
            public float GradX;
            public float GradZ;
            public bool HasOrchard;
        }

        private struct Edge
        {
            public int Orientation;
            public int Line;
            public int Start;
            public int End;
            public byte Kind;
            public int PairLow;
            public int PairHigh;
        }

        private static void FinishStats(Context context)
        {
            var stats = context.Plan.Stats;
            stats.Farmsteads = context.Plan.Farmsteads.Count;
            stats.Fields = context.Plan.Fields.Count;
            foreach (var field in context.Plan.Fields)
            {
                switch (field.Use)
                {
                    case CountrysideUse.Arable:
                        stats.Arable++;
                        break;
                    case CountrysideUse.Pasture:
                        stats.Pasture++;
                        break;
                    case CountrysideUse.Orchard:
                        stats.Orchard++;
                        break;
                    case CountrysideUse.Woodlot:
                        stats.Woodlot++;
                        break;
                }
            }

            stats.Houses = context.Plan.Houses.Count;
            stats.EligibleCells = CountTrue(context.Eligible);
            stats.FarmedCells = CountUsed(context.Use);
            stats.FarmedShare = stats.EligibleCells > 0
                ? (float)stats.FarmedCells / stats.EligibleCells
                : 0f;
            foreach (var edge in context.Plan.Boundaries)
            {
                var length = Vector2.Distance(edge.A, edge.B);
                if (edge.Kind == "Hedgerow")
                    stats.HedgerowMeters += length;
                else
                    stats.FenceMeters += length;
            }

            foreach (var track in context.Plan.Tracks)
                stats.TrackMeters += PolylineLength(track.Points);
        }

        private static int CountTrue(bool[] values)
        {
            var count = 0;
            for (var i = 0; i < values.Length; i++)
                if (values[i])
                    count++;
            return count;
        }

        private static int CountUsed(byte[] values)
        {
            var count = 0;
            for (var i = 0; i < values.Length; i++)
                if (values[i] != 0)
                    count++;
            return count;
        }

        private static float PolylineLength(Vector2[] points)
        {
            if (points == null)
                return 0f;
            var length = 0f;
            for (var i = 1; i < points.Length; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        private static uint Mix(int seed, int a, int b, int salt)
        {
            unchecked
            {
                var hash = (uint)seed * 0x9E3779B1u;
                hash ^= (uint)a * 0x85EBCA77u;
                hash = (hash << 13) | (hash >> 19);
                hash ^= (uint)b * 0xC2B2AE3Du;
                hash = (hash << 17) | (hash >> 15);
                hash ^= (uint)salt * 0x27D4EB2Fu;
                hash ^= hash >> 15;
                hash *= 0x85EBCA6Bu;
                hash ^= hash >> 13;
                hash *= 0xC2B2AE35u;
                hash ^= hash >> 16;
                return hash;
            }
        }

        private static float Hash01(int seed, int a, int b, int salt) =>
            (Mix(seed, a, b, salt) & 0xFFFFFFu) / 16777216f;

        private static Vector2 CellCenter(Context context, int index)
        {
            var x = index % context.Cw;
            var z = index / context.Cw;
            return context.In.OriginXZ + new Vector2((x + 0.5f) * context.Cell, (z + 0.5f) * context.Cell);
        }

        private static int CellAt(Context context, Vector2 point)
        {
            var x = Mathf.FloorToInt((point.x - context.In.OriginXZ.x) / context.Cell);
            var z = Mathf.FloorToInt((point.y - context.In.OriginXZ.y) / context.Cell);
            if (x < 0 || z < 0 || x >= context.Cw || z >= context.Ch)
                return -1;
            return z * context.Cw + x;
        }

        private static Vector2 Perp(Vector2 value) => new Vector2(-value.y, value.x);

        private static Vector2 Normalize(Vector2 value)
        {
            var length = value.magnitude;
            return length > 1e-5f ? value / length : Vector2.zero;
        }

        private static float DistanceSqToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-6f)
                return (point - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return (point - (a + ab * t)).sqrMagnitude;
        }

        /// <summary>Visits points every step metres along a polyline, with the segment tangent.</summary>
        private static void WalkPolyline(Vector2[] points, float step, Action<Vector2, Vector2> visit)
        {
            if (points == null || points.Length < 2 || step < 1f)
                return;
            var next = 0f;
            var travelled = 0f;
            for (var i = 0; i < points.Length - 1; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                var delta = b - a;
                var length = delta.magnitude;
                if (length < 0.01f)
                    continue;
                var tangent = delta / length;
                var end = travelled + length;
                while (next <= end + 0.0001f)
                {
                    var t = Mathf.Clamp(next - travelled, 0f, length);
                    visit(a + tangent * t, tangent);
                    next += step;
                }

                travelled = end;
            }
        }
    }
}
