using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public enum CountrysideUse : byte
    {
        None = 0,
        Arable = 1,
        Pasture = 2,
        Orchard = 3,
        Woodlot = 4
    }

    /// <summary>Deterministic countryside plan on the coarse (30 m) grid.</summary>
    public sealed partial class CountrysidePlan
    {
        public int Version = 1;
        public int Seed;
        public int Width;
        public int Height;
        public float CellSizeMeters;
        public Vector2 OriginXZ;
        /// <summary>Coarse use, row-major z*Width+x.</summary>
        public byte[] Use;
        public List<CountrysideField> Fields = new List<CountrysideField>();
        public List<CountrysideFarmstead> Farmsteads = new List<CountrysideFarmstead>();
        public List<CountrysideHouse> Houses = new List<CountrysideHouse>();
        public List<CountrysideBoundary> Boundaries = new List<CountrysideBoundary>();
        public List<CountrysideTrack> Tracks = new List<CountrysideTrack>();
        public CountrysideStats Stats = new CountrysideStats();
    }

    public sealed class CountrysideField
    {
        public int Id;
        public int Farm;
        public CountrysideUse Use;
        public float AreaM2;
        public Vector2 Centroid;
    }

    public sealed class CountrysideFarmstead
    {
        public int Id;
        public int RoadId;
        public Vector2 Center;
        public float YawDeg;
        public Vector2[] Lane;
        public List<CountrysideBuilding> Buildings = new List<CountrysideBuilding>();
    }

    public sealed class CountrysideBuilding
    {
        public string Kind;
        public Vector2[] Corners;
    }

    public sealed class CountrysideHouse
    {
        public int Id;
        public int RoadId;
        public Vector2 Center;
        public float YawDeg;
        public float TownDistanceMeters;
        public Vector2[] Corners;
        public Vector2[] Drive; // road edge -> front door
    }

    public sealed class CountrysideBoundary
    {
        public string Kind;
        public Vector2 A;
        public Vector2 B;
    }

    public sealed class CountrysideTrack
    {
        public int Farm;
        public Vector2[] Points;
    }

    public sealed class CountrysideStats
    {
        public int Farmsteads;
        public int Fields;
        public int Arable;
        public int Pasture;
        public int Orchard;
        public int Woodlot;
        public int Houses;
        public int EligibleCells;
        public int FarmedCells;
        public float FarmedShare;
        public float HedgerowMeters;
        public float FenceMeters;
        public float TrackMeters;
    }
}
