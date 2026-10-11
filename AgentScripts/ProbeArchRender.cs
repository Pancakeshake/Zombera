using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Builds ONE isolated wall line with a single arch span, and renders it from the side, so the arch
///     assembly can be LOOKED at instead of inferred from piece positions.
/// </summary>
/// <remarks>
///     The kit's pieces all report a 3 x 3 x 0.1 bounding box and their geometry is two thin slivers at their
///     ends, so reading positions says very little about what the assembly looks like. A render does not have
///     that problem. Deliberately isolated from the generator: nothing here depends on room planning.
/// </remarks>
public static class ProbeArchRender
{
    private const string KitFolder = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";
    private const string OutPng = "artifacts/arch-render.png";

    private static readonly string[] Line =
    {
        "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Middle", "Arch_Kit_Right", "Arch_Kit_Top_3m"
    };

    public static void Run()
    {
        var root = new GameObject("ArchRenderRoot");
        try
        {
            // A 2-tile span assembled exactly as PlaceArchSpan does it: Left at the left edge, Right at the
            // right edge, one tile apart (CellSize = 3).
            var left = Instantiate("Arch_Kit_Left", root.transform, new Vector3(0f, 0f, 0f));
            var right = Instantiate("Arch_Kit_Right", root.transform, new Vector3(3f, 0f, 0f));

            // And, separately, the same span as a single Standard piece plus a header across it.
            var standard = Instantiate("Arch_Kit_Standard_3m", root.transform, new Vector3(0f, 0f, 8f));
            var header = Instantiate("Arch_Kit_Middle", root.transform, new Vector3(3f, 2.5f, 8f));

            // Three-tile span: Left + Header + Right, the generator's path for a 3-wide boundary.
            Instantiate("Arch_Kit_Left", root.transform, new Vector3(0f, 0f, 16f));
            Instantiate("Arch_Kit_Middle", root.transform, new Vector3(3f, 2.5f, 16f));
            Instantiate("Arch_Kit_Right", root.transform, new Vector3(6f, 0f, 16f));

            var report = new System.Text.StringBuilder();
            report.AppendLine("row 1 (z=0) : Left@0 + Right@3         [generator path, 2-tile span]");
            report.AppendLine("row 2 (z=8) : Standard@0 + Middle@3(y2.5)");
            report.AppendLine("row 3 (z=16): Left@0 + Middle@3 + Right@6  [generator path, 3-tile span]");
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var min = float.MaxValue; var max = float.MinValue;
                foreach (var mf in t.GetComponentsInChildren<MeshFilter>())
                {
                    if (mf.sharedMesh == null) continue;
                    foreach (var v in mf.sharedMesh.vertices)
                    {
                        var w = mf.transform.TransformPoint(v).x;
                        min = Mathf.Min(min, w); max = Mathf.Max(max, w);
                    }
                }
                if (min > max) continue;
                report.AppendLine("  " + t.name.PadRight(24) + " x[" + min.ToString("0.##") + ".." +
                                  max.ToString("0.##") + "]  y=" + t.localPosition.y.ToString("0.##"));
            }

            // COMPARE the three arch-cap pieces directly: do they differ at all?
            report.AppendLine();
            report.AppendLine("vertex signature of each cap piece (x rounded to 0.1, y rounded to 0.1):");
            foreach (var piece in Line)
            {
                var prefab = FindPrefab(piece);
                if (prefab == null) { report.AppendLine("  " + piece + " NOT FOUND"); continue; }

                var sb = new System.Text.StringBuilder();
                var seen = new System.Collections.Generic.HashSet<string>();
                foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>())
                {
                    if (mf.sharedMesh == null) continue;
                    foreach (var v in mf.sharedMesh.vertices)
                    {
                        var w = mf.transform.TransformPoint(v);
                        seen.Add(w.x.ToString("0.0") + "/" + w.y.ToString("0.0"));
                    }
                }
                var list = new System.Collections.Generic.List<string>(seen);
                list.Sort();
                report.AppendLine("  " + piece.PadRight(24) + " distinct(x,y)=" + list.Count +
                                  "  sample=" + string.Join(" ", list.GetRange(0, Mathf.Min(6, list.Count)).ToArray()));
            }

            File.WriteAllText("artifacts/probe-archrender.txt", report.ToString());
            Debug.Log("ProbeArchRender wrote artifacts/probe-archrender.txt");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static GameObject Instantiate(string piece, Transform parent, Vector3 pos)
    {
        var prefab = FindPrefab(piece);
        if (prefab == null) return null;

        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.identity;
        return go;
    }

    private static GameObject FindPrefab(string pieceName)
    {
        var guids = AssetDatabase.FindAssets(pieceName + " t:Prefab", new[] { KitFolder });
        foreach (var g in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            if (Path.GetFileNameWithoutExtension(path) == pieceName)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        return null;
    }
}
