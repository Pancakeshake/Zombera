// Compares the base and wall corners' socket layouts, to find why their arms do not stack.
//
// Both corners seat the same way - Back on wall A, WallRight on wall B - and both arms chain from FrontRight. So
// the arms stack only if the two FrontRight sockets end up at the same place once seated. The Z difference is the
// one that matters: wall B is the X wall, so an arm running along it advances in Z, and a Z offset at the socket
// becomes the same offset at every piece downstream. That is the 1501.7 mm the hood was out by.
//
// Read-only. Writes artifacts/corner-socket-compare.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CompareCornerSockets
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/corner-socket-compare.txt";

    private static readonly string[] Names =
    {
        "SnapSocket_Left", "SnapSocket_Right", "SnapSocket_Back",
        "SnapSocket_WallLeft", "SnapSocket_WallRight",
        "SnapSocket_FrontLeft", "SnapSocket_FrontRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(4096);

        var baseCorner = AssetDatabase.LoadAssetAtPath<GameObject>(K + "CabinetBase_ACorner01 Variant.prefab");
        var wallCorner = AssetDatabase.LoadAssetAtPath<GameObject>(K + "CabinetWall_ACorner02 Variant.prefab");

        if (baseCorner == null || wallCorner == null) return "!! corner prefabs not found";

        report.AppendLine("══ SOCKET POSITIONS (root-local) ══");
        report.AppendLine("  socket                   base corner              wall corner              delta Z");
        foreach (var name in Names)
        {
            var a = baseCorner.transform.Find(name);
            var b = wallCorner.transform.Find(name);
            var pa = a != null ? a.localPosition : Vector3.zero;
            var pb = b != null ? b.localPosition : Vector3.zero;
            report.AppendLine($"  {name,-24} {(a != null ? pa.ToString("F4") : "MISSING"),-24} " +
                              $"{(b != null ? pb.ToString("F4") : "MISSING"),-24} " +
                              $"{(a != null && b != null ? (pb.z - pa.z) * 1000f : 0f),8:F1} mm");
        }

        report.AppendLine();
        report.AppendLine("══ BOUNDS (root-local) ══");
        foreach (var (label, prefab) in new[] { ("base ACorner01", baseCorner), ("wall ACorner02", wallCorner) })
        {
            var toRoot = prefab.transform.worldToLocalMatrix;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                foreach (var v in mesh.vertices)
                {
                    var p = matrix.MultiplyPoint3x4(v);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }

            report.AppendLine($"  {label,-14} X=[{min.x:F4},{max.x:F4}] ({max.x - min.x:F4})  " +
                              $"Z=[{min.z:F4},{max.z:F4}] ({max.z - min.z:F4})  " +
                              $"Y=[{min.y:F4},{max.y:F4}]");
        }

        report.AppendLine();
        report.AppendLine("── the arms stack when the two FrontRight sockets land at the same Z once both corners are");
        report.AppendLine("   seated Back-on-wall-A and WallRight-on-wall-B. A non-zero Z delta becomes the offset at");
        report.AppendLine("   every piece downstream, because both arms advance in Z.");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }
}
