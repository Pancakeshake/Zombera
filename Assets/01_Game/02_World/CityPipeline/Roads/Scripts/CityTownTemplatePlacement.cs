using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>One placed suburb piece, with the changes it took to fit the real ground.</summary>
    public sealed class TownTemplatePlacement
    {
        public string TemplateId;
        public Vector2 Centre;
        public float RotationDegrees;
        public bool Mirrored;
        public int DistrictId;
        public int Ports;
        public int PortsJoined;
        public int PortsClosed;
        public int SharedEdges;
        public int Lots;
        public float AnchorY;
        public float SeedConnectorMeters;
        public float LargestStreetChange;
        public float LargestPadChange;
        public float LargestWallChange;
    }

    /// <summary>A candidate site that took no piece, and the first rule it broke.</summary>
    public sealed class TownTemplateDrop
    {
        public string TemplateId;
        public Vector2 Centre;
        public string Reason;
        /// <summary>The district rotation this candidate would have used, for the diagnostic.</summary>
        public float RotationDegrees;
        public float WorstStreetGradePercent;
        public Vector2 WorstStreetAt;
        public float WorstPadChangeMeters;
        public string WorstPadLot;
    }

    /// <summary>A placed piece's retaining wall, its height measured across the real ground.</summary>
    public sealed class TownLayoutWall
    {
        public readonly List<Vector2> Points = new();
        public float HeightM;
        public string TemplateId;
    }

    /// <summary>
    ///     One suburb district: the town module quarter-turn its pieces share, the smoothed slope
    ///     direction it was split on, and how much that direction varies inside it.
    /// </summary>
    public sealed class TownTemplateDistrict
    {
        public int Id;
        public int RotationQuarter;
        public float SlopePercent;
        public string Band;
        public float SpreadDegrees;
        public int Cells;
        public int Pieces;
    }
}
