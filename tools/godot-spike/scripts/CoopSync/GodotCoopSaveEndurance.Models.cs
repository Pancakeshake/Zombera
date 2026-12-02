// GodotCoopSaveEndurance.Models.cs — L19 versioned companion endurance archive DTOs covering all 7
// full-world fidelity domains (appearance, inventory, vehicles, fortifications, outbreak cells,
// faction standings, time/weather) plus atomic validation & round-trip self-test reports.

using System.Collections.Generic;

namespace Zombera.GodotSpike.CoopSync
{
    public sealed class SavedVehicleEntry
    {
        public int VehicleId { get; set; }
        public float PosX { get; set; }
        public float PosZ { get; set; }
        public float Yaw { get; set; }
        public float Speed { get; set; }
        public float Fuel { get; set; } = 100f;
        public int DriverPeerId { get; set; }
        public byte OccupantMask { get; set; }
        public byte HpPct { get; set; } = 100;
        public bool HeadlightsOn { get; set; }
        public bool SirenOn { get; set; }
    }

    public sealed class SavedFortificationHpEntry
    {
        public int FortificationId { get; set; }
        public short Qx { get; set; }
        public short Qz { get; set; }
        public short Hp { get; set; } = 100;
        public short MaxHp { get; set; } = 100;
        public byte Kind { get; set; }
        public byte Flags { get; set; }
    }

    public sealed class CoopWorldEnduranceEnvelope
    {
        public string Schema { get; set; } = GodotCoopSaveEndurance.CompanionSchemaVersion;
        public string PrimarySchema { get; set; } = GodotWorldSaveArchive.SchemaVersion;
        public string Slot { get; set; } = "quicksave";
        public string SavedUtc { get; set; } = "";
        public string PayloadHash { get; set; } = "";

        // 1. Player Appearance
        public CharacterAppearanceProfile Appearance { get; set; } = new();
        // 2. Inventory
        public List<SavedItemEntry> InventoryItems { get; set; } = new();
        public Dictionary<string, string> EquippedSlots { get; set; } = new();
        public string EquippedWeaponId { get; set; } = "";
        public int Cash { get; set; }
        // 3. Vehicles
        public List<SavedVehicleEntry> Vehicles { get; set; } = new();
        // 4. Fortifications
        public List<SavedFortificationHpEntry> Fortifications { get; set; } = new();
        public bool PerimeterPowered { get; set; } = true;
        public int PlacedPiecesCount { get; set; }
        // 5. Outbreak Cells
        public SavedOutbreakStateDto Outbreak { get; set; } = new();
        // 6. Faction Standings
        public Dictionary<string, int> FactionStandings { get; set; } = new();
        public int WantedStars { get; set; }
        public int WantedHeat { get; set; }
        // 7. Time & Weather
        public int Day { get; set; } = 1;
        public string Clock { get; set; } = "08:30";
        public float SimHours { get; set; } = 8.5f;
        public string Weather { get; set; } = "clear";
    }

    public sealed class SaveSlotValidationResult
    {
        public bool Ok { get; init; }
        public string Slot { get; init; } = "";
        public bool PrimaryExists { get; init; }
        public bool SchemaValid { get; init; }
        public string SchemaFound { get; init; } = "";
        public string SchemaExpected { get; init; } = GodotWorldSaveArchive.SchemaVersion;
        public bool CompanionExists { get; init; }
        public bool CompanionValid { get; init; }
        public bool HasValidBackup { get; init; }
        public bool HasLeftoverTmp { get; init; }
        public string ErrorCode { get; init; } = "";
        public string Error { get; init; } = "";
    }

    public sealed class SaveEnduranceRoundTripResult
    {
        public bool Ok { get; init; }
        public bool AtomicWriteOk { get; init; }
        public bool SchemaValidationOk { get; init; }
        public bool CorruptFallbackOk { get; init; }
        public bool AppearanceFidelityOk { get; init; }
        public bool InventoryFidelityOk { get; init; }
        public bool VehicleFidelityOk { get; init; }
        public bool FortificationFidelityOk { get; init; }
        public bool OutbreakFidelityOk { get; init; }
        public bool FactionFidelityOk { get; init; }
        public bool TimeWeatherFidelityOk { get; init; }
        public long BytesWritten { get; init; }
        public string Error { get; init; } = "";
    }
}
