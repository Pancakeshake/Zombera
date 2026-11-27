using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Raw fine-grid countryside inputs, independent of the Unity scene.</summary>
    public sealed class CountrysideInput
    {
        public int Seed;
        public int Width;
        public int Height;
        public float CellSize;
        public Vector2 OriginXZ;
        public float[] Heights;
        public bool[] Water;
        public bool[] Settled;
        /// <summary>Fine cover: 0 open, 1 forest, 2 wetland, 3 no-farm.</summary>
        public byte[] Cover;
        public List<CountrysideRoad> Roads;
    }

    public sealed class CountrysideRoad
    {
        public int Id;
        /// <summary>0 highway, 1 arterial, 2 local.</summary>
        public int Rank;
        public float WidthMeters;
        public Vector2[] Points;
    }
}
