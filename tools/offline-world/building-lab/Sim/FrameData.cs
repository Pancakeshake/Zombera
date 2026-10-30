// FrameData.cs — renderer payloads. Sim code produces data; Program renders it to PNG.
using System.Collections.Generic;

namespace Zombera.BuildingLab.Sim
{
    public sealed class HeatmapFrame
    {
        public string Title = "";
        public string Subtitle = "";
        public int Columns;
        public int Rows;
        public string[] Cells = System.Array.Empty<string>();
        public List<KeyValuePair<string, string>> Legend = new List<KeyValuePair<string, string>>();
    }

    public sealed class RaidHeatmapFrame
    {
        public string Title = "";
        public string Subtitle = "";
        public int Columns;
        public int Rows;
        public float[] Values = System.Array.Empty<float>();
        public float Min;
        public float Max;
        public string RowAxis = "baseValue";
        public string ColumnAxis = "heat";
        public string[] ColumnLabels = System.Array.Empty<string>();
        public string[] RowLabels = System.Array.Empty<string>();
    }

    public sealed class ConstructionFrame
    {
        public float Seconds;
        public List<string> Labels = new List<string>();
        public List<float> Progress = new List<float>();
        public List<float> CompletedAt = new List<float>();
    }

    public sealed class BreachFrame
    {
        public float Seconds;
        public float BoardFraction;
        public float DoorFraction;
        public float BoardHp;
        public float DoorHp;
        public float BoardMaxHp;
        public float DoorMaxHp;
        public bool BoardBroken;
        public float DamagePerSecond;
    }

    public sealed class SiegeFrame
    {
        public int Hour;
        public int Raiders;
        public bool Arrived;
        public List<float> WallFractions = new List<float>();
        public List<float> WallHp = new List<float>();
        public List<int> WallTiers = new List<int>();
        public List<float> Damage = new List<float>();
    }
}
