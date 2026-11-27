// WorldSimModels.cs — Compact JSON-serializable DTOs streamed between Zombera's
// C# Traffic/Crowd/Population simulation and the World 3D Viewer multi-LOD renderer.

using System.Collections.Generic;

namespace ZomberaOrchHub.WorldSim
{
    public sealed class WorldSimStepRequest
    {
        public float Dt { get; set; } = 0.08f;
        public float FocusX { get; set; }
        public float FocusZ { get; set; }
        public float CamX { get; set; }
        public float CamY { get; set; } = 120f;
        public float CamZ { get; set; }
        public float FacingX { get; set; }
        public float FacingZ { get; set; } = 1f;
        public float SimSpeed { get; set; } = 1f;
        public float Outbreak { get; set; }
        public float? SetHour { get; set; }
        public float CarRealDist { get; set; } = 95f;
        public float PedRealDist { get; set; } = 55f;
        public float PeekDist { get; set; } = 58f;
        public bool AutoPeek { get; set; } = true;
        public int? PinnedBuildingIdx { get; set; }
        public int MaxCars { get; set; } = 48;
        public int MaxPeds { get; set; } = 40;
        public bool Reset { get; set; }
    }

    public sealed class WorldSimCarDto
    {
        public int Id { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Speed { get; set; }
        public string Kind { get; set; }
        public string State { get; set; }
        public string Lod { get; set; }
        public float Dist { get; set; }
    }

    public sealed class WorldSimPedDto
    {
        public int Id { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Speed { get; set; }
        public string Gait { get; set; }
        public bool Paused { get; set; }
        public bool Fleeing { get; set; }
        public int BodyIdx { get; set; }
        public string Name { get; set; }
        public string Sex { get; set; } = "male";
        public string Lod { get; set; }
        public float Dist { get; set; }
    }

    public sealed class WorldSimResidentDto
    {
        public int PersonId { get; set; }
        public string Name { get; set; }
        public string Sex { get; set; } = "male";
        public string Occupation { get; set; }
        public int BodyIdx { get; set; }
        public string Activity { get; set; }
        public string Label { get; set; }
        public string RoomHint { get; set; }
        public string RoomId { get; set; }
        public string RoomLabel { get; set; }
        public int Floor { get; set; }
        public int TargetFloor { get; set; }
        public bool OnStairs { get; set; }
        public float LocalX { get; set; }
        public float LocalY { get; set; }
        public float LocalZ { get; set; }
        public float LocalYaw { get; set; }
        public float Speed { get; set; }
        public int PartnerId { get; set; }
        public string PartnerName { get; set; }
        public float Phase { get; set; }
    }

    public sealed class WorldSimBuildingSummaryDto
    {
        public int BuildingIdx { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Width { get; set; }
        public float Depth { get; set; }
        public float Height { get; set; }
        public float Yaw { get; set; }
        public string Use { get; set; }
        public string LayoutName { get; set; }
        public int Storeys { get; set; } = 1;
        public float StoreyHeight { get; set; } = 3.0f;
        public List<int> FloorCounts { get; set; }
        public string Settlement { get; set; }
        public string Mode { get; set; }
        public int OccupantCount { get; set; }
        public string Summary { get; set; }
        public float Dist { get; set; }
        public List<WorldSimResidentDto> Residents { get; set; }
    }

    public sealed class WorldSimStatsDto
    {
        public int LaneCount { get; set; }
        public int SidewalkCount { get; set; }
        public int TotalBuildings { get; set; }
        public int TotalHouseholds { get; set; }
        public int TotalResidents { get; set; }
        public int CarsActive { get; set; }
        public int CarsTarget { get; set; }
        public int CarsReal { get; set; }
        public int CarsProxy { get; set; }
        public int PedsActive { get; set; }
        public int PedsTarget { get; set; }
        public int PedsReal { get; set; }
        public int PedsProxy { get; set; }
        public int PopT0Data { get; set; }
        public int PopT1Proxy { get; set; }
        public int PopT2Real { get; set; }
        public int BuildingsInteriorLive { get; set; }
        public int BuildingsDataSim { get; set; }
        public Dictionary<string, int> ActivityCounts { get; set; }
    }

    public sealed class WorldSimFrame
    {
        public bool Ok { get; set; } = true;
        public string SeedId { get; set; }
        public float SimHours { get; set; }
        public string ClockText { get; set; }
        public string DayPhase { get; set; }
        public float Outbreak { get; set; }
        public float FocusX { get; set; }
        public float FocusZ { get; set; }
        public string SettlementName { get; set; }
        public WorldSimStatsDto Stats { get; set; }
        public List<WorldSimCarDto> Cars { get; set; }
        public List<WorldSimPedDto> Pedestrians { get; set; }
        public List<WorldSimBuildingSummaryDto> NearbyBuildings { get; set; }
        public List<WorldSimBuildingSummaryDto> PeekBuildings { get; set; }
    }
}
