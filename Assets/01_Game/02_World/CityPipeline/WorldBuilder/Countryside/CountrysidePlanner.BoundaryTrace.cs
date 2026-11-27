using System.Collections.Generic;
using UnityEngine;
namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private sealed class BoundaryTrace
        {
            public readonly Context Context;
            public readonly int[] Head;
            public readonly int[] Next;
            public readonly int[] Degree;
            public readonly bool[] Used;
            public readonly bool[] Keep;
            public readonly List<long> Touched = new List<long>();
            public readonly List<long> Vertices = new List<long>();
            public readonly List<long> Path = new List<long>();
            public readonly List<Vector2> Points = new List<Vector2>();
            public readonly List<Vector2> Chain = new List<Vector2>();
            public readonly List<Vector2> Wrap = new List<Vector2>();
            public readonly List<Vector2> Simplified = new List<Vector2>();
            public readonly List<int> Stack = new List<int>();
            public byte Kind;
            public BoundaryTrace(Context context)
            {
                Context = context;
                var count = (context.Cw + 1) * (context.Ch + 1);
                Head = new int[count];
                Degree = new int[count];
                Keep = new bool[count];
                Next = new int[context.Edges.Count * 2];
                Used = new bool[context.Edges.Count];
                for (var i = 0; i < Head.Length; i++) Head[i] = -1;
            }
        }
        private static void TraceBoundaries(Context context)
        {
            if (context.Edges.Count == 0) return;
            context.Edges.Sort(CompareTraceEdges);
            var trace = new BoundaryTrace(context);
            var start = 0;
            while (start < context.Edges.Count)
            {
                var end = start + 1;
                while (end < context.Edges.Count &&
                       context.Edges[start].Kind == context.Edges[end].Kind &&
                       context.Edges[start].PairLow == context.Edges[end].PairLow &&
                       context.Edges[start].PairHigh == context.Edges[end].PairHigh) end++;
                TraceGroup(trace, start, end);
                start = end;
            }
        }
        private static int CompareTraceEdges(Edge a, Edge b)
        {
            if (a.Kind != b.Kind) return a.Kind.CompareTo(b.Kind);
            if (a.PairLow != b.PairLow) return a.PairLow.CompareTo(b.PairLow);
            if (a.PairHigh != b.PairHigh) return a.PairHigh.CompareTo(b.PairHigh);
            if (a.Orientation != b.Orientation) return a.Orientation.CompareTo(b.Orientation);
            if (a.Line != b.Line) return a.Line.CompareTo(b.Line);
            return a.Start.CompareTo(b.Start);
        }
        private static void TraceGroup(BoundaryTrace trace, int start, int end)
        {
            var context = trace.Context;
            trace.Kind = context.Edges[start].Kind;
            for (var i = start; i < end; i++)
            {
                var edge = context.Edges[i];
                AddIncident(trace, EdgeVertex(context, edge, true), i * 2);
                AddIncident(trace, EdgeVertex(context, edge, false), i * 2 + 1);
            }
            trace.Vertices.Clear();
            trace.Vertices.AddRange(trace.Touched);
            trace.Vertices.Sort();
            for (var i = 0; i < trace.Vertices.Count; i++)
            {
                var vertex = trace.Vertices[i];
                if (trace.Degree[(int)vertex] != 2) TraceVertex(trace, vertex);
            }
            for (var i = 0; i < trace.Vertices.Count; i++)
            {
                var vertex = trace.Vertices[i];
                while (trace.Degree[(int)vertex] == 2 && FirstUnused(trace, vertex) >= 0)
                    TraceVertex(trace, vertex);
            }
            for (var i = 0; i < trace.Touched.Count; i++)
            {
                var vertex = (int)trace.Touched[i];
                trace.Head[vertex] = -1;
                trace.Degree[vertex] = 0;
            }
            trace.Touched.Clear();
        }
        private static void AddIncident(BoundaryTrace trace, long vertex, int incidence)
        {
            var index = (int)vertex;
            if (trace.Head[index] < 0)
            {
                trace.Touched.Add(vertex);
                trace.Degree[index] = 0;
            }
            trace.Next[incidence] = trace.Head[index];
            trace.Head[index] = incidence;
            trace.Degree[index]++;
        }
        private static void TraceVertex(BoundaryTrace trace, long vertex)
        {
            while (FirstUnused(trace, vertex) >= 0) EmitPath(trace, TraceFrom(trace, vertex));
        }
        private static bool TraceFrom(BoundaryTrace trace, long start)
        {
            var context = trace.Context;
            trace.Path.Clear();
            trace.Path.Add(start);
            var current = start;
            while (true)
            {
                var incidence = FirstUnused(trace, current);
                if (incidence < 0) return false;
                var edgeIndex = incidence >> 1;
                trace.Used[edgeIndex] = true;
                var edge = context.Edges[edgeIndex];
                var edgeStart = EdgeVertex(context, edge, true);
                var other = edgeStart == current ? EdgeVertex(context, edge, false) : edgeStart;
                if (other == start) return true;
                trace.Path.Add(other);
                current = other;
                if (trace.Degree[(int)current] != 2) return false;
            }
        }
        private static int FirstUnused(BoundaryTrace trace, long vertex)
        {
            for (var incidence = trace.Head[(int)vertex]; incidence >= 0; incidence = trace.Next[incidence])
                if (!trace.Used[incidence >> 1]) return incidence;
            return -1;
        }
        private static long EdgeVertex(Context context, Edge edge, bool start)
        {
            var along = start ? edge.Start : edge.End;
            if (edge.Orientation == 0) return (long)edge.Line * (context.Cw + 1) + along;
            return (long)along * (context.Cw + 1) + edge.Line;
        }
        private static void EmitPath(BoundaryTrace trace, bool closed)
        {
            var context = trace.Context;
            var width = context.Cw + 1;
            trace.Points.Clear();
            for (var i = 0; i < trace.Path.Count; i++)
            {
                var vertex = trace.Path[i];
                var x = (int)(vertex % width);
                var z = (int)(vertex / width);
                trace.Points.Add(new Vector2(context.In.OriginXZ.x + x * context.Cell,
                    context.In.OriginXZ.y + z * context.Cell));
            }
            var tolerance = 1.6f * context.Cell;
            if (closed) EmitClosed(trace, tolerance);
            else
            {
                SimplifyRange(trace, trace.Points, 0, trace.Points.Count - 1, tolerance, trace.Simplified);
                EmitPoints(trace, trace.Simplified, 0);
            }
        }
        private static void EmitClosed(BoundaryTrace trace, float tolerance)
        {
            var points = trace.Points;
            var count = points.Count;
            var farthest = 0;
            var farthestDistance = -1f;
            for (var i = 1; i < count; i++)
            {
                var distance = (points[i] - points[0]).sqrMagnitude;
                if (distance > farthestDistance)
                {
                    farthestDistance = distance;
                    farthest = i;
                }
            }
            if (farthest == 0)
            {
                EmitPoints(trace, points, 0);
                return;
            }
            SimplifyRange(trace, points, 0, farthest, tolerance, trace.Chain);
            trace.Wrap.Clear();
            for (var i = farthest; i < count; i++) trace.Wrap.Add(points[i]);
            trace.Wrap.Add(points[0]);
            SimplifyRange(trace, trace.Wrap, 0, trace.Wrap.Count - 1, tolerance, trace.Simplified);
            var fineTolerance = 0.6f * trace.Context.Cell;
            // A small loop flattened to a line would leave a hedge across the hole; keep its shape.
            if (trace.Chain.Count + trace.Simplified.Count < 5 && tolerance > fineTolerance)
            {
                EmitClosed(trace, fineTolerance);
                return;
            }

            EmitPoints(trace, trace.Chain, 0);
            EmitPoints(trace, trace.Simplified, 0);
        }
        private static void EmitPoints(BoundaryTrace trace, List<Vector2> points, int from)
        {
            for (var i = from + 1; i < points.Count; i++)
                AddBoundary(trace.Context, trace.Kind, points[i - 1], points[i]);
        }
        private static void SimplifyRange(BoundaryTrace trace, List<Vector2> source, int first, int last,
            float tolerance, List<Vector2> output)
        {
            var count = last - first + 1;
            output.Clear();
            if (count <= 2)
            {
                for (var i = 0; i < count; i++) output.Add(source[first + i]);
                return;
            }
            var keep = trace.Keep;
            for (var i = 0; i < count; i++) keep[i] = false;
            keep[0] = true;
            keep[count - 1] = true;
            var stack = trace.Stack;
            stack.Clear();
            stack.Add(0);
            stack.Add(count - 1);
            var toleranceSq = tolerance * tolerance;
            while (stack.Count >= 2)
            {
                var end = stack[stack.Count - 1];
                var start = stack[stack.Count - 2];
                stack.RemoveRange(stack.Count - 2, 2);
                var a = source[first + start];
                var b = source[first + end];
                var farthest = -1;
                var farthestDistance = -1f;
                for (var i = start + 1; i < end; i++)
                {
                    var distance = DistanceSqToSegment(source[first + i], a, b);
                    if (distance > farthestDistance)
                    {
                        farthestDistance = distance;
                        farthest = i;
                    }
                }
                if (farthest < 0 || farthestDistance <= toleranceSq) continue;
                keep[farthest] = true;
                stack.Add(farthest);
                stack.Add(end);
                stack.Add(start);
                stack.Add(farthest);
            }
            for (var i = 0; i < count; i++)
                if (keep[i]) output.Add(source[first + i]);
        }
    }
}
