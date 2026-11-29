// ChainInputs.cs — loads the recorded seed-1 world chain and city layout. The one height sampler the
// sandbox is allowed to use is Sim/HeightGrid.cs (split out so sibling labs can link it); this class owns
// its instance. The 15 m recorded .f32 grid replaces a Terrain: no Terrain is ever registered, no terrain
// stub is referenced.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Zombera.World.Population;

namespace Zombera.Sandbox.Inputs
{
    internal sealed class Site
    {
        public int Index;
        public ulong StableId;
        public string Id;
        public string Name;
        public string Kind;
        public float CenterX;
        public float CenterZ;
        public float HalfWidth;
        public float HalfDepth;
        public int LayoutSeed;
    }

    internal sealed class Building
    {
        public int SiteIndex;
        public int LotIndex;
        public string EntryId;
        public string District;
        public float X;
        public float Z;
        public float Yaw;
        public float FootprintX;
        public float FootprintZ;
        public float DoorX;
        public float DoorZ;
    }

    internal sealed class Road
    {
        public int Id;
        public string Kind;
        public float Width;
        public List<(float X, float Z)> Points = new();
    }

    internal sealed class Street
    {
        public int SiteIndex;
        public string Kind;
        public float Position;
        public float Min;
        public float Max;
        public float HalfWidth;

        /// <summary>Local street centreline as an XZ segment.</summary>
        public (float X1, float Z1, float X2, float Z2) Segment()
        {
            return Kind == "row"
                ? (Min, Position, Max, Position)
                : (Position, Min, Position, Max);
        }
    }

    internal sealed class Lot
    {
        public int SiteIndex;
        public string SiteName;
        public string District;
    }

    internal sealed class ChainInputs
    {
        public int Seed;
        public float SeaLevelWorldY;
        public int MapWidth;
        public int MapHeight;
        public float MapCellSize;
        public float OriginX;
        public float OriginZ;
        public List<Site> CitySites = new();
        public List<Site> LandmarkSites = new();
        public List<Building> Buildings = new();
        public List<Lot> Lots = new();
        public List<Road> Roads = new();
        public List<Street> Streets = new();
        public HouseBedroomTable Bedrooms = new();

        /// <summary>Archetype -> storeys from the plan assets; only consulted with `--storeys data`.</summary>
        public HouseStoreyTable Storeys = new();

        public int LayoutSeed;
        public string Root;

        private Sim.HeightGrid _grid;

        /// <summary>The recorded 15 m height samples, row-major; the walk grid and the map both sample these.</summary>
        public float[] Heights => _grid.Samples;

        /// <summary>The shared sampler (<c>Sim/HeightGrid.cs</c>, linkable by sibling labs).</summary>
        public Sim.HeightGrid Grid => _grid;

        public float HeightAt(float x, float z) => _grid.HeightAt(x, z);

        public static ChainInputs Load(string repoRoot, int seed)
        {
            var chain = Path.Combine(repoRoot, "artifacts", "offline-world", "chain", "seed-" + seed);
            var layout = Path.Combine(repoRoot, "artifacts", "offline-world", "city-layout", "seed-" + seed);
            if (!Directory.Exists(chain) || !Directory.Exists(layout))
                throw new DirectoryNotFoundException(
                    "seed-" + seed + " inputs are not recorded under artifacts/offline-world (chain=" + chain +
                    ", city-layout=" + layout + ")");

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var inputs = new ChainInputs { Seed = seed, Root = chain };

            var manifest = Read<ManifestDto>(Path.Combine(chain, "manifest.json"), options);
            inputs.SeaLevelWorldY = manifest.SeaLevelWorldY;
            inputs.MapWidth = manifest.Grid.Width;
            inputs.MapHeight = manifest.Grid.Height;
            inputs.MapCellSize = manifest.Grid.CellSizeMeters;
            inputs.OriginX = manifest.Grid.OriginXZ != null ? manifest.Grid.OriginXZ[0] : 0f;
            inputs.OriginZ = manifest.Grid.OriginXZ != null ? manifest.Grid.OriginXZ[1] : 0f;

            var sites = Read<SitesDto>(Path.Combine(chain, "sites.json"), options);
            inputs.CitySites = MapSites(sites.CitySites);
            inputs.LandmarkSites = MapSites(sites.LandmarkSites);

            var roads = Read<RoadsDto>(Path.Combine(chain, "roads-final.json"), options);
            foreach (var road in roads.Polylines)
            {
                if (road.PointsXZ == null || road.PointsXZ.Count < 2) continue;
                var mapped = new Road { Id = road.Id, Kind = road.RoadClass, Width = road.WidthMeters };
                foreach (var point in road.PointsXZ)
                    if (point != null && point.Length >= 2) mapped.Points.Add((point[0], point[1]));
                if (mapped.Points.Count >= 2) inputs.Roads.Add(mapped);
            }

            var streets = Read<StreetsDto>(Path.Combine(layout, "streets.json"), options);
            foreach (var street in streets.Streets)
            {
                inputs.Streets.Add(new Street
                {
                    SiteIndex = street.SiteIndex, Kind = street.Kind, Position = street.Position,
                    Min = street.Min, Max = street.Max, HalfWidth = street.HalfWidth
                });
            }

            var buildings = Read<BuildingsDto>(Path.Combine(layout, "buildings.json"), options);
            inputs.LayoutSeed = buildings.Seed;
            foreach (var building in buildings.Buildings)
            {
                inputs.Buildings.Add(new Building
                {
                    SiteIndex = building.SiteIndex,
                    LotIndex = building.LotIndex,
                    EntryId = building.EntryId,
                    District = building.District,
                    X = building.RootPos.X,
                    Z = building.RootPos.Y,
                    Yaw = building.FinalYawDeg,
                    FootprintX = Math.Max(2f, building.PlacedBounds.Width),
                    FootprintZ = Math.Max(2f, building.PlacedBounds.Height),
                    DoorX = building.DoorWorldXZ.X,
                    DoorZ = building.DoorWorldXZ.Y
                });
            }

            var lots = Read<LotsDto>(Path.Combine(layout, "lots.json"), options);
            foreach (var lot in lots.Lots)
            {
                inputs.Lots.Add(new Lot
                {
                    SiteIndex = lot.SiteIndex, SiteName = lot.SiteDisplayName, District = lot.DistrictType
                });
            }

            inputs.Bedrooms = LoadBedrooms(Path.Combine(
                AppContext.BaseDirectory, "Inputs", "house-plan-bedrooms.json"), options);
            inputs.Storeys = LoadStoreys(Path.Combine(
                AppContext.BaseDirectory, "data", "archetype-storeys.json"), options);
            var samples = Sim.HeightGrid.LoadSamples(Path.Combine(chain, Sim.HeightGrid.PostTunnelsFileName),
                inputs.MapWidth, inputs.MapHeight);
            inputs._grid = new Sim.HeightGrid(samples, inputs.MapWidth, inputs.MapHeight, inputs.MapCellSize,
                inputs.OriginX, inputs.OriginZ, inputs.SeaLevelWorldY);
            return inputs;
        }

        private static List<Site> MapSites(List<SiteDto> source)
        {
            var sites = new List<Site>();
            if (source == null) return sites;
            for (var i = 0; i < source.Count; i++)
            {
                var site = source[i];
                sites.Add(new Site
                {
                    Index = i,
                    StableId = site.StableId,
                    Id = site.StableId != 0UL ? "site-" + site.StableId.ToString(CultureInfo.InvariantCulture)
                        : "site-" + i.ToString(CultureInfo.InvariantCulture),
                    Name = string.IsNullOrEmpty(site.DisplayName) ? "site-" + i : site.DisplayName,
                    Kind = site.SiteType,
                    CenterX = site.CenterXZ[0],
                    CenterZ = site.CenterXZ[1],
                    HalfWidth = site.HalfWidthMeters,
                    HalfDepth = site.HalfDepthMeters,
                    LayoutSeed = site.LayoutSeed
                });
            }

            return sites;
        }

        private static HouseBedroomTable LoadBedrooms(string path, JsonSerializerOptions options)
        {
            var table = new HouseBedroomTable();
            if (!File.Exists(path)) return table;
            var dto = Read<BedroomPlansDto>(path, options);
            if (dto.Plans == null) return table;
            foreach (var pair in dto.Plans) table.Add(pair.Key, pair.Value.Bedrooms, pair.Value.PlanAsset);
            return table;
        }

        private static HouseStoreyTable LoadStoreys(string path, JsonSerializerOptions options)
        {
            var table = new HouseStoreyTable();
            if (!File.Exists(path)) return table;
            var dto = Read<StoreysFileDto>(path, options);
            if (dto.Archetypes == null) return table;
            foreach (var pair in dto.Archetypes)
                table.Add(pair.Key, pair.Value.Storeys, (float)(pair.Value.Width * pair.Value.CellSize),
                    (float)(pair.Value.Depth * pair.Value.CellSize));
            return table;
        }

        private static T Read<T>(string path, JsonSerializerOptions options)
        {
            using var stream = File.OpenRead(path);
            var value = JsonSerializer.Deserialize<T>(stream, options);
            if (value == null) throw new InvalidDataException("empty JSON: " + path);
            return value;
        }
    }
}
