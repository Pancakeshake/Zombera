using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Removes speck islands from a composed landform field and reports the coast repair.
    /// Connected 4-way components of dry cells below <see cref="MinIslandAreaMetersSq"/> are sunk
    /// just under the sea so the shoreline stays smooth instead of wearing noise dots.
    /// </summary>
    public static class CoastalTerrainUtility
    {
        public const float MinIslandAreaMetersSq = 2000f;
        private const float SeaFloorDropMeters = 0.5f;

        private static bool _hasSeaLevel;
        private static float _seaLevel;
        private static readonly List<Vector3> _removedCenters = new(16);
        private static int _removedComponents;
        private static int _removedCells;
        private static float _landAreaBefore;
        private static float _landAreaAfter;
        private static bool _landAreaMeasured;

        public static int RemovedComponents => _removedComponents;
        public static int RemovedCells => _removedCells;
        public static float LandAreaBeforeM2 => _landAreaBefore;
        public static float LandAreaAfterM2 => _landAreaAfter;

        /// <summary>Starts a fresh run. The sea level is captured again by the compose.</summary>
        public static void BeginRun()
        {
            _hasSeaLevel = false;
            _removedCenters.Clear();
            _removedComponents = 0;
            _removedCells = 0;
            _landAreaBefore = 0f;
            _landAreaAfter = 0f;
            _landAreaMeasured = false;
        }

        /// <summary>Sea level from the authored compose; every island cell supplies the same value.</summary>
        public static void CaptureSeaLevel(float seaLevel)
        {
            _seaLevel = seaLevel;
            _hasSeaLevel = true;
        }

        /// <summary>
        /// Sinks every dry component smaller than <see cref="MinIslandAreaMetersSq"/> that touches
        /// water below sea level. Components touching the map border are real land and are kept.
        /// Returns how many components were removed.
        /// </summary>
        public static int RemoveSpeckIslets(LandformField field)
        {
            if (field == null || field.WorldHeights == null || !_hasSeaLevel)
                return 0;

            var width = field.Width;
            var height = field.Height;
            var count = width * height;
            if (count <= 0 || field.WorldHeights.Length < count)
                return 0;

            var heights = field.WorldHeights;
            var cellArea = field.CellSize * field.CellSize;
            var visited = new bool[count];
            var queue = new int[count];
            var component = new List<int>(64);
            if (!_landAreaMeasured)
            {
                _landAreaBefore = CountLand(heights, count, cellArea);
                _landAreaMeasured = true;
            }

            var removed = 0;
            for (var start = 0; start < count; start++)
            {
                if (visited[start] || heights[start] <= _seaLevel)
                    continue;

                var cells = Flood(field, start, visited, queue, component, out var touchesBorder,
                    out var touchesLowWater);
                if (cells * cellArea >= MinIslandAreaMetersSq || touchesBorder || !touchesLowWater)
                    continue;

                Sink(field, component, cellArea);
                removed++;
            }

            _removedComponents += removed;
            _landAreaAfter = CountLand(heights, count, cellArea);
            return removed;
        }

        /// <summary>Feature export for the map overlay and the gate.</summary>
        public static string BuildJson()
        {
            var builder = new StringBuilder(256);
            builder.Append("{\"minIslandAreaM2\":").Append(Number(MinIslandAreaMetersSq));
            builder.Append(",\"removedComponents\":").Append(_removedComponents);
            builder.Append(",\"removedCells\":").Append(_removedCells);
            builder.Append(",\"landAreaBeforeM2\":").Append(Number(_landAreaBefore));
            builder.Append(",\"landAreaAfterM2\":").Append(Number(_landAreaAfter));
            builder.Append(",\"removedCenters\":[");
            for (var i = 0; i < _removedCenters.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                var centre = _removedCenters[i];
                builder.Append('[').Append(Number(centre.x)).Append(',')
                    .Append(Number(centre.y)).Append(',').Append(Number(centre.z)).Append(']');
            }

            builder.Append("]}");
            return builder.ToString();
        }

        private static int Flood(LandformField field, int start, bool[] visited, int[] queue,
            List<int> component, out bool touchesBorder, out bool touchesLowWater)
        {
            var width = field.Width;
            var height = field.Height;
            var heights = field.WorldHeights;
            component.Clear();
            touchesBorder = false;
            touchesLowWater = false;

            visited[start] = true;
            queue[0] = start;
            var head = 0;
            var tail = 1;
            while (head < tail)
            {
                var index = queue[head++];
                component.Add(index);
                var x = index % width;
                var z = index / width;
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                    {
                        touchesBorder = true;
                        continue;
                    }

                    var neighbour = nz * width + nx;
                    if (heights[neighbour] <= _seaLevel)
                    {
                        touchesLowWater = true;
                        continue;
                    }

                    if (visited[neighbour])
                        continue;

                    visited[neighbour] = true;
                    queue[tail++] = neighbour;
                }
            }

            return component.Count;
        }

        private static void Sink(LandformField field, List<int> component, float cellArea)
        {
            var sumX = 0f;
            var sumZ = 0f;
            for (var i = 0; i < component.Count; i++)
            {
                var index = component[i];
                field.WorldHeights[index] = _seaLevel - SeaFloorDropMeters;
                var cell = field.CellCenterXZ(index % field.Width, index / field.Width);
                sumX += cell.x;
                sumZ += cell.y;
            }

            _removedCells += component.Count;
            var inverse = 1f / Mathf.Max(1, component.Count);
            _removedCenters.Add(new Vector3(sumX * inverse, sumZ * inverse, component.Count * cellArea));
        }

        private static float CountLand(float[] heights, int count, float cellArea)
        {
            var land = 0;
            for (var i = 0; i < count; i++)
                if (heights[i] > _seaLevel)
                    land++;
            return land * cellArea;
        }

        private static string Number(float value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
