// WalkGrid.cs — a small top-down walkability grid for one city, built ONLY from the recorded 15 m
// heights, the recorded building footprints and the recorded streets/highways. No Terrain, no NavMesh,
// no physics. It exists so the outbreak front is spatially resolved and the frames have a ground truth.

using System;
using System.Collections.Generic;
using Zombera.World.Population;

namespace Zombera.Sandbox.World
{
    internal sealed class WalkGrid
    {
        public const float CellSizeMeters = 20f;
        public const float AgentRadiusMeters = 0.5f;
        public const float MaxSlopeRatio = 1f; // 45 degrees, Unity's NavMesh default
        public const float MarginMeters = 60f;

        public float MinX;
        public float MinZ;
        public int Columns;
        public int Rows;
        public float[] Heights;
        public byte[] Flags; // bit 1: walkable, bit 2: road, bit 4: building obstacle, bit 8: water

        public float MaxX => MinX + Columns * CellSizeMeters;
        public float MaxZ => MinZ + Rows * CellSizeMeters;
        public int CellCount => Columns * Rows;

        public float CenterX(int cell)
        {
            var column = cell % Columns;
            return MinX + (column + 0.5f) * CellSizeMeters;
        }

        public float CenterZ(int cell)
        {
            var row = cell / Columns;
            return MinZ + (row + 0.5f) * CellSizeMeters;
        }

        public bool InBounds(int column, int row)
        {
            return column >= 0 && row >= 0 && column < Columns && row < Rows;
        }

        public bool IsWalkable(int column, int row)
        {
            return InBounds(column, row) && (Flags[row * Columns + column] & 1) != 0;
        }

        public bool IsWalkable(int cell)
        {
            return cell >= 0 && cell < Flags.Length && (Flags[cell] & 1) != 0;
        }

        public int CellIndexAt(float x, float z)
        {
            var column = (int)Math.Floor((x - MinX) / CellSizeMeters);
            var row = (int)Math.Floor((z - MinZ) / CellSizeMeters);
            if (column < 0) column = 0;
            if (row < 0) row = 0;
            if (column >= Columns) column = Columns - 1;
            if (row >= Rows) row = Rows - 1;
            return row * Columns + column;
        }

        /// <summary>Nearest walkable cell to a world point, spiralling outwards; -1 when none is close.</summary>
        public int NearestWalkable(float x, float z, int maxRing = 8)
        {
            var origin = CellIndexAt(x, z);
            if (IsWalkable(origin)) return origin;
            var column = origin % Columns;
            var row = origin / Columns;
            for (var ring = 1; ring <= maxRing; ring++)
            {
                for (var dc = -ring; dc <= ring; dc++)
                {
                    for (var dr = -ring; dr <= ring; dr++)
                    {
                        if (Math.Abs(dc) != ring && Math.Abs(dr) != ring) continue;
                        var c = column + dc;
                        var r = row + dr;
                        if (IsWalkable(c, r)) return r * Columns + c;
                    }
                }
            }

            return -1;
        }

        public static WalkGrid Build(SettlementRecord settlement, IReadOnlyList<HouseRecord> houses,
            float[] heights, int heightWidth, int heightHeight, float heightCell, float originX, float originZ,
            float seaLevel, IReadOnlyList<Inputs.Road> roads, IReadOnlyList<Inputs.Street> streets, int siteIndex)
        {
            var grid = new WalkGrid
            {
                MinX = settlement.CenterX - settlement.HalfExtentX - MarginMeters,
                MinZ = settlement.CenterZ - settlement.HalfExtentZ - MarginMeters
            };
            grid.Columns = Math.Max(4, (int)Math.Ceiling((settlement.HalfExtentX * 2f + MarginMeters * 2f) /
                                                         CellSizeMeters));
            grid.Rows = Math.Max(4, (int)Math.Ceiling((settlement.HalfExtentZ * 2f + MarginMeters * 2f) /
                                                     CellSizeMeters));
            grid.Heights = new float[grid.CellCount];
            grid.Flags = new byte[grid.CellCount];

            for (var cell = 0; cell < grid.CellCount; cell++)
            {
                var x = grid.CenterX(cell);
                var z = grid.CenterZ(cell);
                grid.Heights[cell] = SampleHeight(heights, heightWidth, heightHeight, heightCell, originX, originZ, x, z);

                var half = CellSizeMeters * 0.5f;
                var sx = (SampleHeight(heights, heightWidth, heightHeight, heightCell, originX, originZ, x + half, z) -
                          SampleHeight(heights, heightWidth, heightHeight, heightCell, originX, originZ, x - half, z)) /
                         CellSizeMeters;
                var sz = (SampleHeight(heights, heightWidth, heightHeight, heightCell, originX, originZ, x, z + half) -
                          SampleHeight(heights, heightWidth, heightHeight, heightCell, originX, originZ, x, z - half)) /
                         CellSizeMeters;
                var slope = MathF.Sqrt(sx * sx + sz * sz);
                var dry = grid.Heights[cell] > seaLevel + 0.4f;
                if (!dry) grid.Flags[cell] |= 8;
                if (dry && slope <= MaxSlopeRatio) grid.Flags[cell] |= 1;
            }

            MarkStreets(grid, streets, siteIndex);
            MarkHighways(grid, roads);
            MarkBuildings(grid, houses);
            return grid;
        }

        private static float SampleHeight(float[] heights, int width, int height, float cell, float originX,
            float originZ, float x, float z)
        {
            var fx = (x - originX) / cell;
            var fz = (z - originZ) / cell;
            if (fx < 0f || fz < 0f || fx > width - 1 || fz > height - 1) return float.MinValue / 4f;
            var x0 = (int)Math.Floor(fx);
            var z0 = (int)Math.Floor(fz);
            if (x0 >= width - 1) x0 = width - 2;
            if (z0 >= height - 1) z0 = height - 2;
            var tx = fx - x0;
            var tz = fz - z0;
            var h00 = heights[z0 * width + x0];
            var h10 = heights[z0 * width + x0 + 1];
            var h01 = heights[(z0 + 1) * width + x0];
            var h11 = heights[(z0 + 1) * width + x0 + 1];
            var top = h00 + (h10 - h00) * tx;
            var bottom = h01 + (h11 - h01) * tx;
            return top + (bottom - top) * tz;
        }

        private static void MarkStreets(WalkGrid grid, IReadOnlyList<Inputs.Street> streets, int siteIndex)
        {
            if (streets == null) return;
            foreach (var street in streets)
            {
                if (street.SiteIndex != siteIndex) continue;
                var segment = street.Segment();
                grid.MarkSegment(segment.X1, segment.Z1, segment.X2, segment.Z2,
                    Math.Max(3f, street.HalfWidth + 2f), true);
            }
        }

        private static void MarkHighways(WalkGrid grid, IReadOnlyList<Inputs.Road> roads)
        {
            if (roads == null) return;
            foreach (var road in roads)
            {
                var halfWidth = Math.Max(4f, road.Width * 0.5f + 1.5f);
                for (var i = 0; i + 1 < road.Points.Count; i++)
                {
                    var a = road.Points[i];
                    var b = road.Points[i + 1];
                    if (!grid.SegmentTouches(a.X, a.Z, b.X, b.Z, halfWidth + CellSizeMeters)) continue;
                    grid.MarkSegment(a.X, a.Z, b.X, b.Z, halfWidth, true);
                }
            }
        }

        private void MarkSegment(float x1, float z1, float x2, float z2, float radius, bool road)
        {
            var minColumn = (int)Math.Floor((Math.Min(x1, x2) - radius - MinX) / CellSizeMeters);
            var maxColumn = (int)Math.Ceiling((Math.Max(x1, x2) + radius - MinX) / CellSizeMeters);
            var minRow = (int)Math.Floor((Math.Min(z1, z2) - radius - MinZ) / CellSizeMeters);
            var maxRow = (int)Math.Ceiling((Math.Max(z1, z2) + radius - MinZ) / CellSizeMeters);
            if (minColumn < 0) minColumn = 0;
            if (minRow < 0) minRow = 0;
            if (maxColumn >= Columns) maxColumn = Columns - 1;
            if (maxRow >= Rows) maxRow = Rows - 1;

            var radiusSquared = radius * radius;
            for (var row = minRow; row <= maxRow; row++)
            {
                for (var column = minColumn; column <= maxColumn; column++)
                {
                    var x = CenterX(row * Columns + column);
                    var z = CenterZ(row * Columns + column);
                    if (DistanceToSegmentSquared(x, z, x1, z1, x2, z2) > radiusSquared) continue;
                    var cell = row * Columns + column;
                    gridFlagsSet(Flags, cell, road);
                }
            }
        }

        private static void gridFlagsSet(byte[] flags, int cell, bool road)
        {
            flags[cell] |= 1;
            if (road) flags[cell] |= 2;
        }

        private bool SegmentTouches(float x1, float z1, float x2, float z2, float radius)
        {
            return Math.Max(x1, x2) + radius >= MinX && Math.Min(x1, x2) - radius <= MaxX &&
                   Math.Max(z1, z2) + radius >= MinZ && Math.Min(z1, z2) - radius <= MaxZ;
        }

        private static float DistanceToSegmentSquared(float px, float pz, float x1, float z1, float x2, float z2)
        {
            var dx = x2 - x1;
            var dz = z2 - z1;
            var lengthSquared = dx * dx + dz * dz;
            if (lengthSquared <= 0.0001f)
            {
                var ax = px - x1;
                var az = pz - z1;
                return ax * ax + az * az;
            }

            var t = ((px - x1) * dx + (pz - z1) * dz) / lengthSquared;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            var cx = px - (x1 + dx * t);
            var cz = pz - (z1 + dz * t);
            return cx * cx + cz * cz;
        }

        private static void MarkBuildings(WalkGrid grid, IReadOnlyList<HouseRecord> houses)
        {
            foreach (var house in houses) grid.MarkBuilding(house);
        }

        private void MarkBuilding(in HouseRecord house)
        {
            var halfX = house.FootprintX * 0.5f + AgentRadiusMeters;
            var halfZ = house.FootprintZ * 0.5f + AgentRadiusMeters;
            var radius = MathF.Sqrt(halfX * halfX + halfZ * halfZ);
            var yaw = house.YawDegrees * MathF.PI / 180f;
            var sin = MathF.Sin(yaw);
            var cos = MathF.Cos(yaw);

            var minColumn = (int)Math.Floor((house.X - radius - MinX) / CellSizeMeters);
            var maxColumn = (int)Math.Ceiling((house.X + radius - MinX) / CellSizeMeters);
            var minRow = (int)Math.Floor((house.Z - radius - MinZ) / CellSizeMeters);
            var maxRow = (int)Math.Ceiling((house.Z + radius - MinZ) / CellSizeMeters);
            if (minColumn < 0) minColumn = 0;
            if (minRow < 0) minRow = 0;
            if (maxColumn >= Columns) maxColumn = Columns - 1;
            if (maxRow >= Rows) maxRow = Rows - 1;

            for (var row = minRow; row <= maxRow; row++)
            {
                for (var column = minColumn; column <= maxColumn; column++)
                {
                    var dx = CenterX(row * Columns + column) - house.X;
                    var dz = CenterZ(row * Columns + column) - house.Z;
                    var localX = dx * cos + dz * sin;
                    var localZ = -dx * sin + dz * cos;
                    if (Math.Abs(localX) > halfX || Math.Abs(localZ) > halfZ) continue;
                    var cell = row * Columns + column;
                    Flags[cell] = (byte)((Flags[cell] & ~1) | 4);
                }
            }
        }
    }
}
