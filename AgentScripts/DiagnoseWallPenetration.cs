// Reports the world-space Z extents of the wall and of both runs in the hood-run scene, so penetration is a
// measured number rather than an impression.
//
// The cabinets are 0.6001 deep and their Left/Right sockets sit on the BACK face (local max Z = 0.5470), so
// placement puts the back exactly on the wall's inner plane by construction. If anything is through the wall, the
// build is wrong somewhere and this says where.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class DiagnoseWallPenetration
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/HoodRunTest.unity";
    private const string OutFile = "artifacts/wall-penetration.txt";
    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;

    public static string Run()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;
            if (!open.path.Contains("03_Tooling Scenes"))
                return $"!! '{open.name}' has unsaved changes.";
            Zombera.Editor.SceneDirtiness.ClearForTests("diagnosing wall penetration");
        }

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var report = new StringBuilder(4096);

        var wallInner = -RoomHalf;
        var wallOuter = -RoomHalf - WallThickness;

        report.AppendLine("══ WALL ══");
        report.AppendLine($"  inner face Z = {wallInner:F4}   outer face Z = {wallOuter:F4}");

        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name.StartsWith("Wall_back"))
            {
                var b = Bounds(root);
                report.AppendLine($"  Wall_back slab spans Z [{b.min.z:F4}, {b.max.z:F4}]");
            }
        }

        report.AppendLine();
        report.AppendLine("══ SCENE ROOTS ══");
        foreach (var root in scene.GetRootGameObjects())
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                report.AppendLine($"  {root.name,-14} (no renderers)");
                continue;
            }

            var b = Bounds(root);
            var through = b.min.z < wallInner ? wallInner - b.min.z : 0f;
            report.AppendLine($"  {root.name,-14} Z [{b.min.z:F4}, {b.max.z:F4}]  " +
                              $"X [{b.min.x:F4}, {b.max.x:F4}]  Y [{b.min.y:F4}, {b.max.y:F4}]  " +
                              $"{(through > 0.0005f ? $"*** {through * 1000f:F1} mm THROUGH THE WALL ***" : "clear")}");
        }

        report.AppendLine();
        report.AppendLine("══ PER-PIECE inside the wall run ══");
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name != "HoodRun") continue;
            for (var i = 0; i < root.transform.childCount; i++)
            {
                var arm = root.transform.GetChild(i);
                for (var j = 0; j < arm.childCount; j++)
                {
                    var piece = arm.GetChild(j).gameObject;
                    var b = Bounds(piece);
                    var through = b.min.z < wallInner ? wallInner - b.min.z : 0f;
                    report.AppendLine($"  {arm.name}/{piece.name,-14} Z [{b.min.z:F4}, {b.max.z:F4}]  " +
                                      $"{(through > 0.0005f ? $"*** {through * 1000f:F1} mm through ***" : "clear")}");
                }
            }
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static Bounds Bounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(Vector3.zero, Vector3.zero);
        var b = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        return b;
    }
}
