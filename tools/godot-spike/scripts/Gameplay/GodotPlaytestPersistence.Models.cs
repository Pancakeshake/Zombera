// GodotPlaytestPersistence.Models.cs — Serializable survival world save-slot DTOs
// capturing Tier-1 PlaytestHost state alongside Godot tactical formations & camera focus.

using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public sealed class GodotSurvivalSaveRecord
    {
        public string SeedId { get; set; } = "seed-1";
        public string SavedUtc { get; set; } = "";
        public GodotTacticalSaveState Tactical { get; set; } = new();
        public List<SavedPieceEntry> PlacedPieces { get; set; } = new();
        public List<SavedPowerEntry> PowerNodes { get; set; } = new();
        public float PowerProducedWatts { get; set; }
        public List<SavedCropEntry> FarmPlots { get; set; } = new();
        public List<SavedItemEntry> InventoryItems { get; set; } = new();
        public Dictionary<string, string> EquippedSlots { get; set; } = new();
        public string EquippedWeaponId { get; set; } = "";
        public bool EquippedIsMelee { get; set; }
        public float SquadHp { get; set; } = 100f;
        public float SquadMaxHp { get; set; } = 100f;
        public string HealthState { get; set; } = "Healthy";
        public int ActiveLitFires { get; set; }
        public int NearbyLootCount { get; set; } = -1;
        public CharacterAppearanceProfile Appearance { get; set; }
    }

    public sealed class SavedPieceEntry
    {
        public string PieceId { get; set; } = "wall";
        public int Tier { get; set; } = 1;
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float YawDeg { get; set; }
    }

    public sealed class SavedPowerEntry
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public float X { get; set; }
        public float Z { get; set; }
        public bool Online { get; set; }
    }

    public sealed class SavedCropEntry
    {
        public long PlotId { get; set; }
        public string CropId { get; set; } = "";
        public string Stage { get; set; } = "Empty";
        public bool Watered { get; set; }
    }

    public sealed class SavedItemEntry
    {
        public string ItemId { get; set; } = "";
        public int Quantity { get; set; }
        public bool Stolen { get; set; }
    }
}
