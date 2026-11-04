// Recorded seed-1 world: the 15 m chain heightfield resampled onto the live 1.953125 m
// lattice, plus the city-layout vectors. Picks ONE 1 km core tile deterministically.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Zombera.Landscaping;
using Zombera.Sandbox.Sim;

namespace Zombera.LandscapingLab.World
{
    internal sealed class WorldData
    {
        public const int TileSamples = LandscapeConstants.SamplesPerTile;
        public const int EdgeSamples = LandscapeConstants.CellsPerTileEdge;
        public const float Pitch = LandscapeConstants.SamplePitch;

        public int Seed;
        public string RepoRoot;
        public HeightGrid Terrain;
        public List<StreetSegment> Streets;
        public List<LotRecord> Lots;
        public List<BuildingRecord> Buildings;

        public int TileX;
        public int TileZ;
        public double TileStreetLength;
        public int TileLotCount;
        public double TileRelief;
        public int RawTileX;
        public int RawTileZ;
        public double RawTileStreetLength;

        public float SeaLevel => Terrain.SeaLevelWorldY;

        public static WorldData Load(string repoRoot, string dataRoot, int seed)
        {
            var world = new WorldData { Seed = seed, RepoRoot = repoRoot };
            world.Terrain = HeightGrid.LoadChain(dataRoot, seed);
            string layout = Path.Combine(dataRoot, "artifacts", "offline-world", "city-layout", "seed-" + seed);
            world.Streets = CityLayout.LoadStreets(Path.Combine(layout, "streets.json"));
            world.Lots = CityLayout.LoadLots(Path.Combine(layout, "lots.json"));
            world.Buildings = CityLayout.LoadBuildings(Path.Combine(layout, "buildings.json"));
            if (world.Streets.Count == 0 || world.Lots.Count == 0)
                throw new InvalidDataException("city layout has no streets or lots");
            world.SelectTile();
            return world;
        }

        private void SelectTile()
        {
            var lengths = new double[100];
            var lotCounts = new int[100];
            var relief = new double[100];
            var aboveSea = new bool[100];
            for (int tz = 0; tz < 10; tz++)
            {
                for (int tx = 0; tx < 10; tx++)
                {
                    int i = tz * 10 + tx;
                    lengths[i] = StreetLengthInTile(tx, tz);
                    lotCounts[i] = CountLotsInTile(tx, tz);
                    Relief(tx, tz, out double min, out double max);
                    relief[i] = max - min;
                    aboveSea[i] = min > SeaLevel;
                }
            }

            bool found = false;
            bool rawFound = false;
            for (int tz = 0; tz < 10; tz++)
            {
                for (int tx = 0; tx < 10; tx++)
                {
                    int i = tz * 10 + tx;
                    if (lengths[i] <= 0.0 || lotCounts[i] == 0 || !aboveSea[i]) continue;
                    if (!rawFound || lengths[i] > RawTileStreetLength)
                    {
                        rawFound = true;
                        RawTileX = tx;
                        RawTileZ = tz;
                        RawTileStreetLength = lengths[i];
                    }

                    if (relief[i] < 5.0) continue;
                    if (!PadViable(tx, tz)) continue;
                    if (!found || lengths[i] > TileStreetLength)
                    {
                        found = true;
                        TileX = tx;
                        TileZ = tz;
                        TileStreetLength = lengths[i];
                        TileLotCount = lotCounts[i];
                        TileRelief = relief[i];
                    }
                }
            }

            if (!found)
            {
                if (!rawFound) throw new InvalidDataException("no core tile has streets, lots and land above sea level");
                TileX = RawTileX;
                TileZ = RawTileZ;
                TileStreetLength = RawTileStreetLength;
                TileLotCount = CountLotsInTile(TileX, TileZ);
                Relief(TileX, TileZ, out double min, out double max);
                TileRelief = max - min;
            }
        }

        private bool PadViable(int tx, int tz)
        {
            try
            {
                PlacementSearch.FindPadInTile(this, tx, tz, out _);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        public double StreetLengthInTile(int tx, int tz)
        {
            double x0 = tx * 1000.0;
            double x1 = x0 + 1000.0;
            double z0 = tz * 1000.0;
            double z1 = z0 + 1000.0;
            double length = 0.0;
            foreach (StreetSegment street in Streets)
            {
                if (street.IsColumn)
                {
                    if (street.Position < x0 || street.Position >= x1) continue;
                    length += Overlap(street.Min, street.Max, z0, z1);
                }
                else
                {
                    if (street.Position < z0 || street.Position >= z1) continue;
                    length += Overlap(street.Min, street.Max, x0, x1);
                }
            }

            return length;
        }

        private int CountLotsInTile(int tx, int tz)
        {
            double x0 = tx * 1000.0;
            double x1 = x0 + 1000.0;
            double z0 = tz * 1000.0;
            double z1 = z0 + 1000.0;
            int count = 0;
            foreach (LotRecord lot in Lots)
            {
                if (lot.Intersects((float)x0, (float)z0, (float)x1, (float)z1)) count++;
            }

            return count;
        }

        private void Relief(int tx, int tz, out double min, out double max)
        {
            min = double.MaxValue;
            max = double.MinValue;
            for (int z = 0; z <= 8; z++)
            {
                for (int x = 0; x <= 8; x++)
                {
                    double h = HeightAtWorld(tx * 1000.0 + x * 125.0, tz * 1000.0 + z * 125.0);
                    if (h < min) min = h;
                    if (h > max) max = h;
                }
            }
        }

        private static double Overlap(double a0, double a1, double b0, double b1)
        {
            double start = a0 > b0 ? a0 : b0;
            double end = a1 < b1 ? a1 : b1;
            return end > start ? end - start : 0.0;
        }

        public float HeightAtWorld(double x, double z)
        {
            return Terrain.HeightAt((float)x, (float)z);
        }

        public HeightPatch BuildPatch(int originX, int originZ, int width, int height)
        {
            var patch = new HeightPatch(originX, originZ, width, height);
            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    patch.Metres[z * width + x] = HeightAtWorld((originX + x) * Pitch, (originZ + z) * Pitch);
                }
            }

            return patch;
        }

        public HeightPatch BuildPatchAround(float minX, float minZ, float maxX, float maxZ, float extra)
        {
            int originX = (int)Math.Floor((minX - extra) / Pitch) - 1;
            int originZ = (int)Math.Floor((minZ - extra) / Pitch) - 1;
            int endX = (int)Math.Ceiling((maxX + extra) / Pitch) + 1;
            int endZ = (int)Math.Ceiling((maxZ + extra) / Pitch) + 1;
            return BuildPatch(originX, originZ, endX - originX + 1, endZ - originZ + 1);
        }

        public HeightPatch BuildTilePatch(int tileX, int tileZ)
        {
            return BuildPatch(tileX * EdgeSamples, tileZ * EdgeSamples, TileSamples, TileSamples);
        }

        public List<StreetSegment> StreetsInTile(int tileX, int tileZ)
        {
            double x0 = tileX * 1000.0;
            double x1 = x0 + 1000.0;
            double z0 = tileZ * 1000.0;
            double z1 = z0 + 1000.0;
            var list = new List<StreetSegment>();
            foreach (StreetSegment street in Streets)
            {
                float minX = Math.Min(street.StartX, street.EndX) - street.HalfWidth - 2f;
                float maxX = Math.Max(street.StartX, street.EndX) + street.HalfWidth + 2f;
                float minZ = Math.Min(street.StartZ, street.EndZ) - street.HalfWidth - 2f;
                float maxZ = Math.Max(street.StartZ, street.EndZ) + street.HalfWidth + 2f;
                if (maxX < x0 || minX > x1 || maxZ < z0 || minZ > z1) continue;
                list.Add(street);
            }

            return list;
        }

        public List<StreetSegment> StreetsNear(float minX, float minZ, float maxX, float maxZ, float margin)
        {
            var list = new List<StreetSegment>();
            foreach (StreetSegment street in Streets)
            {
                float streetMinX = Math.Min(street.StartX, street.EndX) - street.HalfWidth - margin;
                float streetMaxX = Math.Max(street.StartX, street.EndX) + street.HalfWidth + margin;
                float streetMinZ = Math.Min(street.StartZ, street.EndZ) - street.HalfWidth - margin;
                float streetMaxZ = Math.Max(street.StartZ, street.EndZ) + street.HalfWidth + margin;
                if (streetMaxX < minX || streetMinX > maxX || streetMaxZ < minZ || streetMinZ > maxZ) continue;
                list.Add(street);
            }

            return list;
        }

        public List<BuildingRecord> BuildingsNear(float minX, float minZ, float maxX, float maxZ, float margin)
        {
            var list = new List<BuildingRecord>();
            foreach (BuildingRecord building in Buildings)
            {
                if (building.X > maxX + margin || building.X + building.Width < minX - margin) continue;
                if (building.Z > maxZ + margin || building.Z + building.Height < minZ - margin) continue;
                list.Add(building);
            }

            return list;
        }

        public List<LotRecord> LotsNear(float minX, float minZ, float maxX, float maxZ, float margin)
        {
            var list = new List<LotRecord>();
            foreach (LotRecord lot in Lots)
            {
                if (lot.Intersects(minX - margin, minZ - margin, maxX + margin, maxZ + margin)) list.Add(lot);
            }

            return list;
        }

        public bool InsideTile(float x, float z, float margin)
        {
            double x0 = TileX * 1000.0 + margin;
            double x1 = (TileX + 1) * 1000.0 - margin;
            double z0 = TileZ * 1000.0 + margin;
            double z1 = (TileZ + 1) * 1000.0 - margin;
            return x >= x0 && x <= x1 && z >= z0 && z <= z1;
        }

        public string DescribeTile()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "tile=({0},{1}) window=[{2},{3}]x[{4},{5}] streetKm={6:0.000} lots={7} reliefM={8:0.0}",
                TileX, TileZ, TileX * 1000, (TileX + 1) * 1000, TileZ * 1000, (TileZ + 1) * 1000,
                TileStreetLength / 1000.0, TileLotCount, TileRelief);
        }
    }
}
