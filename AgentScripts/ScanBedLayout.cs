// Reads the BED GRID out of the Prop Studio scene and measures every bed prefab in the Bedroom folder.
//
// The scene is read from the ALREADY-OPEN scene list rather than opened: the user is looking at it, it has unsaved
// layout work in it, and `OpenScene` would either prompt to save or discard. Nothing here changes it.
//
// Order is "top to bottom, left to right" as laid out in the studio, which is recovered from the instance
// positions rather than assumed: rows are clustered on Z, and within a row the instances are sorted on X.
//
// Writes artifacts/bed-inventory.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ScanBedLayout
{
    private const string StudioScene = "Assets/00_Scenes/03_Tooling Scenes/Prop Studio.unity";
    private const string BedroomFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/bed-inventory.txt";

    /// <summary>Two instances are in the same row when their Z is within this, in metres.</summary>
    private const float RowTolerance = 0.30f;

    public static string Run()
    {
        var sb = new StringBuilder(32768);
        var scene = FindOpenScene();
        if (!scene.IsValid())
        {
            sb.AppendLine($"!! '{StudioScene}' is not among the {SceneManager.sceneCount} open scene(s):");
            for (var i = 0; i < SceneManager.sceneCount; i++)
                sb.AppendLine($"     [{i}] '{SceneManager.GetSceneAt(i).path}'");

            Write(sb);
            return sb.ToString();
        }

        sb.AppendLine("== BED GRID, from the open Prop Studio scene ==");

        // Every prefab instance in the scene whose source lives in the Bedroom folder, with its world position.
        var instances = new List<(string Name, string Source, Vector3 Pos, GameObject Go)>(256);
        foreach (var root in scene.GetRootGameObjects())
            Collect(root.transform, instances);

        sb.AppendLine($"bed prefab instances found: {instances.Count}");
        if (instances.Count == 0)
        {
            Write(sb);
            return sb.ToString();
        }

        // ── THE GRID: rows on Z, order within a row on X ──────────────────────────────────────────────────
        // "Top to bottom" is DESCENDING Z, because the studio's rows run away from the viewer and the far row is
        // the first one laid out.
        instances.Sort((a, b) =>
        {
            var byRow = b.Pos.z.CompareTo(a.Pos.z);
            if (Mathf.Abs(b.Pos.z - a.Pos.z) > RowTolerance)
                return byRow;

            return a.Pos.x.CompareTo(b.Pos.x);
        });

        var rows = new List<List<(string Name, string Source, Vector3 Pos, GameObject Go)>>(16);
        foreach (var instance in instances)
        {
            if (rows.Count == 0 ||
                Mathf.Abs(rows[rows.Count - 1][0].Pos.z - instance.Pos.z) > RowTolerance)
                rows.Add(new List<(string, string, Vector3, GameObject)>(16));

            rows[rows.Count - 1].Add(instance);
        }

        sb.AppendLine($"rows: {rows.Count}");
        sb.AppendLine();

        var index = 0;
        foreach (var row in rows)
        {
            sb.AppendLine($"── ROW at z ≈ {row[0].Pos.z:F2} ({row.Count} instance(s)) ──");
            foreach (var instance in row)
            {
                index++;
                sb.AppendLine($"  [{index,2}] x {instance.Pos.x,7:F2}  {instance.Name,-24} " +
                              $"<- {System.IO.Path.GetFileName(instance.Source)}");
            }

            sb.AppendLine();
        }

        // ── THE MEASUREMENTS, from the prefab ASSETS rather than the instances ────────────────────────────
        sb.AppendLine("== MEASUREMENTS (prefab asset, at identity) ==");
        sb.AppendLine("  name                            W x D x H            pivot (x,z)        min.y");
        sb.AppendLine();

        var seen = new HashSet<string>();
        foreach (var instance in instances)
        {
            if (!seen.Add(instance.Source))
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(instance.Source);
            if (prefab == null)
                continue;

            var box = Bounds(prefab);
            var p = prefab.transform.position;
            sb.AppendLine($"  {System.IO.Path.GetFileNameWithoutExtension(instance.Source),-30} " +
                          $"{box.size.x,5:F3} x {box.size.z,5:F3} x {box.size.y,5:F3}   " +
                          $"({p.x,6:F3},{p.z,6:F3})   {box.min.y,6:F3}");
        }

        // ── EVERY BEDROOM PREFAB, whether or not it is in the scene ───────────────────────────────────────
        sb.AppendLine();
        sb.AppendLine("== EVERY PREFAB IN THE FOLDER ==");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { BedroomFolder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var box = Bounds(prefab);
            sb.AppendLine($"  {System.IO.Path.GetFileNameWithoutExtension(path),-30} " +
                          $"{box.size.x,5:F3} x {box.size.z,5:F3} x {box.size.y,5:F3}  " +
                          $"{(seen.Contains(path) ? "IN STUDIO" : "not in studio")}");
        }

        Write(sb);
        return sb.ToString();
    }

    private static Scene FindOpenScene()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.path == StudioScene)
                return scene;
        }

        return default;
    }

    /// <summary>Every PLACED bed, one entry per prefab instance root, with its world position.</summary>
    /// <remarks>
    ///     OUTERMOST PREFAB INSTANCE ROOTS ONLY. A bed prefab is a small hierarchy — a root, a frame, a mattress, a
    ///     blanket — and every one of those is itself a nested prefab instance, so walking transforms records four
    ///     entries per placed bed and the grid comes out with 235 rows of noise instead of 50 beds.
    /// </remarks>
    private static void Collect(Transform t,
        List<(string Name, string Source, Vector3 Pos, GameObject Go)> into)
    {
        if (PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
            var path = source == null ? null : AssetDatabase.GetAssetPath(source);
            if (path != null && path.StartsWith(BedroomFolder, System.StringComparison.Ordinal))
                into.Add((t.name, path, t.position, t.gameObject));
        }

        for (var i = 0; i < t.childCount; i++)
            Collect(t.GetChild(i), into);
    }

    private static Bounds Bounds(GameObject prefab)
    {
        var box = new Bounds();
        var any = false;
        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = renderer.bounds; any = true; }
            else box.Encapsulate(renderer.bounds);
        }

        return box;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
