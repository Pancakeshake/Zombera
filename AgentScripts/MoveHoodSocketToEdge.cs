// Moves each hood's socket to its FAR-LEFT edge at its LOWEST point, as described: the hood still ends up over the
// stove, but it connects to the cupboard from an edge rather than from its centre.
//
// THE POSITION CHANGES FROM (centre, top) TO (left edge, bottom):
//   was  (0.0000,  0.0000, centreZ)   canopy centre on the TOP plane
//   now  (minX,     minY,   centreZ)  far-left edge at the LOWEST point
//
// THE CABINET SIDE IS DELIBERATELY NOT TOUCHED YET. Moving the hood's socket to an edge changes what the hood
// does when it mates — the socket is no longer on the hood's centre-line, so the hood no longer centres on
// whatever it attaches to. Moving both sides at once would hide which change caused what; the hood test is re-run
// so the resulting offset is MEASURED, and the cupboard socket can then be authored against a real number.
//
// The edge is the hood's local -X (its left, given the cabinets' front is -Z). Swapping to the right edge is the
// single MinX/MaxX choice below.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class MoveHoodSocketToEdge
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/hood-socket-edge.txt";
    private const string SocketName = "SnapSocket_Exhaust";

    public static string Run()
    {
        var report = new StringBuilder(4096);
        var moved = 0;

        report.AppendLine("=== hood sockets moved to (far-left edge, lowest point, canopy centre Z)");

        for (var i = 1; i <= 7; i++)
        {
            var path = $"{K}KitchenExhaust{i:00} Variant.prefab";
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null)
            {
                report.AppendLine($"  KitchenExhaust{i:00}  !! could not load");
                continue;
            }

            try
            {
                var socket = contents.transform.Find(SocketName);
                if (socket == null)
                {
                    report.AppendLine($"  KitchenExhaust{i:00}  !! no {SocketName}");
                    continue;
                }

                var toRoot = contents.transform.worldToLocalMatrix;
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                var found = false;

                foreach (var filter in contents.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = filter.sharedMesh;
                    if (mesh == null) continue;

                    var matrix = toRoot * filter.transform.localToWorldMatrix;
                    foreach (var v in mesh.vertices)
                    {
                        var p = matrix.MultiplyPoint3x4(v);
                        min = Vector3.Min(min, p);
                        max = Vector3.Max(max, p);
                        found = true;
                    }
                }

                if (!found) continue;

                var before = socket.localPosition;

                // Far-left edge in X, lowest point in Y, canopy centre in Z.
                var target = new Vector3(min.x, min.y, (min.z + max.z) * 0.5f);
                socket.localPosition = target;

                report.AppendLine($"  KitchenExhaust{i:00}  ({before.x:F4}, {before.y:F4}, {before.z:F4}) " +
                                  $"-> ({target.x:F4}, {target.y:F4}, {target.z:F4})");
                report.AppendLine($"  {"",-15} width {max.x - min.x:F4}  so the socket now sits " +
                                  $"{(max.x + min.x) * 0.5f - min.x:F4} m from the hood's centre-line");

                PrefabUtility.SaveAsPrefabAsset(contents, path, out _);
                moved++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[MoveHoodSocketToEdge] {moved} hood sockets moved to (minX, minY, centreZ).\n" +
                         "Cupboard side untouched — see the hood test for the resulting alignment.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }
}
