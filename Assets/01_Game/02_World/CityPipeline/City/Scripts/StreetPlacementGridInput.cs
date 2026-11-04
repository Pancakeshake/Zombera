using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>One carriageway band: a road polyline plus its half width.</summary>
    public struct StreetPlacementRoadBand
    {
        public IReadOnlyList<Vector2> PointsXZ;
        public float CarriagewayHalfWidthMeters;
    }

    /// <summary>One junction mouth: JUNCTION is stamped over this disc.</summary>
    public struct StreetPlacementJunctionBand
    {
        public Vector2 CenterXZ;
        public float RadiusMeters;
    }

    /// <summary>One painted driveway / door-path strip (a segment of a given width).</summary>
    public struct StreetPlacementPath
    {
        public Vector2 StartXZ;
        public Vector2 EndXZ;
        public float WidthMeters;
    }

    /// <summary>One district block outline; its fill becomes the footpath corridor layer.</summary>
    public struct StreetPlacementBlockOutline
    {
        public IReadOnlyList<Vector2> OutlineXZ;
        public Rect BoundsXZ;
    }

    /// <summary>One lot / park parcel rect.</summary>
    public struct StreetPlacementParcel
    {
        public Rect BoundsXZ;
        public bool IsPark;
    }

    /// <summary>One building footprint plus its street-facing door path.</summary>
    public struct StreetPlacementBuildingPad
    {
        public Rect FootprintXZ;
        public Vector2 DoorXZ;
        public Vector2 DoorPathEndXZ;
        public bool HasDoorPath;
        public float DoorPathWidthMeters;
    }

    /// <summary>
    ///     Pure description of a city for <see cref="StreetPlacementGridBuilder" />. The runtime host
    ///     fills this from roads, markers, lots, buildings and driveway crossings; offline checks fill
    ///     the same structs from a synthetic city, so both rasterise with identical code.
    /// </summary>
    public sealed class StreetPlacementGridInput
    {
        /// <summary>Overall city bounds. Left zero to let the builder derive them from the geometry.</summary>
        public Rect BoundsXZ;

        public float CellSizeMeters = StreetPlacementGrid.DefaultCellSizeMeters;
        public float KerbWidthMeters = 0.4f;
        public float SidewalkWidthMeters = 2f;

        public readonly List<StreetPlacementRoadBand> Roads = new();
        public readonly List<StreetPlacementJunctionBand> Junctions = new();
        public readonly List<StreetPlacementBlockOutline> Blocks = new();
        public readonly List<StreetPlacementParcel> Parcels = new();
        public readonly List<StreetPlacementBuildingPad> Buildings = new();
        public readonly List<StreetPlacementPath> Driveways = new();
    }
}
