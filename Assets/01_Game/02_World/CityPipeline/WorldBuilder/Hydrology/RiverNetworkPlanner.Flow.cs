using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Depression-filled flow graph for one solve: filled heights, D8 flow direction, accumulation, and the
    ///     highland height every river source has to clear.
    /// </summary>
    /// <remarks>
    ///     Built once per solve and shared by every trunk and tributary trace. The filled surface is what makes a
    ///     river descend continuously: on raw terrain a basin traps the walk in a local minimum, and the route
    ///     stops in the middle of the map - the authored-source defect this network replaces.
    /// </remarks>
    internal sealed class RiverNetworkFlow
    {
        public readonly LandformField Field;
        public readonly float[] FilledHeights;
        public readonly float[] Accumulation;
        public readonly int[] FlowTo;
        public readonly bool[] OceanMask;
        public readonly float HighlandHeightMeters;

        /// <summary>Cells to the nearest sea-connected ocean cell, or -1 when none. Used to keep sources inland.</summary>
        public readonly int[] OceanDistanceCells;

        /// <summary>Pads where a river is allowed; the meander must not widen the channel inside one.</summary>
        public bool[] PadCore { get; private set; }

        public int Width => Field.Width;
        public int Height => Field.Height;

        public void SetPadCore(bool[] padCore) => PadCore = padCore;

        public bool IsPad(Vector2 worldXZ)
        {
            var cell = CellAt(worldXZ);
            return cell >= 0 && PadCore != null && cell < PadCore.Length && PadCore[cell];
        }

        private RiverNetworkFlow(
            LandformField field, float[] filled, float[] accumulation, int[] flowTo, bool[] ocean,
            float highlandHeightMeters)
        {
            Field = field;
            FilledHeights = filled;
            Accumulation = accumulation;
            FlowTo = flowTo;
            OceanMask = ocean;
            HighlandHeightMeters = highlandHeightMeters;
            OceanDistanceCells = BuildOceanDistance(field, ocean);
        }

        /// <summary>Four-neighbour BFS from every ocean cell, so a source can be required to sit far inland.</summary>
        private static int[] BuildOceanDistance(LandformField field, bool[] ocean)
        {
            var count = field.Width * field.Height;
            var distance = new int[count];
            var queue = new System.Collections.Generic.Queue<int>();
            for (var i = 0; i < count; i++)
            {
                if (ocean != null && i < ocean.Length && ocean[i])
                {
                    distance[i] = 0;
                    queue.Enqueue(i);
                }
                else
                {
                    distance[i] = -1;
                }
            }

            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                var x = cell % field.Width;
                var z = cell / field.Width;
                if (x > 0) PushOceanNeighbour(distance, queue, cell - 1, distance[cell] + 1);
                if (x < field.Width - 1) PushOceanNeighbour(distance, queue, cell + 1, distance[cell] + 1);
                if (z > 0) PushOceanNeighbour(distance, queue, cell - field.Width, distance[cell] + 1);
                if (z < field.Height - 1) PushOceanNeighbour(distance, queue, cell + field.Width, distance[cell] + 1);
            }

            return distance;
        }

        private static void PushOceanNeighbour(
            int[] distance, System.Collections.Generic.Queue<int> queue, int cell, int value)
        {
            if (cell < 0 || cell >= distance.Length || distance[cell] >= 0)
                return;
            distance[cell] = value;
            queue.Enqueue(cell);
        }

        public float OceanDistanceMeters(int cell) =>
            cell < 0 || cell >= OceanDistanceCells.Length || OceanDistanceCells[cell] < 0
                ? float.MaxValue
                : OceanDistanceCells[cell] * Field.CellSize;

        public static RiverNetworkFlow Build(
            LandformField field, HydrologyProfile profile, bool[] oceanMask, WorldMapBoundaryLayout layout)
        {
            if (field == null || profile == null)
                return null;

            var filled = PriorityFloodSolver.FillDepressions(field, oceanMask, layout);
            var count = field.Width * field.Height;
            var accumulation = new float[count];
            var flowTo = new int[count];
            FlowAccumulationSolver.Compute(filled, field.Width, field.Height, accumulation, flowTo, oceanMask);
            return new RiverNetworkFlow(
                field, filled, accumulation, flowTo, oceanMask, MeasureHighlandHeight(field, profile, oceanMask));
        }

        /// <summary>
        ///     The highland height as the 60th percentile of dry land above sea level. A quantile rather than a
        ///     constant so it follows each map's elevation range; 60% keeps every catchment's headwater above it
        ///     while still being a real "high ground" definition rather than the map's maximum.
        /// </summary>
        private static float MeasureHighlandHeight(LandformField field, HydrologyProfile profile, bool[] ocean)
        {
            var heights = new List<float>(field.Width * field.Height / 2);
            var floor = profile.SeaLevelWorldY + 1f;
            for (var i = 0; i < field.WorldHeights.Length; i++)
            {
                if (ocean != null && i < ocean.Length && ocean[i])
                    continue;
                var height = field.WorldHeights[i];
                if (height > floor)
                    heights.Add(height);
            }

            if (heights.Count == 0)
                return profile.SeaLevelWorldY;

            heights.Sort();
            return heights[Mathf.Clamp(Mathf.RoundToInt(0.6f * (heights.Count - 1)), 0, heights.Count - 1)];
        }

        public bool IsOcean(int cell) =>
            OceanMask != null && cell >= 0 && cell < OceanMask.Length && OceanMask[cell];

        /// <summary>True for dry land with an ocean neighbour: a cell a trunk can empty through.</summary>
        public bool IsCoastalOutlet(int cell)
        {
            if (cell < 0 || cell >= FlowTo.Length || IsOcean(cell))
                return false;
            var x = cell % Width;
            var z = cell / Width;
            for (var direction = 0; direction < 8; direction++)
            {
                var nx = x + StepX[direction];
                var nz = z + StepZ[direction];
                if (nx < 0 || nz < 0 || nx >= Width || nz >= Height)
                    continue;
                if (IsOcean(Field.Index(nx, nz)))
                    return true;
            }

            return false;
        }

        public float Filled(int cell) => FilledHeights[cell];

        public float Ground(int cell) => Field.WorldHeights[cell];

        public float AccumulationAt(int cell) => Accumulation[cell];

        /// <summary>
        ///     The steepest-descent-flow neighbour that drains into <paramref name="cell" />, or -1. Ties use the
        ///     larger accumulation and then the lower cell index, so a trace never depends on iteration order.
        /// </summary>
        public int UpstreamOf(int cell)
        {
            var x = cell % Width;
            var z = cell / Width;
            var best = -1;
            var bestAccumulation = 0f;
            for (var direction = 0; direction < 8; direction++)
            {
                var nx = x + StepX[direction];
                var nz = z + StepZ[direction];
                if (nx < 0 || nz < 0 || nx >= Width || nz >= Height)
                    continue;
                var next = Field.Index(nx, nz);
                if (FlowTo[next] != cell)
                    continue;
                var accumulation = Accumulation[next];
                if (best >= 0 && (accumulation < bestAccumulation ||
                                  accumulation == bestAccumulation && next > best))
                    continue;
                best = next;
                bestAccumulation = accumulation;
            }

            return best;
        }

        public float GroundAt(Vector2 worldXZ)
        {
            var cell = CellAt(worldXZ);
            return cell >= 0 ? Field.WorldHeights[cell] : 0f;
        }

        public int CellAt(Vector2 worldXZ)
        {
            var x = Mathf.FloorToInt((worldXZ.x - Field.OriginXZ.x) / Field.CellSize);
            var z = Mathf.FloorToInt((worldXZ.y - Field.OriginXZ.y) / Field.CellSize);
            if (x < 0 || z < 0 || x >= Width || z >= Height)
                return -1;
            return Field.Index(x, z);
        }

        /// <summary>Clockwise from north, matching <see cref="FlowAccumulationSolver" />'s own table.</summary>
        internal static readonly int[] StepX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        internal static readonly int[] StepZ = { 1, 1, 0, -1, -1, -1, 0, 1 };
    }
}
