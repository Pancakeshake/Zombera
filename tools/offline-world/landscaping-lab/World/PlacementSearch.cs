// Deterministic placement of scenario brushes on the chosen tile: sloped pad near a
// street, a clear trench corridor, a rough smooth disc, a seam point and a 2x2-cell pit.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Landscaping;

namespace Zombera.LandscapingLab.World
{
    internal struct Placement
    {
        public float X;
        public float Z;
        public float Yaw;
    }

    internal static class PlacementSearch
    {
        /// <summary>
        /// Picks the steepest clear 12x8 m pad site within 150 m of a street centreline. The
        /// recorded city pads are flat, so the slope is on the hillside and "near" is a 150 m band.
        /// </summary>
        public static Placement FindPad(WorldData world, out float slopeDegrees)
        {
            return FindPadInTile(world, world.TileX, world.TileZ, out slopeDegrees);
        }

        public static Placement FindPadInTile(WorldData world, int tileX, int tileZ, out float slopeDegrees)
        {
            slopeDegrees = 0f;
            Placement best = default;
            bool found = false;
            float bestScore = float.MaxValue;
            List<StreetSegment> streets = world.StreetsNear(tileX * 1000f, tileZ * 1000f,
                                                            (tileX + 1) * 1000f, (tileZ + 1) * 1000f, 0f);
            for (float z = tileZ * 1000f + 20f; z <= (tileZ + 1) * 1000f - 20f; z += 6f)
            {
                for (float x = tileX * 1000f + 20f; x <= (tileX + 1) * 1000f - 20f; x += 6f)
                {
                    float slope = world.Terrain.SlopeDegreesAt(x, z);
                    if (slope < 2f) continue;
                    // A pad reads as sloped without being a cliff: target a gentle 10 deg bank.
                    float score = Math.Abs(slope - 10f);
                    if (found && score >= bestScore - 1e-4f) continue;
                    float distance = NearestStreet(streets, x, z);
                    if (distance > 150f) continue;
                    var candidate = new Placement { X = x, Z = z, Yaw = 30f };
                    BrushShape brush = BrushShape.Rect(x, z, 12f, 8f, 30f, 2f);
                    if (!IsClear(world, brush)) continue;
                    found = true;
                    best = candidate;
                    slopeDegrees = slope;
                    bestScore = score;
                }
            }

            if (!found)
                throw new InvalidDataException("no sloped clear pad site within 150 m of a street on tile " + tileX + "," + tileZ);
            return best;
        }

        public static float NearestStreet(List<StreetSegment> streets, float x, float z)
        {
            float best = float.MaxValue;
            foreach (StreetSegment street in streets)
            {
                float distance = (float)DistanceToSegment(x, z, street.StartX, street.StartZ, street.EndX, street.EndZ);
                if (distance < best) best = distance;
            }

            return best;
        }

        public static Placement FindCorridor(WorldData world, float width, float height)
        {
            Placement best = default;
            bool found = false;
            float bestSlope = float.MaxValue;
            for (int yawIndex = 0; yawIndex < 2; yawIndex++)
            {
                float yaw = yawIndex == 0 ? 0f : 90f;
                for (float z = 1000f * world.TileZ + 60f; z <= 1000f * world.TileZ + 940f; z += 10f)
                {
                    for (float x = 1000f * world.TileX + 60f; x <= 1000f * world.TileX + 940f; x += 10f)
                    {
                        // Snap the NARROW axis to a lattice line so the 2 m brush has a full-weight
                        // sample row: otherwise a 1 m core band can fall between two 1.95 m samples.
                        float sx = yaw == 0f ? Snap(x) : x;
                        float sz = yaw == 90f ? Snap(z) : z;
                        if (!world.InsideTile(sx, sz, 35f)) continue;
                        BrushShape brush = BrushShape.Rect(sx, sz, width, height, yaw, 0.5f);
                        if (!IsClear(world, brush)) continue;
                        float slope = MaxSlopeInBounds(world, brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ);
                        if (!found || slope < bestSlope - 1e-6f)
                        {
                            found = true;
                            best = new Placement { X = sx, Z = sz, Yaw = yaw };
                            bestSlope = slope;
                        }
                    }
                }
            }

            if (!found) throw new InvalidDataException("no clear " + width + "x" + height + " m corridor on tile");
            return best;
        }

        public static Placement FindSmooth(WorldData world, float radius)
        {
            Placement best = default;
            bool found = false;
            double bestVariance = double.MinValue;
            for (float z = 1000f * world.TileZ + 40f; z <= 1000f * world.TileZ + 960f; z += 10f)
            {
                for (float x = 1000f * world.TileX + 40f; x <= 1000f * world.TileX + 960f; x += 10f)
                {
                    if (!world.InsideTile(x, z, 30f)) continue;
                    BrushShape brush = BrushShape.Circle(x, z, radius, 0f);
                    if (!IsClear(world, brush)) continue;
                    double variance = VarianceInDisc(world, x, z, radius - 1f);
                    if (!found || variance > bestVariance + 1e-9)
                    {
                        found = true;
                        best = new Placement { X = x, Z = z, Yaw = 0f };
                        bestVariance = variance;
                    }
                }
            }

            if (!found) throw new InvalidDataException("no clear smooth disc on tile");
            return best;
        }

        public static Placement FindStreetPoint(WorldData world)
        {
            // Prefer a street point whose 20 m dig reaches at least one lot, so the Vandalism
            // lot-id report is exercised. Fall back to the longest interior segment.
            float px0 = world.TileX * 1000f + 30f;
            float px1 = (world.TileX + 1) * 1000f - 30f;
            float pz0 = world.TileZ * 1000f + 30f;
            float pz1 = (world.TileZ + 1) * 1000f - 30f;
            foreach (StreetSegment street in world.StreetsInTile(world.TileX, world.TileZ))
            {
                float sx0 = Math.Max(Math.Min(street.StartX, street.EndX), px0);
                float sx1 = Math.Min(Math.Max(street.StartX, street.EndX), px1);
                float sz0 = Math.Max(Math.Min(street.StartZ, street.EndZ), pz0);
                float sz1 = Math.Min(Math.Max(street.StartZ, street.EndZ), pz1);
                if (sx0 > sx1 || sz0 > sz1) continue;
                for (float t = 0f; t <= 1f; t += 0.1f)
                {
                    float x = sx0 + (sx1 - sx0) * t;
                    float z = sz0 + (sz1 - sz0) * t;
                    if (world.LotsNear(x - 21f, z - 21f, x + 21f, z + 21f, 0f).Count == 0) continue;
                    return new Placement { X = x, Z = z, Yaw = 0f };
                }
            }

            Placement best = default;
            double bestLength = 0.0;
            bool found = false;
            float x0 = world.TileX * 1000f + 30f;
            float x1 = (world.TileX + 1) * 1000f - 30f;
            float z0 = world.TileZ * 1000f + 30f;
            float z1 = (world.TileZ + 1) * 1000f - 30f;
            foreach (StreetSegment street in world.StreetsInTile(world.TileX, world.TileZ))
            {
                float startX = Math.Max(Math.Min(street.StartX, street.EndX), x0);
                float endX = Math.Min(Math.Max(street.StartX, street.EndX), x1);
                float startZ = Math.Max(Math.Min(street.StartZ, street.EndZ), z0);
                float endZ = Math.Min(Math.Max(street.StartZ, street.EndZ), z1);
                if (startX > endX || startZ > endZ) continue;
                double length = street.IsColumn ? endZ - startZ : endX - startX;
                if (!found || length > bestLength)
                {
                    found = true;
                    bestLength = length;
                    best = new Placement
                    {
                        X = street.IsColumn ? street.Position : (startX + endX) * 0.5f,
                        Z = street.IsColumn ? (startZ + endZ) * 0.5f : street.Position,
                        Yaw = 0f,
                    };
                }
            }

            if (!found) throw new InvalidDataException("no street interior point on tile");
            return best;
        }

        public static float FindSeamZ(WorldData world, float falloff)
        {
            float edgeX = (world.TileX + 1) * 1000f;
            float centre = world.TileZ * 1000f + 500f;
            for (int ring = 0; ring <= 40; ring++)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    float z = centre + sign * ring * 10f;
                    if (z < world.TileZ * 1000f + 30f || z > (world.TileZ + 1) * 1000f - 30f) continue;
                    BrushShape brush = BrushShape.Circle(edgeX, z, 15f, falloff);
                    if (IsClear(world, brush)) return z;
                }
            }

            throw new InvalidDataException("no unprotected seam point on the chosen tile edge");
        }

        public static void FindPitOrigin(WorldData world, out int originX, out int originZ)
        {
            int centreX = world.TileX * WorldData.EdgeSamples + 256;
            int centreZ = world.TileZ * WorldData.EdgeSamples + 256;
            for (int dz = -128; dz <= 128; dz++)
            {
                for (int dx = -128; dx <= 128; dx++)
                {
                    int sx = centreX + dx;
                    int sz = centreZ + dz;
                    if (sx < world.TileX * 512 + 8 || sx > (world.TileX + 1) * 512 - 8) continue;
                    if (sz < world.TileZ * 512 + 8 || sz > (world.TileZ + 1) * 512 - 8) continue;
                    if (CellAt(sx + 5) - CellAt(sx) != 1) continue;
                    if (CellAt(sz + 5) - CellAt(sz) != 1) continue;
                    originX = sx;
                    originZ = sz;
                    return;
                }
            }

            throw new InvalidDataException("no 6x6 sample rect spans exactly two job cells per axis");
        }

        public static void FindDepthPatch(WorldData world, int size, out int originX, out int originZ)
        {
            int centreX = world.TileX * WorldData.EdgeSamples + 256;
            int centreZ = world.TileZ * WorldData.EdgeSamples + 256;
            originX = centreX - size / 2;
            originZ = centreZ - size / 2;
        }

        private static float Snap(float metres)
        {
            return (float)(Math.Round(metres / WorldData.Pitch) * WorldData.Pitch);
        }

        private static int CellAt(int worldSample)
        {
            return (int)Math.Floor(WorldSampleGrid.MetresFromSample(worldSample) /
                                   (double)LandscapeConstants.CellSizeMeters);
        }

        public static bool IsClear(WorldData world, BrushShape brush)
        {
            int originX = (int)Math.Floor(brush.MinX / WorldData.Pitch);
            int originZ = (int)Math.Floor(brush.MinZ / WorldData.Pitch);
            int endX = (int)Math.Ceiling(brush.MaxX / WorldData.Pitch);
            int endZ = (int)Math.Ceiling(brush.MaxZ / WorldData.Pitch);
            List<StreetSegment> streets = world.StreetsNear(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ, 2f);
            List<BuildingRecord> buildings = world.BuildingsNear(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ, 2f);
            float water = world.SeaLevel + ProtectBuilder.WaterDepthMeters;
            for (int z = originZ; z <= endZ; z++)
            {
                float worldZ = WorldSampleGrid.MetresFromSample(z);
                for (int x = originX; x <= endX; x++)
                {
                    float worldX = WorldSampleGrid.MetresFromSample(x);
                    if (brush.Weight(worldX, worldZ) <= 0f) continue;
                    if (world.HeightAtWorld(worldX, worldZ) < water) return false;
                    if (!StreetClear(streets, worldX, worldZ)) return false;
                    if (!BuildingClear(buildings, worldX, worldZ)) return false;
                }
            }

            return true;
        }

        private static bool StreetClear(List<StreetSegment> streets, float x, float z)
        {
            foreach (StreetSegment street in streets)
            {
                double distance = DistanceToSegment(x, z, street.StartX, street.StartZ, street.EndX, street.EndZ);
                if (distance < street.HalfWidth + ProtectBuilder.StreetMargin + 0.01f) return false;
            }

            return true;
        }

        private static bool BuildingClear(List<BuildingRecord> buildings, float x, float z)
        {
            foreach (BuildingRecord building in buildings)
            {
                float margin = ProtectBuilder.BuildingMargin + 0.01f;
                if (x >= building.X - margin && x <= building.X + building.Width + margin &&
                    z >= building.Z - margin && z <= building.Z + building.Height + margin) return false;
            }

            return true;
        }

        private static double DistanceToSegment(float px, float pz, float ax, float az, float bx, float bz)
        {
            double vx = bx - ax;
            double vz = bz - az;
            double wx = px - ax;
            double wz = pz - az;
            double lengthSquared = vx * vx + vz * vz;
            double t = lengthSquared <= 1e-12 ? 0.0 : (wx * vx + wz * vz) / lengthSquared;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            double dx = px - (ax + t * vx);
            double dz = pz - (az + t * vz);
            return Math.Sqrt(dx * dx + dz * dz);
        }

        private static float MaxSlopeInBounds(WorldData world, float minX, float minZ, float maxX, float maxZ)
        {
            float max = 0f;
            float step = WorldData.Pitch;
            for (float z = minZ - step; z <= maxZ + step; z += step)
            {
                for (float x = minX - step; x <= maxX + step; x += step)
                {
                    float dx = (world.HeightAtWorld(x + step, z) - world.HeightAtWorld(x - step, z)) / (2f * step);
                    float dz = (world.HeightAtWorld(x, z + step) - world.HeightAtWorld(x, z - step)) / (2f * step);
                    float slope = (float)(Math.Atan(Math.Sqrt(dx * dx + dz * dz)) * 180.0 / Math.PI);
                    if (slope > max) max = slope;
                }
            }

            return max;
        }

        private static double VarianceInDisc(WorldData world, float cx, float cz, float radius)
        {
            double sum = 0.0;
            double sumSquares = 0.0;
            int count = 0;
            for (float z = cz - radius; z <= cz + radius; z += 1.0f)
            {
                for (float x = cx - radius; x <= cx + radius; x += 1.0f)
                {
                    double dx = x - cx;
                    double dz = z - cz;
                    if (dx * dx + dz * dz > radius * radius) continue;
                    double h = world.HeightAtWorld(x, z);
                    sum += h;
                    sumSquares += h * h;
                    count++;
                }
            }

            if (count == 0) return 0.0;
            double mean = sum / count;
            return sumSquares / count - mean * mean;
        }
    }
}
