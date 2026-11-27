using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>One straight run on a block's road-edge line between two corners, in the street-edge kit frame:
    /// forward along the edge, lot on the left (-X), road on the right (+X). <see cref="Count"/> modules of
    /// <see cref="Module"/> metres (about 2 m, stretched so the run ends exactly at the corner pieces).</summary>
    public readonly struct StreetEdgeLeg
    {
        public Vector2 Origin { get; }
        public Vector2 Forward { get; }
        public float Module { get; }
        public int Count { get; }
        /// <summary>+1 corner piece turning toward the lot (convex block corner), -1 toward the road, 0 none.</summary>
        public int EndTurn { get; }
        public float EndRadius { get; }

        internal StreetEdgeLeg(Vector2 origin, Vector2 forward, float module, int count, int endTurn, float endRadius)
        {
            Origin = origin;
            Forward = forward;
            Module = module;
            Count = count;
            EndTurn = endTurn;
            EndRadius = endRadius;
        }

        public Vector2 ModuleStart(int k) => Origin + Forward * (Module * k);
        public Vector2 End => ModuleStart(Count);
    }

    /// <summary>One street-edge kit piece: pivot on the road-edge line, yaw about +Y, ScaleZ stretches it along the edge.</summary>
    public readonly struct StreetEdgePiece
    {
        public string Kind { get; }
        public Vector2 Position { get; }
        public float YawDeg { get; }
        public float ScaleZ { get; }

        internal StreetEdgePiece(string kind, Vector2 position, float yawDeg, float scaleZ)
        {
            Kind = kind;
            Position = position;
            YawDeg = yawDeg;
            ScaleZ = scaleZ;
        }
    }

    /// <summary>The street-edge kit decision (kerbs, footpaths, kerb ramps) for one block, shared by the live
    /// placer and the offline map writer. The road-edge line is the block outline pushed out by kerb + footpath.</summary>
    public static partial class StreetEdgeKitPlanner
    {
        public const float ModuleMeters = 2f;
        private const float MinSideMeters = 4f;
        private const float MergeTurnDeg = 5f;
        private const float CornerToleranceDeg = 10f;
        private const float LargeRadiusTangentMeters = 9f;
        private const float MaxCornerReachMeters = 20f;
        private const float MinLegMeters = 0.5f;

        private readonly struct Corner
        {
            internal readonly Vector2 Point;
            internal readonly int Turn;
            internal readonly float Radius;

            internal Corner(Vector2 point, int turn, float radius)
            {
                Point = point;
                Turn = turn;
                Radius = radius;
            }
        }

        /// <summary>The block's runs in counter-clockwise order (from above), one per straight side of the outline.</summary>
        public static List<StreetEdgeLeg> Legs(IReadOnlyList<Vector2> outline, float edgeOffsetMeters)
        {
            var legs = new List<StreetEdgeLeg>();
            var sides = EdgeSides(outline, edgeOffsetMeters);
            if (sides.Count < 3)
                return legs;
            var corners = new Corner[sides.Count];
            for (var i = 0; i < sides.Count; i++)
                corners[i] = CornerBetween(sides[i], sides[(i + 1) % sides.Count]);
            for (var i = 0; i < sides.Count; i++)
                legs.Add(LegBetween(sides[i], corners[(i + sides.Count - 1) % sides.Count], corners[i]));
            return legs;
        }

        // Long outline segments, merged where nearly straight, then pushed out to the road-edge line. Short ones are fillet arcs.
        private static List<(Vector2 A, Vector2 B)> EdgeSides(IReadOnlyList<Vector2> outline, float offset)
        {
            var points = CounterClockwise(outline);
            var sides = new List<(Vector2 A, Vector2 B)>();
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                if (Vector2.Distance(a, b) < MinSideMeters)
                    continue;
                if (sides.Count > 0 && Mathf.Abs(Turn(sides[sides.Count - 1], (a, b))) < MergeTurnDeg)
                    sides[sides.Count - 1] = (sides[sides.Count - 1].A, b);
                else
                    sides.Add((a, b));
            }
            if (sides.Count > 1 && Mathf.Abs(Turn(sides[sides.Count - 1], sides[0])) < MergeTurnDeg)
            {
                sides[0] = (sides[sides.Count - 1].A, sides[0].B);
                sides.RemoveAt(sides.Count - 1);
            }
            for (var i = 0; i < sides.Count; i++)
            {
                var shift = Right(Direction(sides[i])) * offset;
                sides[i] = (sides[i].A + shift, sides[i].B + shift);
            }
            return sides;
        }

        private static List<Vector2> CounterClockwise(IReadOnlyList<Vector2> outline)
        {
            var points = new List<Vector2>(outline);
            if (points.Count > 1 && points[0] == points[points.Count - 1])
                points.RemoveAt(points.Count - 1);
            var twiceArea = 0f;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                twiceArea += a.x * b.y - b.x * a.y;
            }
            if (twiceArea < 0f)
                points.Reverse();
            return points;
        }

        private static Corner CornerBetween((Vector2 A, Vector2 B) before, (Vector2 A, Vector2 B) after)
        {
            var turn = Turn(before, after);
            var point = Meet(before, after);
            if (Mathf.Abs(Mathf.Abs(turn) - 90f) > CornerToleranceDeg)
                return new Corner(point, 0, 0f);
            // The outline's own fillet: how far its straight side stops short of the corner.
            var tangent = Mathf.Min(Vector2.Distance(before.B, point), Vector2.Distance(after.A, point));
            var radius = tangent >= LargeRadiusTangentMeters ? 12f : 6f;
            return new Corner(point, turn > 0f ? 1 : -1, radius);
        }

        // Where the two edge lines cross, or the midpoint of the gap when they are near parallel or cross far away.
        private static Vector2 Meet((Vector2 A, Vector2 B) before, (Vector2 A, Vector2 B) after)
        {
            var gap = (before.B + after.A) * 0.5f;
            var d1 = Direction(before);
            var d2 = Direction(after);
            var cross = d1.x * d2.y - d1.y * d2.x;
            if (Mathf.Abs(cross) < 0.05f)
                return gap;
            var delta = after.A - before.A;
            var point = before.A + d1 * ((delta.x * d2.y - delta.y * d2.x) / cross);
            return Vector2.Distance(point, gap) > MaxCornerReachMeters ? gap : point;
        }

        private static StreetEdgeLeg LegBetween((Vector2 A, Vector2 B) side, Corner start, Corner end)
        {
            var forward = Direction(side);
            var from = Project(side.A, forward, start.Point) + forward * start.Radius;
            var to = Project(side.A, forward, end.Point) - forward * end.Radius;
            var length = Vector2.Dot(to - from, forward);
            if (length < MinLegMeters)
                return new StreetEdgeLeg(from, forward, ModuleMeters, 0, 0, 0f);
            var count = Mathf.Max(1, Mathf.RoundToInt(length / ModuleMeters));
            return new StreetEdgeLeg(from, forward, length / count, count, end.Turn, end.Radius);
        }

        private static Vector2 Project(Vector2 origin, Vector2 forward, Vector2 point) => origin + forward * Vector2.Dot(point - origin, forward);

        private static Vector2 Direction((Vector2 A, Vector2 B) side) => (side.B - side.A).normalized;

        // Kit +X (road) is to the right of forward, seen from above with +Z up the page.
        private static Vector2 Right(Vector2 forward) => new(forward.y, -forward.x);

        private static float Turn((Vector2 A, Vector2 B) before, (Vector2 A, Vector2 B) after) =>
            Vector2.SignedAngle(Direction(before), Direction(after));

        internal static float YawDeg(Vector2 forward)
        {
            var yaw = Mathf.Atan2(forward.x, forward.y) * Mathf.Rad2Deg;
            return yaw < 0f ? yaw + 360f : yaw;
        }
    }
}
