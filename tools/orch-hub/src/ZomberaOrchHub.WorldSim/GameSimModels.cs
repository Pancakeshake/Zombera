// GameSimModels.cs — Shared tuning block, fixed-tick step request, entity DTOs (cars, peds, zombies,
// squad, doors, ZNM2 nav), tactical 2D cells, event trace entries, and system parity metadata.

using System;
using System.Collections.Generic;

namespace ZomberaOrchHub.WorldSim
{
    [Serializable]
    public sealed class GameSimTuning
    {
        public string Schema { get; set; } = "zombera.sim-tuning/1";
        public float FixedDeltaSeconds { get; set; } = 0.05f;
        public float CarRealDistMeters { get; set; } = 95f;
        public float PedRealDistMeters { get; set; } = 55f;
        public float InteriorPeekDistMeters { get; set; } = 58f;
        public int MaxCars { get; set; } = 48;
        public int MaxPedestrians { get; set; } = 40;
        public int MaxZombies { get; set; } = 48;
        public float OutbreakIncipientFraction { get; set; } = 0.04f;
        public float OutbreakEscalatingFraction { get; set; } = 0.14f;
        public float OutbreakSaturatedFraction { get; set; } = 0.30f;
        public float TurnDelayMinSeconds { get; set; } = 5f;
        public float TurnDelayMaxSeconds { get; set; } = 30f;
        public float ZombieChaseSpeed { get; set; } = 3.2f;
        public float ZombieThreatRadius { get; set; } = 18f;
        public float ZombieBiteRadius { get; set; } = 1.85f;
        public float PlayerWalkSpeed { get; set; } = 4.4f;
        public float PlayerRunSpeed { get; set; } = 7.4f;
    }

    public sealed class GameSimStepRequest
    {
        public int Ticks { get; set; } = 2;
        public string FocusMode { get; set; } = "camera";
        public float FocusX { get; set; }
        public float FocusZ { get; set; }
        public float PlayerMoveX { get; set; }
        public float PlayerMoveZ { get; set; }
        public float? PlayerTargetX { get; set; }
        public float? PlayerTargetZ { get; set; }
        public float? TeleportPlayerX { get; set; }
        public float? TeleportPlayerZ { get; set; }
        public bool PlayerSprint { get; set; }
        public float CamX { get; set; }
        public float CamY { get; set; } = 140f;
        public float CamZ { get; set; }
        public float FacingX { get; set; }
        public float FacingZ { get; set; } = 1f;
        public float Outbreak { get; set; }
        public float? SetHour { get; set; }
        public int? SetDay { get; set; }
        public bool AutoPeek { get; set; } = true;
        public int? PinnedBuildingIdx { get; set; }
        public string Scenario { get; set; }
        public bool Reset { get; set; }
        public string SquadOrder { get; set; }
        public string SquadFormation { get; set; }
        public float? SquadTargetX { get; set; }
        public float? SquadTargetZ { get; set; }
        public int? ToggleBarricadeHouseId { get; set; }
    }

    public sealed class GameSimPlayerDto
    {
        public bool Active { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Speed { get; set; }
        public bool Moving { get; set; }
        public float? TargetX { get; set; }
        public float? TargetZ { get; set; }
    }

    public sealed class GameSimZombieDto
    {
        public int Id { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Speed { get; set; }
        public string State { get; set; }
        public string Sex { get; set; } = "male";
        public string Lod { get; set; }
        public float Dist { get; set; }
        public float VisionRange { get; set; } = 28f;
        public float VisionHalfFovDeg { get; set; } = 62f;
        public float Health { get; set; } = 80f;
    }

    public sealed class GameSimSquadDto
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Sex { get; set; } = "male";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Speed { get; set; }
        public float Health { get; set; }
        public string Order { get; set; }
        public string Intent { get; set; }
        public float SlotX { get; set; }
        public float SlotZ { get; set; }
    }

    public sealed class GameSimDoorDto
    {
        public int HouseId { get; set; }
        public int DoorIndex { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public string State { get; set; }
        public float BarricadeHp { get; set; }
        public float MaxBarricadeHp { get; set; }
    }

    public sealed class GameSimNavCellDto
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Size { get; set; }
    }

    public sealed class GameSimEventDto
    {
        public long Tick { get; set; }
        public string Clock { get; set; }
        public string Kind { get; set; }
        public string Text { get; set; }
    }

    public sealed class GameSimSystemStatusDto
    {
        public string Name { get; set; }
        public string Status { get; set; }
        public string Source { get; set; }
        public string Detail { get; set; }
    }

    public sealed class GameSimTacticalCellDto
    {
        public float X { get; set; }
        public float Z { get; set; }
        public float Size { get; set; }
        public float Density { get; set; }
        public int Tier { get; set; }
    }

    public sealed class GameSimFrame
    {
        public bool Ok { get; set; } = true;
        public string SeedId { get; set; }
        public long FixedTick { get; set; }
        public int DayNumber { get; set; }
        public float SimHours { get; set; }
        public string ClockText { get; set; }
        public string DayPhase { get; set; }
        public string OutbreakPhase { get; set; }
        public float Outbreak { get; set; }
        public string StateHash { get; set; }
        public string IntentHash { get; set; }
        public double StepMs { get; set; }
        public float FocusX { get; set; }
        public float FocusZ { get; set; }
        public string FocusMode { get; set; }
        public string SettlementName { get; set; }
        public string SquadFormation { get; set; }
        public GameSimPlayerDto Player { get; set; }
        public GameSimTuning Tuning { get; set; }
        public WorldSimStatsDto Stats { get; set; }
        public int ZombiesActive { get; set; }
        public int ZombiesReal { get; set; }
        public int ZombiesProxy { get; set; }
        public int PendingTurns { get; set; }
        public int TotalTurned { get; set; }
        public int HonkTotal { get; set; }
        public int UTurnTotal { get; set; }
        public int NavTriCount { get; set; }
        public int DoorsIntact { get; set; }
        public int DoorsBreached { get; set; }
        public List<WorldSimCarDto> Cars { get; set; }
        public List<WorldSimPedDto> Pedestrians { get; set; }
        public List<GameSimZombieDto> Zombies { get; set; }
        public List<GameSimSquadDto> Squad { get; set; }
        public List<GameSimDoorDto> Doors { get; set; }
        public List<GameSimNavCellDto> NavCells { get; set; }
        public List<WorldSimBuildingSummaryDto> NearbyBuildings { get; set; }
        public List<WorldSimBuildingSummaryDto> PeekBuildings { get; set; }
        public List<GameSimTacticalCellDto> TacticalCells { get; set; }
        public List<GameSimEventDto> Events { get; set; }
        public List<GameSimSystemStatusDto> Systems { get; set; }
        public Playtest.PlaytestFrameOverlayDto PlaytestOverlay { get; set; }
    }
}
