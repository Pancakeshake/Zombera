using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// For the two exception pieces, reports the rooms either side and their cell counts, to test whether the
// pull goes toward the SMALLER room rather than toward the footprint centre.
//
// Across eleven buildings every piece pulls toward centre except two, and in both wrong/correct pairs the
// correction is exactly that one piece moving the other way. If room size explains those two, the rule is
// "toward the smaller room, falling back to centre" — and the two agree everywhere else.
public static class ProbeRooms
{
    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x5/Residential_1_Bedroom_4x5 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x5/Residential_1_Bedroom_4x5.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6.prefab"
    };

    public static string Run()
    {
        var sb = new StringBuilder();

        foreach (var p in Paths)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            sb.Append("\n=== ").Append(System.IO.Path.GetFileName(p))
              .Append(go == null ? "  NOT FOUND" : string.Empty).Append(" ===\n");
            if (go == null) continue;

            // Room rectangles, with a cell count derived from the rectangle (not from overlap).
            var rooms = new List<(string name, float x0, float x1, float z0, float z1, int cells)>();
            foreach (var rv in go.GetComponentsInChildren<Zombera.Data.RoomVolume>(true))
            {
                var w = Mathf.RoundToInt((rv.boundsMax.x - rv.boundsMin.x) / 3f);
                var d = Mathf.RoundToInt((rv.boundsMax.z - rv.boundsMin.z) / 3f);
                rooms.Add((rv.name.Replace("_L0", string.Empty),
                    rv.boundsMin.x, rv.boundsMax.x, rv.boundsMin.z, rv.boundsMax.z, w * d));
            }

            foreach (var r in rooms)
                sb.Append("  ").Append(r.name.PadRight(14))
                  .Append(" x ").Append(r.x0.ToString("F1")).Append("..").Append(r.x1.ToString("F1"))
                  .Append("  z ").Append(r.z0.ToString("F1")).Append("..").Append(r.z1.ToString("F1"))
                  .Append("  cells=").Append(r.cells).Append('\n');

            // Which room sits either side of each interior piece.
            sb.Append("  pieces and the room each side of their seam:\n");
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("IntWall", StringComparison.Ordinal)) continue;
                if (t.name.StartsWith("IntWall_Door_", StringComparison.Ordinal)) continue;

                var mf = t.GetComponentInChildren<MeshFilter>();
                var size = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.size : Vector3.one;
                var world = t.rotation * size;
                var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);
                var line = alongZ ? t.localPosition.x : t.localPosition.z;
                var along = alongZ ? t.localPosition.z : t.localPosition.x;
                var half = Mathf.Max(size.x, size.z) * 0.5f;

                string minus = null, plus = null;
                foreach (var r in rooms)
                {
                    var inAcrossMinus = alongZ
                        ? line - 0.5f >= r.x0 - 0.01f && line - 0.5f <= r.x1 + 0.01f
                        : line - 0.5f >= r.z0 - 0.01f && line - 0.5f <= r.z1 + 0.01f;
                    var inAcrossPlus = alongZ
                        ? line + 0.5f >= r.x0 - 0.01f && line + 0.5f <= r.x1 + 0.01f
                        : line + 0.5f >= r.z0 - 0.01f && line + 0.5f <= r.z1 + 0.01f;
                    var inAlong = alongZ
                        ? along >= r.z0 - 0.01f && along <= r.z1 + 0.01f
                        : along >= r.x0 - 0.01f && along <= r.x1 + 0.01f;
                    if (!inAlong) continue;
                    if (inAcrossMinus) minus = r.name + "(" + r.cells + ")";
                    if (inAcrossPlus) plus = r.name + "(" + r.cells + ")";
                }

                _ = half;
                sb.Append("    ").Append(t.name.PadRight(26))
                  .Append(alongZ ? "alongZ x=" : "alongX z=").Append(line.ToString("F3"))
                  .Append("   ").Append((minus ?? "(none)").PadRight(18))
                  .Append(" | ").Append(plus ?? "(none)")
                  .Append('\n');
            }
        }

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-rooms.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeRooms] wrote " + outPath);
        return sb.ToString();
    }
}
