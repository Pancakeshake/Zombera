// CityHouses.cs — maps the recorded city-layout buildings onto the real model's SettlementRecord /
// HouseRecord, assigns each house to a settlement exactly the way the live host does (first containing
// site box, then PopulationCityAssembler), and freezes PopulationService.CitySeed.

using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.World.Population;

namespace Zombera.Sandbox.Inputs
{
    internal sealed class CityDefinition
    {
        public SettlementRecord Settlement;
        public List<HouseRecord> Houses = new();
        public Site Site;
    }

    internal static class CityHouses
    {
        /// <summary>
        ///     Byte-for-byte copy of PopulationService.CitySeed (PopulationService.cs:441-451). Frozen by
        ///     the golden so a divergence fails loudly instead of quietly changing every city.
        /// </summary>
        public static int CitySeed(int seed, string cityId)
        {
            var hash = 2166136261u;
            for (var i = 0; i < cityId.Length; i++)
            {
                hash ^= cityId[i];
                hash *= 16777619u;
            }

            return seed + (int)(hash & 0x7FFFFFFF);
        }

        public static List<CityDefinition> Build(ChainInputs inputs, int seed, bool archetypeStoreys = false,
            bool planFootprint = false)
        {
            var settlements = new List<SettlementRecord>(inputs.CitySites.Count);
            foreach (var site in inputs.CitySites)
            {
                settlements.Add(new SettlementRecord
                {
                    Id = site.Id,
                    Name = site.Name,
                    Named = true,
                    RoadKey = -1,
                    CenterX = site.CenterX,
                    CenterZ = site.CenterZ,
                    HalfExtentX = Math.Max(50f, site.HalfWidth),
                    HalfExtentZ = Math.Max(50f, site.HalfDepth)
                });
            }

            var houses = new List<HouseRecord>(inputs.Buildings.Count);
            foreach (var building in inputs.Buildings)
                houses.Add(MapHouse(inputs, building, archetypeStoreys, planFootprint));

            // The live host calls this same product method after its source has filled SettlementId from the
            // site boxes, so grouping and the deterministic house order are the shipped rules, not ours.
            PopulationCityAssembler.Assign(settlements, houses);

            var byCity = new Dictionary<string, List<HouseRecord>>(StringComparer.Ordinal);
            foreach (var house in houses)
            {
                if (string.IsNullOrEmpty(house.SettlementId)) continue;
                if (!byCity.TryGetValue(house.SettlementId, out var list))
                {
                    list = new List<HouseRecord>(64);
                    byCity[house.SettlementId] = list;
                }

                list.Add(house);
            }

            var cities = new List<CityDefinition>();
            foreach (var settlement in settlements)
            {
                if (!byCity.TryGetValue(settlement.Id, out var cityHouses) || cityHouses.Count == 0) continue;
                cities.Add(new CityDefinition
                {
                    Settlement = settlement,
                    Houses = cityHouses,
                    Site = FindSite(inputs.CitySites, settlement.Id)
                });
            }

            return cities;
        }

        private static Site FindSite(List<Site> sites, string id)
        {
            for (var i = 0; i < sites.Count; i++)
                if (string.Equals(sites[i].Id, id, StringComparison.Ordinal)) return sites[i];
            return null;
        }

        private static HouseRecord MapHouse(ChainInputs inputs, Building building, bool archetypeStoreys,
            bool planFootprint)
        {
            var storeys = 1;
            if (archetypeStoreys && inputs.Storeys.TryGetStoreys(building.EntryId, out var planned))
                storeys = Math.Max(1, planned);

            var footprintX = Math.Max(2f, building.FootprintX);
            var footprintZ = Math.Max(2f, building.FootprintZ);
            // Live measures Area from the plan cells (HouseInstance.WorldBounds), not from the placed mesh
            // bounds the dump records. `--footprint plan` uses the same source, which matters to the
            // fallback's 150 m2 "large lot" test (a 4x4 is 144 m2 on the plan, ~159 m2 of placed bounds).
            if (planFootprint && inputs.Storeys.TryGetFootprint(building.EntryId, out var planX, out var planZ))
            {
                footprintX = planX;
                footprintZ = planZ;
            }

            return new HouseRecord
            {
                Id = "house-" + building.SiteIndex.ToString(CultureInfo.InvariantCulture) + "-" +
                     building.LotIndex.ToString(CultureInfo.InvariantCulture),
                SettlementId = ResolveSettlementId(inputs, building.X, building.Z),
                Archetype = building.EntryId,
                Kind = HouseArchetypes.Classify(building.EntryId),
                X = building.X,
                Z = building.Z,
                YawDegrees = building.Yaw,
                FootprintX = footprintX,
                FootprintZ = footprintZ,
                // Default is the record's documented 1 (the recorded layout carries no storey count).
                // `--storeys data` takes the live value from HousePlanAsset._plan.storeyCount instead.
                Storeys = storeys,
                DoorX = building.DoorX,
                DoorZ = building.DoorZ,
                Registered = true
            };
        }

        /// <summary>First site whose rectangle contains the point; empty when none does (live rule).</summary>
        private static string ResolveSettlementId(ChainInputs inputs, float x, float z)
        {
            for (var i = 0; i < inputs.CitySites.Count; i++)
            {
                var site = inputs.CitySites[i];
                if (Math.Abs(x - site.CenterX) <= site.HalfWidth && Math.Abs(z - site.CenterZ) <= site.HalfDepth)
                    return site.Id;
            }

            return string.Empty;
        }
    }
}
