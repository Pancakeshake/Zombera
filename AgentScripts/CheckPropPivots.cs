using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Measures where a prop prefab's geometry actually sits relative to its own root, so a prop whose
///     pivot is far outside its mesh can be told apart from a prop that was placed badly.
///
///     Read-only. Writes artifacts/prop-pivot-check.txt and returns it.
/// </summary>
public static class CheckPropPivots
{
    private const string OutFile = "artifacts/prop-pivot-check.txt";

    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Props Library/Bathroom/TissueHanger03.prefab",
        "Assets/02_Shared/Prefabs/Props Library/Bathroom/TissueHanger04.prefab",
        "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom/TowelHanger01 Variant.prefab",
        "Assets/02_Shared/Prefabs/Props Library/Bathroom/BathTub06.prefab",
        "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom/Toilet03 Variant.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        foreach (var path in Paths)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            sb.AppendLine("=== " + path);
            if (go == null)
            {
                sb.AppendLine("  !! not found");
                continue;
            }

            sb.AppendLine($"  root localPosition={go.transform.localPosition} " +
                          $"localScale={go.transform.localScale}");

            var renderers = go.GetComponentsInChildren<Renderer>(true);
            sb.AppendLine($"  renderers: {renderers.Length}");

            var has = false;
            var b = new Bounds();
            foreach (var r in renderers)
            {
                if (r is MeshRenderer || r is SkinnedMeshRenderer)
                {
                    // Bounds in the ROOT's local space: transform the world bounds by the inverse root matrix.
                    var m = go.transform.worldToLocalMatrix * r.localToWorldMatrix;
                    var local = r.localBounds;
                    var c = m.MultiplyPoint3x4(local.center);
                    var e = local.extents;
                    var size = new Vector3(
                        Mathf.Abs(m.MultiplyVector(new Vector3(e.x, 0, 0)).x) +
                        Mathf.Abs(m.MultiplyVector(new Vector3(0, e.y, 0)).x) +
                        Mathf.Abs(m.MultiplyVector(new Vector3(0, 0, e.z)).x),
                        Mathf.Abs(m.MultiplyVector(new Vector3(e.x, 0, 0)).y) +
                        Mathf.Abs(m.MultiplyVector(new Vector3(0, e.y, 0)).y) +
                        Mathf.Abs(m.MultiplyVector(new Vector3(0, 0, e.z)).y),
                        Mathf.Abs(m.MultiplyVector(new Vector3(e.x, 0, 0)).z) +
                        Mathf.Abs(m.MultiplyVector(new Vector3(0, e.y, 0)).z) +
                        Mathf.Abs(m.MultiplyVector(new Vector3(0, 0, e.z)).z));
                    var rb = new Bounds(c, size * 2f);
                    if (!has) { b = rb; has = true; }
                    else b.Encapsulate(rb);
                }
            }

            if (!has)
            {
                sb.AppendLine("  no mesh renderers");
                continue;
            }

            sb.AppendLine($"  geometry in ROOT local space: " +
                          $"min=({b.min.x:F2},{b.min.y:F2},{b.min.z:F2}) " +
                          $"max=({b.max.x:F2},{b.max.y:F2},{b.max.z:F2})");
            sb.AppendLine($"  distance of geometry centre from root pivot: {b.center.magnitude:F2} m");

            foreach (var r in renderers)
                sb.AppendLine($"      {r.name}  type={r.GetType().Name}  " +
                              $"localPos={r.transform.localPosition}");
        }

        var full = Path.GetFullPath(OutFile);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? ".");
        File.WriteAllText(full, sb.ToString());
        return sb.ToString();
    }
}
