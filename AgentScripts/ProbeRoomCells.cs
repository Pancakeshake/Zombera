using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Dumps the room structure of the labelled correct files so the room on each side of an exception
///     seam can be identified, and each room's size measured from its own meshes.
/// </summary>
public static class ProbeRoomCells
{
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly string[] Files =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5_3 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab"
    };

    public static void Run()
    {
        Sb.Clear();
        foreach (var f in Files) Dump(f);
        File.WriteAllText("artifacts/probe-roomcells.txt", Sb.ToString());
        Debug.Log("ProbeRoomCells wrote artifacts/probe-roomcells.txt");
    }

    private static void Dump(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("==== " + Path.GetFileNameWithoutExtension(path) + " ====");
        if (go == null)
        {
            Sb.AppendLine("MISSING");
            return;
        }

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != "Rooms" && t.parent != null && t.parent.name != "Rooms") continue;
            if (t.parent == null) continue;

            var kids = new List<string>();
            var verts = 0;
            var cells = new SortedSet<string>();
            foreach (var c in t.GetComponentsInChildren<Transform>(true))
            {
                if (c == t) continue;
                kids.Add(c.name);
                var mf = c.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) verts += mf.sharedMesh.vertexCount;
                var lp = go.transform.InverseTransformPoint(c.position);
                cells.Add(Mathf.RoundToInt(lp.x * 100f) + "/" + Mathf.RoundToInt(lp.z * 100f));
            }

            Sb.AppendLine("  " + t.name + "  descendants=" + kids.Count + "  verts=" + verts +
                          "  distinctXZ=" + cells.Count);
            var shown = 0;
            foreach (var k in kids)
            {
                if (shown++ >= 8) { Sb.AppendLine("      ..."); break; }
                Sb.AppendLine("      " + k);
            }
        }

        Sb.AppendLine();
    }
}
