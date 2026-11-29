// HouseLab.cs — the lab-side house layer: an IHouseRecord adapter over the recorded city-layout
// buildings, the two real interior stores, and the player-home pick.
//
// WHY THE STORES ARE LINKED WITH A SHIM: HouseDoorStateStore is pure C#. HouseOwnershipStore is pure C#
// too, except BuildStableKey(HouseInstance), and the shipped HouseInstance embeds Quaternion/Bounds/
// HousePlanData. Sim\ProductShims.cs supplies the three members that method reads (Id, Position,
// ArchetypeKey), so both stores run as shipped. No source is copied or edited.
//
// THE PLAYER HOME IS READ, NOT LINKED: live's PlayerSpawner.SpawnPipeline resolves a city spawn first
// (SpawnPointSelector.TrySelectCitySpawn: the LARGEST city site by half-width x half-depth, inset 15%,
// 5x5 samples, lowest terrain steepness wins), then PlayerSpawner.HouseSpawn gathers houses within 120 m
// and takes the first HouseSpawnPicker pose that passes a NavMesh snap and a footprint containment test,
// then claims it with HouseRegistry.SetOwner(houseId, HouseOwner.Player). The recorded replica has no
// house plans and the sandbox has no NavMesh, so the lab keeps the first two steps and takes the NEAREST
// house in the 120 m ring instead of the picker's seed-hash order. That difference is recorded in
// PHASE1.md as a stand-in, not hidden.

using System;
using System.Collections.Generic;
using Zombera.Interiors;
using Zombera.Sandbox.Inputs;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    /// <summary>Everything the lab needs from a house: identity, position, plan shape and doors.</summary>
    internal interface IHouseRecord
    {
        int Id { get; }
        string CityId { get; }
        float X { get; }
        float Z { get; }
        float YawDegrees { get; }
        string Archetype { get; }
        int Storeys { get; }
        int DoorCount { get; }
        bool Residential { get; }
        float FootprintX { get; }
        float FootprintZ { get; }
    }

    /// <summary>Adapter over one recorded <see cref="HouseRecord" /> plus its registration-order id.</summary>
    internal sealed class LabHouse : IHouseRecord
    {
        private readonly HouseRecord _record;

        public LabHouse(int id, int cityHouseIndex, string cityId, in HouseRecord record)
        {
            Id = id;
            CityHouseIndex = cityHouseIndex;
            CityId = cityId;
            _record = record;
        }

        public int Id { get; }

        /// <summary>
        ///     Save-stable identity from <see cref="HouseOwnershipStore.BuildStableKey" />, computed once in
        ///     <see cref="HouseLab.Build" /> and reused by every consumer (including the resident snapshot).
        /// </summary>
        public string StableKey { get; internal set; }

        /// <summary>Index of this record inside its city's <c>HouseRecord</c> list (the model's house id).</summary>
        public int CityHouseIndex { get; }

        public string CityId { get; }
        public float X => _record.X;
        public float Z => _record.Z;
        public float YawDegrees => _record.YawDegrees;
        public string Archetype => _record.Archetype;
        public int Storeys => _record.Storeys;

        /// <summary>The export records one front door (DoorX/DoorZ); the lab keeps that count.</summary>
        public int DoorCount => 1;
        public bool Residential => _record.Residential;
        public float FootprintX => _record.FootprintX;
        public float FootprintZ => _record.FootprintZ;

        public HouseIdentityData ToIdentityData()
        {
            return new HouseIdentityData(null, 0, null, -1, _record.X, 0f, _record.Z, _record.Archetype);
        }

        /// <summary>True when the XZ point is inside the yawed footprint grown by <paramref name="margin" />.</summary>
        public bool ContainsXZ(float x, float z, float margin)
        {
            var radians = -_record.YawDegrees * MathF.PI / 180f;
            var dx = x - _record.X;
            var dz = z - _record.Z;
            var cos = MathF.Cos(radians);
            var sin = MathF.Sin(radians);
            var localX = dx * cos - dz * sin;
            var localZ = dx * sin + dz * cos;
            return MathF.Abs(localX) <= _record.FootprintX * 0.5f + margin &&
                   MathF.Abs(localZ) <= _record.FootprintZ * 0.5f + margin;
        }
    }

    /// <summary>The whole run's houses, registered in the shipped stores, plus the claimed player home.</summary>
    internal sealed class HouseLab
    {
        /// <summary>PlayerSpawner._houseSearchRadius default.</summary>
        public const float HouseSearchRadius = 120f;

        /// <summary>PlayerSpawner._houseMaxCandidates default.</summary>
        public const int HouseMaxCandidates = 8;

        /// <summary>SpawnPointSelector.CitySpawnEdgeMargin.</summary>
        public const float CitySpawnEdgeMargin = 0.15f;

        private readonly Dictionary<string, List<LabHouse>> _byCity = new(StringComparer.Ordinal);

        public readonly List<LabHouse> Houses = new(8192);
        public readonly HouseOwnershipStore Ownership = new();
        public readonly HouseDoorStateStore Doors = new();

        public LabHouse PlayerHome { get; private set; }

        /// <summary>The flattest inset sample the home search used; exposed so `drift` can cite the centre.</summary>
        public (float X, float Z) PlayerHomeSearchCentre { get; private set; }

        public IReadOnlyList<LabHouse> CityHouses(string cityId) =>
            _byCity.TryGetValue(cityId, out var list) ? list : Array.Empty<LabHouse>();

        /// <summary>City id -> (city house index -> lab id), so an event can name the same house as the adapter.</summary>
        public Dictionary<string, int[]> HouseIdsByCity()
        {
            var map = new Dictionary<string, int[]>(_byCity.Count, StringComparer.Ordinal);
            foreach (var pair in _byCity)
            {
                var ids = new int[_byCity[pair.Key].Count];
                for (var i = 0; i < ids.Length; i++) ids[i] = _byCity[pair.Key][i].Id;
                map[pair.Key] = ids;
            }

            return map;
        }

        /// <summary>Registers every city's houses under the exported id, in city order then record order.</summary>
        public static HouseLab Build(IReadOnlyList<CityRuntime> cities)
        {
            var definitions = new List<CityDefinition>(cities.Count);
            for (var i = 0; i < cities.Count; i++) definitions.Add(cities[i].Definition);
            return Build(definitions);
        }

        /// <summary>Same registration over bare definitions, so `drift` need not build a CityRuntime.</summary>
        public static HouseLab Build(IReadOnlyList<CityDefinition> definitions)
        {
            var lab = new HouseLab();
            var id = 0;
            foreach (var city in definitions)
            {
                var list = new List<LabHouse>(city.Houses.Count);
                for (var h = 0; h < city.Houses.Count; h++)
                {
                    var record = city.Houses[h];
                    var house = new LabHouse(++id, h, city.Settlement.Id, in record);
                    list.Add(house);
                    lab.Houses.Add(house);
                    var key = HouseOwnershipStore.BuildStableKey(house.ToIdentityData());
                    house.StableKey = key;
                    lab.Ownership.OnHouseRegistered(house.Id, key);
                    lab.Doors.OnHouseRegistered(house.Id, key);
                }

                lab._byCity[city.Settlement.Id] = list;
            }

            return lab;
        }

        /// <summary>
        ///     Picks the player home the way live resolves its spawn: the largest city site, the flattest
        ///     5x5 inset sample, then the nearest house within 120 m. Returns null when the largest site has
        ///     no houses.
        /// </summary>
        public LabHouse ChoosePlayerHome(ChainInputs inputs, IReadOnlyList<CityRuntime> cities)
        {
            var definitions = new List<CityDefinition>(cities.Count);
            for (var i = 0; i < cities.Count; i++) definitions.Add(cities[i].Definition);
            return ChoosePlayerHome(inputs, definitions);
        }

        /// <summary>Definition-only overload: same pick, no CityRuntime/population needed.</summary>
        public LabHouse ChoosePlayerHome(ChainInputs inputs, IReadOnlyList<CityDefinition> cities)
        {
            Site target = null;
            var bestArea = -1f;
            foreach (var site in inputs.CitySites)
            {
                var area = MathF.Max(1f, site.HalfWidth) * MathF.Max(1f, site.HalfDepth);
                if (area <= bestArea) continue;
                bestArea = area;
                target = site;
            }

            if (target == null) return null;
            var city = FindCity(cities, target.Id);
            if (city == null) return null;

            var centre = FlattestCitySpawn(inputs, target, 24);
            PlayerHomeSearchCentre = centre;
            var houses = CityHouses(city.Settlement.Id);
            if (houses.Count == 0) return null;

            PlayerHome = NearestHouse(houses, centre.X, centre.Z, HouseSearchRadius);
            if (PlayerHome == null) PlayerHome = NearestHouse(houses, centre.X, centre.Z, float.MaxValue);
            if (PlayerHome == null) return null;

            Ownership.SetOwner(PlayerHome.Id, HouseOwner.Player);
            return PlayerHome;
        }

        /// <summary>Claims the home in the PRODUCT model too, so its family is evicted exactly as live does.</summary>
        public bool ClaimInPopulation(CityRuntime city)
        {
            if (PlayerHome == null || PlayerHome.CityId != city.Settlement.Id) return false;
            city.Store.OnHouseOwnershipChanged(city.Definition.Houses, PlayerHome.CityHouseIndex,
                ownedByPlayer: true);
            return true;
        }

        /// <summary>True when the point sits inside the player home's footprint grown by <paramref name="margin" />.</summary>
        public bool InsidePlayerHome(float x, float z, float margin)
        {
            return PlayerHome != null && PlayerHome.ContainsXZ(x, z, margin);
        }

        /// <summary>
        ///     Flattest point of the live 5x5 inset sampling grid, measured from the recorded heights with
        ///     the same central-difference steepness GetSteepness approximates.
        /// </summary>
        public static (float X, float Z) FlattestCitySpawn(ChainInputs inputs, Site site, int samples)
        {
            var minX = Lerp(site.CenterX - site.HalfWidth, site.CenterX + site.HalfWidth, CitySpawnEdgeMargin);
            var maxX = Lerp(site.CenterX - site.HalfWidth, site.CenterX + site.HalfWidth,
                1f - CitySpawnEdgeMargin);
            var minZ = Lerp(site.CenterZ - site.HalfDepth, site.CenterZ + site.HalfDepth, CitySpawnEdgeMargin);
            var maxZ = Lerp(site.CenterZ - site.HalfDepth, site.CenterZ + site.HalfDepth,
                1f - CitySpawnEdgeMargin);

            var side = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(MathF.Max(1, samples))), 1, 16);
            var bestSlope = float.PositiveInfinity;
            var bestX = site.CenterX;
            var bestZ = site.CenterZ;
            for (var ix = 0; ix < side; ix++)
            {
                for (var iz = 0; iz < side; iz++)
                {
                    var nx = side <= 1 ? 0.5f : ix / (side - 1f);
                    var nz = side <= 1 ? 0.5f : iz / (side - 1f);
                    var x = Lerp(minX, maxX, nx);
                    var z = Lerp(minZ, maxZ, nz);
                    var slope = SteepnessDegrees(inputs, x, z);
                    if (slope >= bestSlope) continue;
                    bestSlope = slope;
                    bestX = x;
                    bestZ = z;
                }
            }

            return (bestX, bestZ);
        }

        /// <summary>Terrain steepness in degrees from two central differences on the 15 m height grid.</summary>
        public static float SteepnessDegrees(ChainInputs inputs, float x, float z)
        {
            var step = inputs.MapCellSize;
            var dx = (inputs.HeightAt(x + step, z) - inputs.HeightAt(x - step, z)) / (2f * step);
            var dz = (inputs.HeightAt(x, z + step) - inputs.HeightAt(x, z - step)) / (2f * step);
            return MathF.Atan(MathF.Sqrt(dx * dx + dz * dz)) * 180f / MathF.PI;
        }

        private static LabHouse NearestHouse(IReadOnlyList<LabHouse> houses, float x, float z, float radius)
        {
            var radiusSquared = radius * radius;
            LabHouse best = null;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                var distance = FootprintDistanceSquared(house, x, z);
                if (distance > radiusSquared || distance >= bestDistance) continue;
                bestDistance = distance;
                best = house;
                if (bestDistance <= 0f) break;
            }

            return best;
        }

        private static float FootprintDistanceSquared(LabHouse house, float x, float z)
        {
            var halfX = house.FootprintX * 0.5f;
            var halfZ = house.FootprintZ * 0.5f;
            var dx = MathF.Max(MathF.Abs(x - house.X) - halfX, 0f);
            var dz = MathF.Max(MathF.Abs(z - house.Z) - halfZ, 0f);
            return dx * dx + dz * dz;
        }

        private static CityDefinition FindCity(IReadOnlyList<CityDefinition> cities, string siteId)
        {
            for (var i = 0; i < cities.Count; i++)
                if (string.Equals(cities[i].Settlement.Id, siteId, StringComparison.Ordinal)) return cities[i];
            return null;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    }
}
