using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Dispersed talus flow over mountain faces.</summary>
    public static partial class ThermalErosionSolver
    {
        private const float DiagonalDistance = 1.41421356f;

        private static float[] BuildMountainFlowWeights(LandformField field, OrogenPlan orogen)
        {
            if (orogen == null || orogen.Ranges.Length == 0)
                return null;

            var weights = new float[field.WorldHeights.Length];
            var origin = field.OriginXZ;
            var cellSize = field.CellSize;
            for (var r = 0; r < orogen.Ranges.Length; r++)
            {
                var range = orogen.Ranges[r];
                var radius = 1.08f * Mathf.Max(60f, range.WidthMeters * 0.48f) * 1.0001f + 0.01f;
                var minX = Mathf.Min(range.Start.x, Mathf.Min(range.Mid.x, range.End.x)) - radius;
                var maxX = Mathf.Max(range.Start.x, Mathf.Max(range.Mid.x, range.End.x)) + radius;
                var minZ = Mathf.Min(range.Start.y, Mathf.Min(range.Mid.y, range.End.y)) - radius;
                var maxZ = Mathf.Max(range.Start.y, Mathf.Max(range.Mid.y, range.End.y)) + radius;
                var x0 = Mathf.Max(1, Mathf.FloorToInt((minX - origin.x) / cellSize));
                var x1 = Mathf.Min(field.Width - 2, Mathf.CeilToInt((maxX - origin.x) / cellSize));
                var z0 = Mathf.Max(1, Mathf.FloorToInt((minZ - origin.y) / cellSize));
                var z1 = Mathf.Min(field.Height - 2, Mathf.CeilToInt((maxZ - origin.y) / cellSize));
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var sample = SampleMountainFlowWeight(field.CellCenterXZ(x, z), range);
                    var index = field.Index(x, z);
                    weights[index] = Mathf.Max(weights[index], sample);
                }
            }
            return weights;
        }

        private static float SampleMountainFlowWeight(Vector2 position, InteriorLandformRelief.MountainRange range) =>
            InteriorLandformRelief.SampleMountainFlowWeight(position.x, position.y, range);

        private static float SampleDownhillWeights(in ThermalPassArgs pass,
            Vector2Int source, int sourceIndex, float[] downhill, int[] downhillIndex, float sourceHeight)
        {
            var sum = 0f;
            for (var n = 0; n < Neighbors.Length; n++)
            {
                var nx = source.x + Neighbors[n].x;
                var nz = source.y + Neighbors[n].y;
                var step = n < CardinalNeighborCount ? 1f : DiagonalDistance;
                var neighborIndex = sourceIndex + pass.NeighborOffsets[n];
                var excess = DownhillExcess(in pass, neighborIndex, nx, nz, sourceHeight, step);
                downhill[n] = excess;
                downhillIndex[n] = neighborIndex;
                sum += excess;
            }

            return sum;
        }

        private static float DownhillExcess(in ThermalPassArgs pass, int index, int x, int z,
            float sourceHeight, float step)
        {
            var region = pass.Region;
            if (!region.Contains(x, z))
                return 0f;
            if (!IsMovable(index, region.Freeze, region.Active))
                return 0f;
            return Mathf.Max(0f, (sourceHeight - pass.Heights[index]) / step - pass.Talus);
        }

        private static void DisperseMountainFlow(in ThermalPassArgs pass, int[] downhillIndex,
            float[] downhill, float transfer, float[] delta, List<int> dirty, bool[] isDirty)
        {
            // Split the same material budget among downhill cells to avoid channels locked to grid axes.
            for (var n = 0; n < Neighbors.Length; n++)
            {
                if (downhill[n] <= 0f)
                    continue;
                AddDelta(downhillIndex[n], downhill[n] * transfer, delta, dirty, isDirty);
            }
        }
    }
}
