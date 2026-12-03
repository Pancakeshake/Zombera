// GodotGameStartContract.cs — Canonical Game Start contracts across all 96 combinations
// (6 family scenarios x 4 wealth tiers x 4 living locations) and serializable ResolvedGameStart
// DTOs shared by New World deploy, WorldSaveArchive persistence, and the 96-combo Game Starts Lab.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GameStartContractSpec
    {
        public string ScenarioId { get; set; } = "solo";
        public string ScenarioTitle { get; set; } = "Lone Survivor";
        public int SquadCount { get; set; } = 1;
        public bool HasDogCompanion { get; set; }
        public int WealthTierIndex { get; set; } = 1;
        public string WealthTierLabel { get; set; } = "Working Class (Starter Home + Sedan)";
        public bool OwnsHome { get; set; } = true;
        public int VehicleCount { get; set; } = 1;
        public string VehicleClass { get; set; } = "Sedan";
        public int VehicleFuelPct { get; set; } = 50;
        public int StartingCash { get; set; } = 650;
        public int ExpectedMinFloors { get; set; } = 1;
        public int LivingLocationIndex { get; set; }
        public string LivingLocationLabel { get; set; } = "Suburban Cul-de-Sac";
        public string DistrictZone { get; set; } = "Suburban";
        public int SelectedBuildingIndex { get; set; } = -1;
        public string SelectedTownName { get; set; } = "";
    }

    public sealed class ResolvedOwnedVehicle
    {
        public int VehicleIndex { get; set; }
        public string VehicleClass { get; set; } = "Sedan";
        public int FuelPct { get; set; } = 50;
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float YawRad { get; set; }
        public float DistFromHomeM { get; set; }
        public float MinBuildingClearanceM { get; set; }
    }

    public sealed class ResolvedGameStart
    {
        public string ComboKey { get; set; } = "";
        public string ScenarioId { get; set; } = "solo";
        public string ScenarioTitle { get; set; } = "Lone Survivor";
        public int WealthTierIndex { get; set; } = 1;
        public string WealthTierLabel { get; set; } = "";
        public int LivingLocationIndex { get; set; }
        public string LivingLocationLabel { get; set; } = "";
        public string TownName { get; set; } = "Westbridge";
        public string CityId { get; set; } = "city_0";
        public string DistrictZone { get; set; } = "Suburban";
        public bool OwnsHome { get; set; }
        public int OwnedBuildingIndex { get; set; } = -1;
        public float OwnedBuildingX { get; set; }
        public float OwnedBuildingY { get; set; }
        public float OwnedBuildingZ { get; set; }
        public float OwnedBuildingWidth { get; set; }
        public float OwnedBuildingDepth { get; set; }
        public float OwnedBuildingHeight { get; set; }
        public string OwnedBuildingUse { get; set; } = "";
        public int OwnedBuildingFloors { get; set; }
        public bool FloorFallbackUsed { get; set; }
        public int NearbyBuildingDensity80m { get; set; }
        public float SeaLevelY { get; set; }
        public float SpawnX { get; set; }
        public float SpawnY { get; set; }
        public float SpawnZ { get; set; }
        public float SpawnSlopeDeg { get; set; }
        public float SpawnDistFromHomeM { get; set; }
        public float SpawnMinBuildingClearanceM { get; set; }
        public int SquadCount { get; set; } = 1;
        public bool HasDogCompanion { get; set; }
        public int StartingCash { get; set; }
        public int VehicleCount { get; set; }
        public string VehicleClass { get; set; } = "None";
        public int VehicleFuelPct { get; set; }
        public List<ResolvedOwnedVehicle> OwnedVehicles { get; set; } = new();
        public List<string> StartingSupplies { get; set; } = new();
    }

    public static class GodotGameStartContract
    {
        public readonly record struct ScenarioDef(string Id, string Title, int SquadCount, bool HasDog);
        public readonly record struct WealthDef(
            int Index, string Label, bool OwnsHome, int VehicleCount,
            string VehicleClass, int FuelPct, int Cash, int MinFloors);
        public readonly record struct LocationDef(int Index, string Label, string DistrictZone);

        public static readonly ScenarioDef[] Scenarios =
        {
            new("solo", "Lone Survivor", 1, false),
            new("man_dog", "Man & Dog", 1, true),
            new("couple", "Husband & Wife", 2, false),
            new("family", "Young Family", 3, false),
            new("siblings", "Siblings", 2, false),
            new("household", "Extended Household", 4, false)
        };

        public static readonly WealthDef[] WealthTiers =
        {
            new(0, "Destitute (No Home / No Car)", false, 0, "None", 0, 25, 0),
            new(1, "Working Class (Starter Home + Sedan)", true, 1, "Sedan", 50, 650, 1),
            new(2, "Middle Class (Two-Storey + SUV)", true, 1, "SUV", 75, 1800, 2),
            new(3, "Affluent Estate (Gated Home + 2 Vehicles)", true, 2, "Estate4x4+Sedan", 90, 4500, 2)
        };

        public static readonly LocationDef[] Locations =
        {
            new(0, "Suburban Cul-de-Sac", "Suburban"),
            new(1, "Downtown Apartment", "Downtown"),
            new(2, "Rural Farmstead", "Rural"),
            new(3, "Industrial Fringe", "Industrial")
        };

        public static readonly int[] WealthMaxPropertyUsd = { 0, 220000, 480000, int.MaxValue };

        public static readonly string[] WealthShortNames =
        {
            "Destitute", "Working Class", "Middle Class", "Affluent Estate"
        };

        public static readonly string[] WealthBudgetSummaries =
        {
            "No Owned Home · Choose your starting town on Step 02 (World Seed)",
            "Property Budget: up to $220,000 (Starter Homes) · Pick your town & house on Step 02",
            "Property Budget: up to $480,000 (Starter & Two-Storey Family Homes) · Pick your town & house on Step 02",
            "Property Budget: Unlimited ($1.2M+ Gated Estates & All Homes) · Pick any house on Step 02"
        };

        private sealed class SelectedPropertyBinding
        {
            public int BuildingIndex = -1;
            public string TownName = "";
        }

        private static readonly ConditionalWeakTable<GodotNewWorldConfig, SelectedPropertyBinding> PropertyBindings = new();

        public static void SetSelectedProperty(GodotNewWorldConfig cfg, int buildingIndex, string townName)
        {
            if (cfg == null) return;
            var binding = PropertyBindings.GetOrCreateValue(cfg);
            binding.BuildingIndex = buildingIndex;
            binding.TownName = (townName ?? "").Trim();
        }

        public static void ClearSelectedProperty(GodotNewWorldConfig cfg) => SetSelectedProperty(cfg, -1, "");

        public static (int BuildingIndex, string TownName) GetSelectedProperty(GodotNewWorldConfig cfg)
        {
            if (cfg != null && PropertyBindings.TryGetValue(cfg, out var binding))
                return (binding.BuildingIndex, binding.TownName ?? "");
            return (-1, "");
        }

        public static bool TrySelectPropertyForConfig(
            GodotNewWorldConfig cfg, GameStartPropertyEntry property, out string rejectionHint)
        {
            rejectionHint = "";
            if (cfg == null || property == null) { rejectionHint = "No property selected."; return false; }
            var wealthIdx = MatchWealth(cfg.WealthTier).Index;
            if (!property.IsEligibleForWealth(wealthIdx))
            {
                rejectionHint = GodotGameStartPropertyCatalog.GetLockedHint(wealthIdx, property.RequiredWealthTier);
                return false;
            }
            SetSelectedProperty(cfg, property.BuildingIndex, property.TownName);
            cfg.LivingLocation = Locations[Math.Clamp(property.LivingLocationIndex, 0, Locations.Length - 1)].Label;
            cfg.SpawnPinName = $"{property.Address}, {property.TownName}";
            return true;
        }

        public static GameStartContractSpec BuildContractSpec(GodotNewWorldConfig cfg)
        {
            var scen = MatchScenario(cfg?.ScenarioId, cfg?.ScenarioTitle);
            var wealth = MatchWealth(cfg?.WealthTier);
            var loc = MatchLocation(cfg?.LivingLocation);
            var sel = GetSelectedProperty(cfg);

            return new GameStartContractSpec
            {
                ScenarioId = scen.Id,
                ScenarioTitle = scen.Title,
                SquadCount = scen.SquadCount,
                HasDogCompanion = scen.HasDog,
                WealthTierIndex = wealth.Index,
                WealthTierLabel = wealth.Label,
                OwnsHome = wealth.OwnsHome,
                VehicleCount = wealth.VehicleCount,
                VehicleClass = wealth.VehicleClass,
                VehicleFuelPct = wealth.FuelPct,
                StartingCash = wealth.Cash,
                ExpectedMinFloors = wealth.MinFloors,
                LivingLocationIndex = loc.Index,
                LivingLocationLabel = loc.Label,
                DistrictZone = loc.DistrictZone,
                SelectedBuildingIndex = wealth.OwnsHome ? sel.BuildingIndex : -1,
                SelectedTownName = sel.TownName
            };
        }

        public static GodotNewWorldConfig BuildConfigForCombo(int scenarioIdx, int wealthIdx, int locationIdx)
        {
            var s = Scenarios[Math.Clamp(scenarioIdx, 0, Scenarios.Length - 1)];
            var w = WealthTiers[Math.Clamp(wealthIdx, 0, WealthTiers.Length - 1)];
            var l = Locations[Math.Clamp(locationIdx, 0, Locations.Length - 1)];
            return new GodotNewWorldConfig
            {
                ScenarioId = s.Id,
                ScenarioTitle = s.Title,
                WealthTier = w.Label,
                LivingLocation = l.Label
            };
        }

        public static GodotNewWorldConfig BuildConfigForProperty(
            int scenarioIdx, int wealthIdx, string townName, int buildingIndex, int locationIdx = 0)
        {
            var cfg = BuildConfigForCombo(scenarioIdx, wealthIdx, locationIdx);
            SetSelectedProperty(cfg, wealthIdx <= 0 ? -1 : buildingIndex, townName);
            return cfg;
        }

        public static List<string> BuildStartingSupplies(GameStartContractSpec spec)
        {
            var supplies = new List<string>(8) { "med_bandage", "food_ration", "water_bottle" };
            if (spec.HasDogCompanion) supplies.Add("k9_treats");
            if (spec.WealthTierIndex >= 1) { supplies.Add("flashlight"); supplies.Add("toolkit_basic"); }
            if (spec.WealthTierIndex >= 2) { supplies.Add("medkit_field"); supplies.Add("jerrycan_fuel"); }
            if (spec.WealthTierIndex >= 3) { supplies.Add("radio_tactical"); supplies.Add("trauma_kit"); }
            return supplies;
        }

        public static ResolvedGameStart Resolve(
            GodotNewWorldConfig cfg, LoadedWorldSimScene scene, GameStartDistrictIndex cachedIndex = null)
        {
            var spec = BuildContractSpec(cfg);
            return GodotGameStartWorldResolver.Resolve(spec, scene, cachedIndex);
        }

        public static ScenarioDef MatchScenario(string id, string title = null)
        {
            var key = (id ?? "").Trim();
            for (var i = 0; i < Scenarios.Length; i++)
                if (Scenarios[i].Id.Equals(key, StringComparison.OrdinalIgnoreCase))
                    return Scenarios[i];

            var t = (title ?? key).Trim();
            for (var i = 0; i < Scenarios.Length; i++)
                if (Scenarios[i].Title.Equals(t, StringComparison.OrdinalIgnoreCase))
                    return Scenarios[i];

            if (t.Contains("dog", StringComparison.OrdinalIgnoreCase)) return Scenarios[1];
            if (t.Contains("couple", StringComparison.OrdinalIgnoreCase) || t.Contains("wife", StringComparison.OrdinalIgnoreCase)) return Scenarios[2];
            if (t.Contains("family", StringComparison.OrdinalIgnoreCase)) return Scenarios[3];
            if (t.Contains("sibling", StringComparison.OrdinalIgnoreCase)) return Scenarios[4];
            if (t.Contains("house", StringComparison.OrdinalIgnoreCase) || t.Contains("extended", StringComparison.OrdinalIgnoreCase)) return Scenarios[5];
            return Scenarios[0];
        }

        public static WealthDef MatchWealth(string raw)
        {
            var s = (raw ?? "").Trim();
            if (int.TryParse(s, out var idx) && idx >= 0 && idx < WealthTiers.Length) return WealthTiers[idx];
            if (s.Contains("Destitute", StringComparison.OrdinalIgnoreCase)) return WealthTiers[0];
            if (s.Contains("Middle", StringComparison.OrdinalIgnoreCase)) return WealthTiers[2];
            if (s.Contains("Affluent", StringComparison.OrdinalIgnoreCase) || s.Contains("Estate", StringComparison.OrdinalIgnoreCase)) return WealthTiers[3];
            return WealthTiers[1];
        }

        public static LocationDef MatchLocation(string raw)
        {
            var s = (raw ?? "").Trim();
            if (int.TryParse(s, out var idx) && idx >= 0 && idx < Locations.Length) return Locations[idx];
            if (s.Contains("Downtown", StringComparison.OrdinalIgnoreCase) || s.Contains("Apartment", StringComparison.OrdinalIgnoreCase)) return Locations[1];
            if (s.Contains("Rural", StringComparison.OrdinalIgnoreCase) || s.Contains("Farm", StringComparison.OrdinalIgnoreCase)) return Locations[2];
            if (s.Contains("Industrial", StringComparison.OrdinalIgnoreCase) || s.Contains("Fringe", StringComparison.OrdinalIgnoreCase)) return Locations[3];
            return Locations[0];
        }
    }
}
