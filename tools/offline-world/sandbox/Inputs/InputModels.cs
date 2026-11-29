// InputModels.cs — wire shapes of the recorded seed artifacts. These are DTOs only: nothing in the
// simulation reads them after ChainInputs has mapped them into plain sandbox records.

using System.Collections.Generic;

namespace Zombera.Sandbox.Inputs
{
    internal sealed class ManifestDto
    {
        public int Seed { get; set; }
        public float SeaLevelWorldY { get; set; }
        public GridDto Grid { get; set; }
    }

    internal sealed class GridDto
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public float CellSizeMeters { get; set; }
        public float[] OriginXZ { get; set; }
    }

    internal sealed class SitesDto
    {
        public List<SiteDto> CitySites { get; set; }
        public List<SiteDto> LandmarkSites { get; set; }
    }

    internal sealed class SiteDto
    {
        public ulong StableId { get; set; }
        public string DisplayName { get; set; }
        public string SiteType { get; set; }
        public float[] CenterXZ { get; set; }
        public float HalfWidthMeters { get; set; }
        public float HalfDepthMeters { get; set; }
        public int LayoutSeed { get; set; }
    }

    internal sealed class RoadsDto
    {
        public List<RoadDto> Polylines { get; set; }
    }

    internal sealed class RoadDto
    {
        public int Id { get; set; }
        public string RoadClass { get; set; }
        public float WidthMeters { get; set; }
        public List<float[]> PointsXZ { get; set; }
    }

    internal sealed class BuildingsDto
    {
        public int Seed { get; set; }
        public int BuildingCount { get; set; }
        public List<BuildingDto> Buildings { get; set; }
    }

    internal sealed class BuildingDto
    {
        public int SiteIndex { get; set; }
        public int LotIndex { get; set; }
        public string EntryId { get; set; }
        public string District { get; set; }
        public float FinalYawDeg { get; set; }
        public Vec2Dto RootPos { get; set; }
        public RectDto PlacedBounds { get; set; }
        public Vec2Dto DoorWorldXZ { get; set; }
    }

    internal sealed class Vec2Dto
    {
        public float X { get; set; }
        public float Y { get; set; }
    }

    internal sealed class RectDto
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
    }

    internal sealed class LotsDto
    {
        public List<LotDto> Lots { get; set; }
    }

    internal sealed class LotDto
    {
        public int SiteIndex { get; set; }
        public string SiteDisplayName { get; set; }
        public string DistrictType { get; set; }
    }

    internal sealed class StreetsDto
    {
        public List<StreetDto> Streets { get; set; }
    }

    internal sealed class StreetDto
    {
        public int SiteIndex { get; set; }
        public string Kind { get; set; }
        public float Position { get; set; }
        public float Min { get; set; }
        public float Max { get; set; }
        public float HalfWidth { get; set; }
    }

    internal sealed class BedroomPlansDto
    {
        public Dictionary<string, BedroomPlanDto> Plans { get; set; }
    }

    internal sealed class BedroomPlanDto
    {
        public int Bedrooms { get; set; }
        public string PlanAsset { get; set; }
    }

    internal sealed class StoreysFileDto
    {
        public int ArchetypeCount { get; set; }
        public Dictionary<string, StoreyPlanDto> Archetypes { get; set; }
    }

    internal sealed class StoreyPlanDto
    {
        public int Storeys { get; set; }
        public string PlanAsset { get; set; }
        public int Width { get; set; }
        public int Depth { get; set; }
        public double CellSize { get; set; }
        public string Source { get; set; }
    }
}
