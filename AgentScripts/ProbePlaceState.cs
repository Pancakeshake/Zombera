// ProbePlaceState.cs
// Reports what the "placed" inputs currently are: the scale of every timeline holder (a manual resize would show here),
// and the source model's import settings plus file time (a re-export or a reimport would show there instead).
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProbePlaceState
{
    private const string Source =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_AI_White_T_Shirt_1018070503_texture.fbx";

    public static string Run()
    {
        var text = new StringBuilder();
        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();

        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            if (root == null || !root.name.StartsWith("~UmaFitTimeline", System.StringComparison.Ordinal)) continue;

            text.AppendLine("timeline root '" + root.name + "' scale=" + S(root.transform.localScale));
            for (var c = 0; c < root.transform.childCount; c++)
            {
                var child = root.transform.GetChild(c);
                text.AppendLine("  '" + child.name + "' pos=" + S(child.localPosition) +
                                " rot=" + child.localRotation.eulerAngles.ToString("F1") +
                                " scale=" + S(child.localScale));

                for (var g = 0; g < child.childCount; g++)
                {
                    var grandchild = child.GetChild(g);
                    text.AppendLine("      '" + grandchild.name + "' scale=" + S(grandchild.localScale));
                }
            }
        }

        text.AppendLine();

        var absolute = Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? ".", Source);
        if (File.Exists(absolute))
            text.AppendLine("source fbx: " + new FileInfo(absolute).Length + " bytes, modified " +
                            File.GetLastWriteTime(absolute).ToString("yyyy-MM-dd HH:mm:ss"));

        var importer = AssetImporter.GetAtPath(Source) as ModelImporter;
        if (importer != null)
            text.AppendLine("importer: useFileScale=" + importer.useFileScale + " globalScale=" + importer.globalScale +
                            " isReadable=" + importer.isReadable + " animationType=" + importer.animationType);

        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Source);
        if (mesh != null)
            text.AppendLine("mesh bounds: size=" + S(mesh.bounds.size) + " centre=" + S(mesh.bounds.center));

        return text.ToString();
    }

    private static string S(Vector3 v) =>
        "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
}
