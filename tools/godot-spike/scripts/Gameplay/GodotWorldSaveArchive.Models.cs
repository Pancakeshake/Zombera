// GodotWorldSaveArchive.Models.cs — Versioned schema ("zombera-world-save/1") DTOs for
// unified atomic full-world save/load archives spanning Tier-1 PlaytestHost, G8 diggable terrain/
// bunkers/fortifications, G11 generator floodlights/barricades, and G12 16x16 outbreak heatmap.

using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public sealed class WorldSaveSummaryDto
    {
        public int BasePieces { get; set; }
        public int PowerNodes { get; set; }
        public int FarmPlots { get; set; }
        public int InventoryItems { get; set; }
        public int CarvedTerrainChunks { get; set; }
        public int Bunkers { get; set; }
        public int FortifiedZones { get; set; }
        public int Floodlights { get; set; }
        public int Barricades { get; set; }
        public float OutbreakPeakHeat { get; set; }
        public int OutbreakActiveCells { get; set; }
        public int DamagedBuildings { get; set; }
        public int LootContainers { get; set; }
        public long Bytes { get; set; }
    }

    public sealed class SavedFortifyZoneDto
    {
        public float X { get; set; }
        public float Z { get; set; }
        public float Radius { get; set; } = 13f;
    }

    public sealed class SavedBarricadeDto
    {
        public float X { get; set; }
        public float Z { get; set; }
        public float YawDeg { get; set; }
        public float Hp { get; set; } = 100f;
    }

    public sealed class SavedFortificationStateDto
    {
        public bool HasDeployedPerimeter { get; set; }
        public float TrenchX { get; set; }
        public float TrenchZ { get; set; }
        public float BunkerX { get; set; }
        public float BunkerZ { get; set; }
        public bool IsPowered { get; set; } = true;
        public float StakeDurability { get; set; } = 100f;
        public List<SavedBarricadeDto> Barricades { get; set; } = new();
    }

    public sealed class SavedOutbreakStateDto
    {
        public int GridDim { get; set; } = 16;
        public float PeakHeat { get; set; }
        public int ActiveCells { get; set; }
        public int SurgeCount { get; set; }
        public string LastSurgeLabel { get; set; } = "";
        public float[] HeatCells { get; set; }
    }

    public sealed class GodotWorldSaveDocument
    {
        public string Schema { get; set; } = GodotWorldSaveArchive.SchemaVersion;
        public string Slot { get; set; } = "quicksave";
        public string SavedUtc { get; set; } = "";
        public string Seed { get; set; } = "seed-1";
        public string Scenario { get; set; } = "Lone Survivor";
        public int Day { get; set; } = 1;
        public string Clock { get; set; } = "08:30";
        public string Weather { get; set; } = "clear";
        public float SimHours { get; set; } = 10.5f;
        public WorldSaveSummaryDto Summary { get; set; } = new();
        public GodotSurvivalSaveRecord Playtest { get; set; } = new();
        public string TerrainJson { get; set; } = "";
        public SavedFortificationStateDto Fortifications { get; set; } = new();
        public SavedOutbreakStateDto Outbreak { get; set; } = new();
        public ResolvedGameStart GameStart { get; set; }
        public List<BuildingDestructionState> DamagedBuildings { get; set; } = new();
        public WorldWindowSave WindowChanges { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ShopWindowRepairSave ShopWindowRepair { get; set; }
        public List<Zombera.Inventory.LootContainerSaveDataV1> LootContainers { get; set; } = new();
    }

    public sealed class WorldSaveSlotInfo
    {
        public string Slot { get; set; } = "";
        public string Path { get; set; } = "";
        public string SavedUtc { get; set; } = "";
        public string Seed { get; set; } = "seed-1";
        public string Scenario { get; set; } = "Lone Survivor";
        public int Day { get; set; } = 1;
        public string Clock { get; set; } = "08:30";
        public string Weather { get; set; } = "clear";
        public long Bytes { get; set; }
        public WorldSaveSummaryDto Summary { get; set; } = new();
    }

    public sealed class WorldSaveOpResult
    {
        public bool Ok { get; init; }
        public string Slot { get; init; } = "";
        public string Path { get; init; } = "";
        public long Bytes { get; init; }
        public string Error { get; init; } = "";
        public WorldSaveSummaryDto Summary { get; init; }
    }

    public sealed record WorldSaveSelfTestResult(
        bool Ok, string Slot, long Bytes,
        bool TerrainRestored, bool BaseRestored, bool FortificationsRestored, bool OutbreakRestored)
    {
        public bool ClockRestored { get; init; }

        public string FormatSmokeLine() =>
            $"[WorldSave] SelfTest={(Ok ? "PASS" : "FAIL")} Slot={Slot} Bytes={Bytes} " +
            $"TerrainRestored={TerrainRestored} BaseRestored={BaseRestored} " +
            $"FortificationsRestored={FortificationsRestored} OutbreakRestored={OutbreakRestored} ClockRestored={ClockRestored}";
    }
}
