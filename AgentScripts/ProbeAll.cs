using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Reads every named prefab and reports each interior piece's offset from its seam, organised by building.
//
// The aim is to find what distinguishes the two reported-wrong files from the nine reported-correct ones.
// Every earlier attempt to derive this rule reasoned from one or two buildings; this puts all eleven in
// one table so a rule has to survive all of them at once, and any exception is visible next to its peers.
public static class ProbeAll
{
    private sealed class Entry
    {
        public string Building;
        public string Piece;
        public bool AlongZ;
        public float Line;        // thickness-axis coordinate
        public float Seam;        // nearest 1.5 multiple
        public float Offset;      // line - seam
        public float Centre;      // footprint centre on that axis
        public bool IsWrong;
    }

    private static readonly (string path, bool wrong)[] Files =
    {
        ("6x3/Residential_1_Bedroom_6x3.prefab", false),
        ("5x5/Residential_1_Bedroom_5x5.prefab", false),
        ("5x4/Residential_1_Bedroom_5x4.prefab", false),
        ("6x4/Residential_1_Bedroom_6x4.prefab", false),
        ("5x5/Residential_1_Bedroom_5x5_2.prefab", false),
        ("3x3/Residential_1_Bedroom_3x3.prefab", false),
        ("6x6/Residential_1_Bedroom_6x6.prefab", false),
        ("4x6/Residential_1_Bedroom_4x6.prefab", true),
        ("4x6/Residential_1_Bedroom_4x6 1.prefab", false),
        ("4x5/Residential_1_Bedroom_4x5.prefab", true),
        ("4x5/Residential_1_Bedroom_4x5 1.prefab", false)
    };

    private const string Root =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/";

    public static string Run()
    {
        var sb = new StringBuilder();
        var all = new List<Entry>();

        foreach (var (rel, wrong) in Files)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(Root + rel);
            if (go == null)
            {
                sb.Append("MISSING ").Append(rel).Append('\n');
                continue;
            }

            var building = System.IO.Path.GetFileNameWithoutExtension(rel);

            // Footprint centre from the perimeter pieces.
            var minX = float.MaxValue; var maxX = float.MinValue;
            var minZ = float.MaxValue; var maxZ = float.MinValue;
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("Wall_L", StringComparison.Ordinal)) continue;
                var mf = t.GetComponentInChildren<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var size = mf.sharedMesh.bounds.size;
                var world = t.rotation * size;
                var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);
                var halfLong = Mathf.Max(size.x, size.z) * 0.5f;
                var halfThick = Mathf.Min(size.x, size.z) * 0.5f;

                minX = Mathf.Min(minX, alongZ ? t.localPosition.x - halfThick : t.localPosition.x - halfLong);
                maxX = Mathf.Max(maxX, alongZ ? t.localPosition.x + halfThick : t.localPosition.x + halfLong);
                minZ = Mathf.Min(minZ, alongZ ? t.localPosition.z - halfLong : t.localPosition.z - halfThick);
                maxZ = Mathf.Max(maxZ, alongZ ? t.localPosition.z + halfLong : t.localPosition.z + halfThick);
            }

            var centreX = (minX + maxX) * 0.5f;
            var centreZ = (minZ + maxZ) * 0.5f;

            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("IntWall", StringComparison.Ordinal)) continue;
                var mf = t.GetComponentInChildren<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                var size = mf.sharedMesh.bounds.size;
                var world = t.rotation * size;
                var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);
                var line = alongZ ? t.localPosition.x : t.localPosition.z;

                all.Add(new Entry
                {
                    Building = building.Replace("Residential_1_Bedroom_", string.Empty),
                    Piece = t.name,
                    AlongZ = alongZ,
                    Line = line,
                    Seam = Mathf.Round(line / 1.5f) * 1.5f,
                    Offset = line - Mathf.Round(line / 1.5f) * 1.5f,
                    Centre = alongZ ? centreX : centreZ,
                    IsWrong = wrong
                });
            }
        }

        // Table, grouped by building.
        sb.Append("building      axis    piece                      line    seam   offset   centre   away?\n");
        foreach (var e in all)
        {
            var away = Mathf.Sign(e.Offset) != 0
                       && Mathf.Sign(e.Offset) != Mathf.Sign(e.Centre - e.Seam);
            sb.Append(e.Building.PadRight(13))
              .Append(e.AlongZ ? "alongZ  " : "alongX  ")
              .Append(e.Piece.PadRight(26))
              .Append(e.Line.ToString("F3").PadLeft(8))
              .Append(e.Seam.ToString("F2").PadLeft(7))
              .Append(e.Offset.ToString("+0.000;-0.000;0.000").PadLeft(9))
              .Append(e.Centre.ToString("F2").PadLeft(9))
              .Append(away ? "   AWAY" : "   toward")
              .Append('\n');
        }

        // Summary: how many pieces pull toward centre vs away, split by building and by reported verdict.
        sb.Append("\nper building:\n");
        sb.Append("  building      pieces  toward  away  onSeam   reported\n");
        foreach (var g in Group(all))
        {
            var toward = 0; var away = 0; var onSeam = 0;
            foreach (var e in g.Value)
            {
                if (Mathf.Abs(e.Offset) < 0.001f) { onSeam++; continue; }
                if (Mathf.Sign(e.Offset) == Mathf.Sign(e.Centre - e.Seam)) toward++;
                else away++;
            }
            sb.Append("  ").Append(g.Key.PadRight(13))
              .Append(g.Value.Count.ToString().PadLeft(5))
              .Append(toward.ToString().PadLeft(8))
              .Append(away.ToString().PadLeft(6))
              .Append(onSeam.ToString().PadLeft(8))
              .Append("   ").Append(g.Value[0].IsWrong ? "WRONG" : "correct")
              .Append('\n');
        }

        // Totals by verdict.
        var totToward = 0; var totAway = 0; var totOn = 0;
        foreach (var e in all)
        {
            if (Mathf.Abs(e.Offset) < 0.001f) totOn++;
            else if (Mathf.Sign(e.Offset) == Mathf.Sign(e.Centre - e.Seam)) totToward++;
            else totAway++;
        }
        sb.Append("\ntotal: toward=").Append(totToward).Append(" away=").Append(totAway)
          .Append(" onSeam=").Append(totOn).Append('\n');

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-all.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeAll] wrote " + outPath);
        return sb.ToString();
    }

    private static Dictionary<string, List<Entry>> Group(List<Entry> all)
    {
        var map = new Dictionary<string, List<Entry>>();
        foreach (var e in all)
        {
            if (!map.TryGetValue(e.Building, out var list))
            {
                list = new List<Entry>();
                map[e.Building] = list;
            }
            list.Add(e);
        }
        return map;
    }
}
