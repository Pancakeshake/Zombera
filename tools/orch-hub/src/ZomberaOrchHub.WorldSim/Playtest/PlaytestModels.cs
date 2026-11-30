// PlaytestModels.cs — Request, response, 3D FX event, probe, and live state snapshot DTOs
// for all 18 real Unity gameplay systems hosted inside Game Sim.

using System.Collections.Generic;
using System.Text.Json;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class PlaytestActionRequest
    {
        public string Action { get; set; } = "";
        public Dictionary<string, JsonElement> Args { get; set; } = new();
    }

    public sealed class PlaytestActionResult
    {
        public bool Ok { get; set; }
        public string Action { get; set; } = "";
        public string Summary { get; set; } = "";
        public object Detail { get; set; }
        public PlaytestStateSnapshot State { get; set; }
    }

    public sealed class PlaytestProbeRequest
    {
        public string Probe { get; set; } = "full_suite";
        public string WeaponId { get; set; } = "";
        public float Distance { get; set; } = 22f;
        public int Shots { get; set; } = 100;
        public bool Aiming { get; set; } = true;
        public bool Moving { get; set; }
        public string Stance { get; set; } = "Upright";
        public bool Heavy { get; set; }
        public float Hours { get; set; } = 24f;
    }

    public sealed class PlaytestProbeResult
    {
        public bool Ok { get; set; }
        public string Probe { get; set; } = "";
        public double ElapsedMs { get; set; }
        public string Summary { get; set; } = "";
        public Dictionary<string, object> Metrics { get; set; } = new();
    }

    public sealed class PlaytestFxEventDto
    {
        public long Id { get; set; }
        public long Tick { get; set; }
        public string Kind { get; set; } = "";
        public float X1 { get; set; }
        public float Y1 { get; set; }
        public float Z1 { get; set; }
        public float X2 { get; set; }
        public float Y2 { get; set; }
        public float Z2 { get; set; }
        public float Value { get; set; }
        public string Label { get; set; } = "";
    }

    public sealed class PlaytestInventoryItemDto
    {
        public long InstanceId { get; set; }
        public string ItemId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Category { get; set; } = "";
        public int Quantity { get; set; }
        public float WeightKg { get; set; }
        public float TotalWeightKg { get; set; }
        public float Condition { get; set; } = 1f;
        public string Quality { get; set; } = "Common";
        public bool Stolen { get; set; }
        public string EquippedSlot { get; set; } = "";
        public bool CanEquip { get; set; }
        public bool CanConsume { get; set; }
        public bool IsWeapon { get; set; }
    }

    public sealed class PlaytestInventorySnapshot
    {
        public float UsedWeightKg { get; set; }
        public float LimitWeightKg { get; set; }
        public string CarryBand { get; set; } = "Light";
        public float SpeedMultiplier { get; set; } = 1f;
        public bool CanSprint { get; set; } = true;
        public float ArmorRating { get; set; }
        public int Cash { get; set; }
        public Dictionary<string, string> EquippedSlots { get; set; } = new();
        public List<PlaytestInventoryItemDto> Items { get; set; } = new();
        public List<PlaytestInventoryItemDto> NearbyLoot { get; set; } = new();
        public string NearbyContainerLabel { get; set; } = "House Kitchen Cabinet";
    }

    public sealed class PlaytestCombatSnapshot
    {
        public string EquippedWeaponId { get; set; } = "";
        public string EquippedWeaponName { get; set; } = "Unarmed";
        public string WeaponCategory { get; set; } = "Unarmed";
        public bool IsMelee { get; set; } = true;
        public string AmmoItemId { get; set; } = "";
        public int MagRounds { get; set; }
        public int MagCapacity { get; set; }
        public int ReserveRounds { get; set; }
        public bool IsReloading { get; set; }
        public float ReloadProgress01 { get; set; }
        public string Stance { get; set; } = "Upright";
        public bool IsAiming { get; set; }
        public float RecoilBloomDeg { get; set; }
        public float ConeHalfAngleDeg { get; set; }
        public float EffectiveRange { get; set; }
        public float BaseDamage { get; set; }
        public int ShotsFired { get; set; }
        public int HitsLanded { get; set; }
        public int Kills { get; set; }
        public float Stamina { get; set; } = 100f;
        public bool IsBlocking { get; set; }
        public bool InParryWindow { get; set; }
        public int ParriesLanded { get; set; }
        public int DodgesPerformed { get; set; }
        public string LastActionSummary { get; set; } = "Ready";
        public Dictionary<string, float> SkillLevels { get; set; } = new();
        public Dictionary<string, float> SkillXp { get; set; } = new();
    }

    public sealed class PlaytestHealthSnapshot
    {
        public float Hp { get; set; } = 100f;
        public float MaxHp { get; set; } = 100f;
        public string HealthState { get; set; } = "Healthy";
        public float BloodLost { get; set; }
        public float BleedRate { get; set; }
        public bool IsKnockedOut { get; set; }
        public float MoveMultiplier { get; set; } = 1f;
        public float ManipulationMultiplier { get; set; } = 1f;
        public Dictionary<string, float> LimbWounds { get; set; } = new();
        public List<string> CrippledLimbs { get; set; } = new();
        public List<string> SplintedLimbs { get; set; } = new();
    }

    public sealed class PlaytestNeedsSnapshot
    {
        public float BodyKg { get; set; } = 75f;
        public float HealthyKg { get; set; } = 75f;
        public float FedKcal { get; set; } = 1600f;
        public float Hydration { get; set; } = 0.92f;
        public string WeightBand { get; set; } = "Normal";
        public string Activity { get; set; } = "Idle";
        public string RationPolicy { get; set; } = "Normal";
        public float Fatigue { get; set; } = 0.08f;
    }

    public sealed class PlaytestCraftingSnapshot
    {
        public string ActiveStation { get; set; } = "workbench";
        public int TotalRecipes { get; set; }
        public int CraftedCount { get; set; }
        public string LastCraftSummary { get; set; } = "";
        public List<PlaytestRecipeStateDto> FeaturedRecipes { get; set; } = new();
    }

    public sealed class PlaytestRecipeStateDto
    {
        public string RecipeId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Category { get; set; } = "";
        public string Station { get; set; } = "";
        public bool CanCraft { get; set; }
        public string MissingReason { get; set; } = "";
        public string IngredientsText { get; set; } = "";
        public string OutputsText { get; set; } = "";
    }

    public sealed class PlaytestPlacedPieceDto
    {
        public int Id { get; set; }
        public string PieceId { get; set; } = "";
        public string Category { get; set; } = "";
        public int Tier { get; set; } = 1;
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float YawDeg { get; set; }
        public float Width { get; set; } = 2f;
        public float Height { get; set; } = 2.6f;
        public float Depth { get; set; } = 0.4f;
        public float Hp { get; set; } = 100f;
        public float MaxHp { get; set; } = 100f;
    }

    public sealed class PlaytestPowerNodeDto
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Role { get; set; } = "";
        public float Watts { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public bool Online { get; set; }
        public bool Powered { get; set; }
        public string LoadState { get; set; } = "";
        public float FuelHours { get; set; }
    }

    public sealed class PlaytestFarmPlotDto
    {
        public long PlotId { get; set; }
        public string CropId { get; set; } = "";
        public string Stage { get; set; } = "Empty";
        public float Progress01 { get; set; }
        public bool Watered { get; set; }
        public bool Ready { get; set; }
    }

    public sealed class PlaytestFireSpotDto
    {
        public int Id { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public string Tier { get; set; } = "None";
        public float Heat { get; set; }
        public float Fuel { get; set; }
        public bool Lit { get; set; }
    }

    public sealed class PlaytestBaseSnapshot
    {
        public int CatalogPieceCount { get; set; }
        public List<PlaytestPlacedPieceDto> PlacedPieces { get; set; } = new();
        public int PowerNetworkCount { get; set; }
        public float PowerProducedWatts { get; set; }
        public float PowerDemandWatts { get; set; }
        public bool PowerOverload { get; set; }
        public List<PlaytestPowerNodeDto> PowerNodes { get; set; } = new();
        public List<PlaytestFarmPlotDto> FarmPlots { get; set; } = new();
        public List<PlaytestFireSpotDto> Fires { get; set; } = new();
        public int ActiveBurningTargets { get; set; }
    }

    public sealed class PlaytestWorldMetaSnapshot
    {
        public int TraderCash { get; set; } = 1500;
        public int PlayerCash { get; set; }
        public string LastTradeSummary { get; set; } = "";
        public int WantedStars { get; set; }
        public int WantedHeat { get; set; }
        public string WantedDispatchSummary { get; set; } = "Clear";
        public string OfficerDecision { get; set; } = "None";
        public bool WantedRedPhase { get; set; }
        public bool WantedGrey { get; set; }
        public string WantedPlate { get; set; } = "Hidden";
        public int WantedPlateMinutes { get; set; }
        public int WantedPlateSeconds { get; set; }
        public string ActiveCameraProfile { get; set; } = "foot";
        public float CameraProfileDistance { get; set; } = 14.42f;
        public float CameraProfileSmoothSpeed { get; set; } = 8f;
        public float CameraProfileFocusSmoothTime { get; set; } = 0.08f;
        public int PrisonerCount { get; set; }
        public string PrisonStatus { get; set; } = "Free";
        public bool InVehicle { get; set; }
        public float VehicleHp { get; set; } = 100f;
        public float VehicleMaxHp { get; set; } = 100f;
        public int VehicleArmourLevel { get; set; }
        public string VehicleSummary { get; set; } = "On foot";
        public bool MountedHorse { get; set; }
        public string HorseGait { get; set; } = "Halt";
        public float HorseSpeedMps { get; set; }
        public float HorseStamina { get; set; } = 100f;
        public float HorseHp { get; set; } = 100f;
        public string RidingSummary { get; set; } = "Dismounted";
        public string LandscapeEstimate { get; set; } = "Idle";
        public Dictionary<string, int> FactionStandings { get; set; } = new();
        public int PerceptionActivePairs { get; set; }
        public float MaxAwareness01 { get; set; }
        public string LastSocialLine { get; set; } = "";
    }

    public sealed class PlaytestStateSnapshot
    {
        public string SeedId { get; set; } = "";
        public long Tick { get; set; }
        public double SimHours { get; set; }
        public UnityCatalogSummaryDto Catalog { get; set; } = new();
        public PlaytestInventorySnapshot Inventory { get; set; } = new();
        public PlaytestCombatSnapshot Combat { get; set; } = new();
        public PlaytestHealthSnapshot Health { get; set; } = new();
        public PlaytestNeedsSnapshot Needs { get; set; } = new();
        public PlaytestCraftingSnapshot Crafting { get; set; } = new();
        public PlaytestBaseSnapshot Base { get; set; } = new();
        public PlaytestWorldMetaSnapshot WorldMeta { get; set; } = new();
        public List<PlaytestFxEventDto> RecentFx { get; set; } = new();
    }

    public sealed class PlaytestFrameOverlayDto
    {
        public string EquippedWeapon { get; set; } = "Unarmed";
        public int MagRounds { get; set; }
        public int MagCapacity { get; set; }
        public int ReserveRounds { get; set; }
        public float Hp { get; set; } = 100f;
        public string HealthState { get; set; } = "Healthy";
        public int WantedStars { get; set; }
        public int Cash { get; set; }
        public string CarryBand { get; set; } = "Light";
        public List<PlaytestPlacedPieceDto> PlacedPieces { get; set; } = new();
        public List<PlaytestPowerNodeDto> PowerNodes { get; set; } = new();
        public List<PlaytestFarmPlotDto> FarmPlots { get; set; } = new();
        public List<PlaytestFireSpotDto> Fires { get; set; } = new();
        public List<PlaytestFxEventDto> RecentFx { get; set; } = new();
    }
}
