// Measures the bathroom prop prefabs the way the palette's populate pass does, and compares the result with what
// the palette actually stored.
//
// Six of seven TissueHanger entries hold extents around 19-47 m, which places their pivots far outside any room.
// Either the prefabs genuinely have geometry that far from their origin, or the populate pass measured them in a
// frame that is not the prefab's own. Those two answers need different fixes, so this prints the truth for each.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class BathroomPropExtentAudit
{
    public static void Run()
    {
        var sb = new StringBuilder();
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset");

        if (palette == null)
        {
            Write(sb.AppendLine("no Bathroom palette"));
            return;
        }

        var modules = palette.BuildModules();
        sb.AppendLine($"palette '{palette.name}' holds {modules.Count} enabled module(s)");
        sb.AppendLine("columns: prefab | palette minRun..maxRun  minDepth..maxDepth | fresh measurement in prefab frame");
        sb.AppendLine();

        var preview = EditorSceneManager.NewPreviewScene();
        var suspect = 0;

        try
        {
            for (var i = 0; i < modules.Count; i++)
            {
                var m = modules[i];
                var prefab = RoomPropPlacementTool.ResolveProp(palette, m.Prefab, m.Guid);
                if (prefab == null)
                {
                    sb.AppendLine($"{m.Prefab,-26} UNRESOLVED");
                    continue;
                }

                // Measured with the prefab instanced at the origin with identity rotation: that is its own frame,
                // and it is the frame the palette's extents are supposed to be in.
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                var counted = 0;

                foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    var b = r.bounds;
                    if (b.size == Vector3.zero) continue;
                    min = Vector3.Min(min, b.min);
                    max = Vector3.Max(max, b.max);
                    counted++;
                }

                Object.DestroyImmediate(instance);

                if (counted == 0)
                {
                    sb.AppendLine($"{m.Prefab,-26} no renderers");
                    continue;
                }

                // How far the geometry sits from its own origin, which is what the palette's extents describe.
                var reach = Mathf.Max(Mathf.Abs(min.x), Mathf.Abs(max.x),
                    Mathf.Abs(min.z), Mathf.Abs(max.z));

                var mismatch =
                    Mathf.Abs(m.MinAlongRun - min.x) > 0.05f || Mathf.Abs(m.MaxAlongRun - max.x) > 0.05f ||
                    Mathf.Abs(m.MinDepth - min.z) > 0.05f || Mathf.Abs(m.MaxDepth - max.z) > 0.05f;

                if (mismatch) suspect++;

                sb.AppendLine($"{m.Prefab,-26}"
                              + $" palette x {m.MinAlongRun,8:F3}..{m.MaxAlongRun,8:F3}"
                              + $" z {m.MinDepth,8:F3}..{m.MaxDepth,8:F3}"
                              + $"  ||  actual x {min.x,8:F3}..{max.x,8:F3}"
                              + $" z {min.z,8:F3}..{max.z,8:F3}"
                              + $"  reach={reach,7:F2}"
                              + (mismatch ? "   *** MISMATCH" : ""));
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        sb.AppendLine();
        sb.AppendLine($"modules whose stored extents disagree with the prefab: {suspect} of {modules.Count}");
        Write(sb);
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "bathroom-prop-extents.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[BathroomPropExtentAudit] wrote " + outPath);
    }
}
