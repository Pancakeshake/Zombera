using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Flat-ground stepping and the descent tables of the drainage walk.</summary>
    public static partial class HydrologySolver
    {
        /// <summary>
        ///     Steepest strictly-lower neighbour; equal drops prefer the cell nearer the ocean. Flat cells (-1)
        ///     are crossed by <see cref="DrainageFlatStep" />.
        /// </summary>
        private static int[] BuildDrainageSteepest(LandformField field, float[] filled, int[] toOcean)
        {
            var count = field.Width * field.Height;
            var next = new int[count];
            for (var z = 0; z < field.Height; z++)
            for (var x = 0; x < field.Width; x++)
            {
                var cell = z * field.Width + x;
                var best = -1;
                var dropAtBest = 0f;
                for (var k = 0; k < 8; k++)
                {
                    var nx = x + DrainageStepX[k];
                    var nz = z + DrainageStepZ[k];
                    if (nx < 0 || nz < 0 || nx >= field.Width || nz >= field.Height)
                        continue;
                    var neighbour = nz * field.Width + nx;
                    var drop = filled[cell] - filled[neighbour];
                    if (drop <= 0.0001f)
                        continue;
                    if (best >= 0 && (drop < dropAtBest - 0.0001f ||
                                      (Mathf.Abs(drop - dropAtBest) <= 0.0001f &&
                                       toOcean[neighbour] >= toOcean[best])))
                        continue;
                    best = neighbour;
                    dropAtBest = drop;
                }

                next[cell] = best;
            }

            return next;
        }

        /// <summary>R119: diagonals first, so a filled flat is crossed by steps, not a long straight grid line.</summary>
        private static readonly int[] DrainageFlatOrder = { 1, 3, 5, 7, 0, 2, 4, 6 };

        private static int[] BuildDrainageFlatTable(LandformField field)
        {
            var table = new int[field.Width * field.Height];
            for (var i = 0; i < table.Length; i++)
                table[i] = -2;
            return table;
        }

        /// <summary>
        ///     One step across a filled flat. The whole equal-level component is scanned once: every cell with a
        ///     lower neighbour is an outlet, a breadth-first tree is grown from them, and each flat cell keeps
        ///     the neighbour on its shortest way out. -1 means the flat has no outlet at all.
        /// </summary>
        private static int DrainageFlatStep(
            LandformField field, float[] filled, int[] steepest, int[] flatNext, int start)
        {
            var cached = flatNext[start];
            if (cached != -2)
                return cached == -4 ? steepest[start] : cached;

            var width = field.Width;
            var level = filled[start];
            var cells = new List<int>(256);
            var outlets = new List<int>(8);
            var queue = new Queue<int>(256);
            flatNext[start] = -3;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                cells.Add(cell);
                if (steepest[cell] >= 0)
                {
                    outlets.Add(cell);
                    continue;
                }

                var x = cell % width;
                var z = cell / width;
                for (var k = 0; k < 8; k++)
                {
                    var nx = x + DrainageStepX[k];
                    var nz = z + DrainageStepZ[k];
                    if (nx < 0 || nz < 0 || nx >= width || nz >= field.Height)
                        continue;
                    var neighbour = nz * width + nx;
                    if (flatNext[neighbour] != -2 ||
                        Mathf.Abs(filled[neighbour] - level) > DrainageFlatToleranceMeters)
                        continue;
                    flatNext[neighbour] = -3;
                    queue.Enqueue(neighbour);
                }
            }

            if (outlets.Count == 0)
            {
                for (var i = 0; i < cells.Count; i++)
                    flatNext[cells[i]] = -1;
                return -1;
            }

            for (var i = 0; i < outlets.Count; i++)
            {
                flatNext[outlets[i]] = -4;
                queue.Enqueue(outlets[i]);
            }

            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                var x = cell % width;
                var z = cell / width;
                for (var o = 0; o < 8; o++)
                {
                    var k = DrainageFlatOrder[o];
                    var nx = x + DrainageStepX[k];
                    var nz = z + DrainageStepZ[k];
                    if (nx < 0 || nz < 0 || nx >= width || nz >= field.Height)
                        continue;
                    var neighbour = nz * width + nx;
                    if (flatNext[neighbour] != -3)
                        continue;
                    flatNext[neighbour] = cell;
                    queue.Enqueue(neighbour);
                }
            }

            for (var i = 0; i < cells.Count; i++)
                if (flatNext[cells[i]] == -3)
                    flatNext[cells[i]] = -1;
            return flatNext[start] == -4 ? steepest[start] : flatNext[start];
        }

        /// <summary>Cells from the nearest ocean cell, four-neighbour BFS; unreached cells stay at max.</summary>
        private static int[] BuildDrainageOceanDistance(LandformField field, bool[] ocean)
        {
            var count = field.Width * field.Height;
            var distance = new int[count];
            var queue = new Queue<int>(count);
            for (var i = 0; i < count; i++)
            {
                if (ocean != null && i < ocean.Length && ocean[i])
                {
                    distance[i] = 0;
                    queue.Enqueue(i);
                }
                else
                {
                    distance[i] = int.MaxValue;
                }
            }

            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                var x = cell % field.Width;
                var z = cell / field.Width;
                DrainagePushDistance(distance, queue, field, x > 0 ? cell - 1 : -1, distance[cell] + 1);
                DrainagePushDistance(distance, queue, field, x + 1 < field.Width ? cell + 1 : -1, distance[cell] + 1);
                DrainagePushDistance(distance, queue, field, z > 0 ? cell - field.Width : -1, distance[cell] + 1);
                DrainagePushDistance(distance, queue, field, z + 1 < field.Height ? cell + field.Width : -1,
                    distance[cell] + 1);
            }

            return distance;
        }

        private static void DrainagePushDistance(
            int[] distance, Queue<int> queue, LandformField field, int cell, int value)
        {
            if (cell < 0 || cell >= distance.Length || distance[cell] <= value)
                return;
            distance[cell] = value;
            queue.Enqueue(cell);
        }

        private static bool[] CopyCells(bool[] cells, int count)
        {
            if (cells != null && cells.Length == count)
                return (bool[])cells.Clone();
            return new bool[count];
        }

        /// <summary>Stamps a finished river's controls and their span so the next candidate can end on it.</summary>
        private static void DrainageStampRiverCells(LandformField field, bool[] cells, RiverPolyline river)
        {
            var points = river.PointsXZ;
            for (var i = 0; i < points.Length; i++)
            {
                if (i > 0)
                    DrainageStampSegment(field, cells, points[i - 1], points[i], field.CellSize * 0.5f);
                var x = Mathf.FloorToInt((points[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((points[i].y - field.OriginXZ.y) / field.CellSize);
                if (x >= 0 && z >= 0 && x < field.Width && z < field.Height)
                    cells[field.Index(x, z)] = true;
            }
        }

        private static void DrainageStampSegment(
            LandformField field, bool[] cells, Vector2 from, Vector2 to, float step)
        {
            var count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(from, to) / Mathf.Max(0.5f, step)));
            for (var i = 0; i <= count; i++)
            {
                var point = Vector2.Lerp(from, to, i / (float)count);
                var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
                if (x >= 0 && z >= 0 && x < field.Width && z < field.Height)
                    cells[field.Index(x, z)] = true;
            }
        }
    }
}
