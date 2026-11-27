using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const byte Hedgerow = 0;
        private const byte Fence = 1;
        private const byte RoadFence = 2;

        private static void BuildBoundaries(Context context)
        {
            context.Edges.Clear();
            for (var z = 0; z < context.Ch; z++)
            {
                for (var x = 0; x < context.Cw; x++)
                {
                    var index = z * context.Cw + x;
                    if (x + 1 < context.Cw)
                        ConsiderEdge(context, index, index + 1, 1, x + 1, z, z + 1);
                    if (z + 1 < context.Ch)
                        ConsiderEdge(context, index, index + context.Cw, 0, z + 1, x, x + 1);
                }
            }

            TraceBoundaries(context);
            BuildRoadFences(context);
            JoinBoundariesToRoadFences(context);
        }

        private static void ConsiderEdge(Context context, int a, int b, int orientation, int line,
            int start, int end)
        {
            if (context.RoadCell[a] || context.RoadCell[b])
                return;
            var fieldA = context.FieldOf[a];
            var fieldB = context.FieldOf[b];
            if (fieldA == fieldB || (fieldA < 0 && fieldB < 0))
                return;
            // A wood is one block: no hedges between its parcels.
            if (context.Use[a] == (byte)CountrysideUse.Woodlot && context.Use[b] == (byte)CountrysideUse.Woodlot)
                return;
            var low = fieldA < fieldB ? fieldA : fieldB;
            var high = fieldA < fieldB ? fieldB : fieldA;
            // A yard edge is traced alone: a simplified yard loop can chord across the yard and its buildings.
            if (context.YardCell[a] || context.YardCell[b])
                low = -1 - (a * 2 + orientation);
            context.Edges.Add(new Edge
            {
                Orientation = orientation,
                Line = line,
                Start = start,
                End = end,
                Kind = EdgeKind(context, a, b),
                PairLow = low,
                PairHigh = high
            });
        }

        private static byte EdgeKind(Context context, int a, int b)
        {
            if (context.YardCell[a] || context.YardCell[b])
                return Fence;
            if (context.Use[a] == (byte)CountrysideUse.Pasture ||
                context.Use[b] == (byte)CountrysideUse.Pasture)
                return Fence;
            return Hedgerow;
        }

        private static void AddBoundary(Context context, byte kind, Vector2 a, Vector2 b)
        {
            context.Plan.Boundaries.Add(new CountrysideBoundary
            {
                Kind = KindName(kind),
                A = a,
                B = b
            });
        }

        private static string KindName(byte kind)
        {
            if (kind == RoadFence)
                return "RoadFence";
            return kind == Fence ? "Fence" : "Hedgerow";
        }
    }
}
