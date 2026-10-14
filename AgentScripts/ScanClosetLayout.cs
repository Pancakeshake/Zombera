// Reads the CLOSET GRID out of the open Prop Studio scene and measures every closet, with attention to where each
// prefab's PIVOT sits inside its own box.
//
// THE PIVOT IS THE POINT OF THIS SCAN. A prop is placed by its pivot, so two closets with the same box but
// different pivots land in different places for the same "position" — and nothing in a bounds measurement shows it.
// Closet11 and Closet13 are suspected of exactly that, so every prefab reports where its origin sits relative to
// its own measured box, and the outliers name themselves.
//
// The scene is read from the ALREADY-OPEN scene list rather than opened, so nothing is saved or discarded.
//
// Writes artifacts/closet-inventory.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ScanClosetLayout
{
    private const string StudioScene = "Assets/00_Scenes/03_Tooling Scenes/Prop Studio.unity";
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bedroom";
    private const string OutFile = "artifacts/closet-inventory.txt";

    /// <summary>
    ///     The kinds the closets were renamed into. Searching for these rather than the old `Closet` prefix is what
    ///     makes this a verification: if the rename had produced anything unexpected, nothing would be found.
    /// </summary>
    private static readonly string[] Kinds = { "Wardrobe_", "Cupboard_", "Shelf_" };

    private static bool IsCloset(string name)
    {
        foreach (var kind in Kinds)
            if (name.StartsWith(kind, System.StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    private const float RowTolerance = 0.30f;

    public static string Run()
    {
        var sb = new StringBuilder(32768);
        var scene = default(Scene);
        for (var i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).path == StudioScene)
                scene = SceneManager.GetSceneAt(i);

        if (!scene.IsValid())
        {
            sb.AppendLine("!! the studio scene is not open");
            Write(sb);
            return sb.ToString();
        }

        // ── THE GRID ──────────────────────────────────────────────────────────────────────────────────────
        var instances = new List<(string Name, string Source, Vector3 Pos)>(64);
        foreach (var root in scene.GetRootGameObjects())
            Collect(root.transform, instances);

        sb.AppendLine($"== CLOSET GRID, from the open Prop Studio scene ==");
        sb.AppendLine($"instances found: {instances.Count}");
        sb.AppendLine();

        // Top to bottom is DESCENDING Z: the studio's rows run away from the viewer and the far row is laid first.
        instances.Sort((a, b) =>
        {
            if (Mathf.Abs(b.Pos.z - a.Pos.z) > RowTolerance)
                return b.Pos.z.CompareTo(a.Pos.z);

            return a.Pos.x.CompareTo(b.Pos.x);
        });

        var index = 0;
        foreach (var instance in instances)
        {
            index++;
            sb.AppendLine($"  [{index,2}] x {instance.Pos.x,7:F2}  z {instance.Pos.z,7:F2}  " +
                          $"{instance.Name,-22} <- {System.IO.Path.GetFileName(instance.Source)}");
        }

        // ── THE MEASUREMENTS, with the pivot's place in the box ───────────────────────────────────────────
        sb.AppendLine();
        sb.AppendLine("== MEASUREMENTS (prefab asset, at identity) ==");
        sb.AppendLine("  prefab                      W x D x H              pivot at min corner        pivot in box");
        sb.AppendLine();

        var rows = new List<(string Name, Bounds Box, Vector3 Pivot)>(64);
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var file = Path.GetFileNameWithoutExtension(path);
            if (!IsCloset(file))
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            rows.Add((file, Bounds(prefab), prefab.transform.position));
        }

        rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        foreach (var row in rows)
        {
            var fromMin = row.Pivot - row.Box.min;
            sb.AppendLine($"  {row.Name,-26} " +
                          $"{row.Box.size.x,5:F3} x {row.Box.size.z,5:F3} x {row.Box.size.y,5:F3}   " +
                          $"({fromMin.x,6:F3},{fromMin.y,6:F3},{fromMin.z,6:F3})   " +
                          $"inBox=({InBox(row.Pivot.x, row.Box.min.x, row.Box.max.x)}," +
                          $"{InBox(row.Pivot.y, row.Box.min.y, row.Box.max.y)}," +
                          $"{InBox(row.Pivot.z, row.Box.min.z, row.Box.max.z)})");
        }

        // ── THE OUTLIERS ──────────────────────────────────────────────────────────────────────────────────
        sb.AppendLine();
        sb.AppendLine("== PIVOT OUTLIERS ==");

        // A pivot far outside its own box is the fault worth naming: the prop then lands nowhere near where a
        // position says, and every other closet puts its origin on or near a face.
        var outliers = 0;
        foreach (var row in rows)
        {
            var outsideX = row.Pivot.x < row.Box.min.x - 0.001f || row.Pivot.x > row.Box.max.x + 0.001f;
            var outsideZ = row.Pivot.z < row.Box.min.z - 0.001f || row.Pivot.z > row.Box.max.z + 0.001f;
            var outsideY = row.Pivot.y < row.Box.min.y - 0.001f || row.Pivot.y > row.Box.max.y + 0.001f;

            if (!outsideX && !outsideZ && !outsideY)
                continue;

            outliers++;
            var fromMin = row.Pivot - row.Box.min;
            sb.AppendLine($"  {row.Name,-26} pivot sits OUTSIDE its box by " +
                          $"({(outsideX ? $"{Mathf.Max(row.Box.min.x - row.Pivot.x, row.Pivot.x - row.Box.max.x):F3}" : "0")}," +
                          $"{(outsideY ? $"{Mathf.Max(row.Box.min.y - row.Pivot.y, row.Pivot.y - row.Box.max.y):F3}" : "0")}," +
                          $"{(outsideZ ? $"{Mathf.Max(row.Box.min.z - row.Pivot.z, row.Pivot.z - row.Box.max.z):F3}" : "0")}) " +
                          $"on an axis — offset from min = ({fromMin.x:F3},{fromMin.y:F3},{fromMin.z:F3})");
        }

        if (outliers == 0)
            sb.AppendLine("  none — every closet's origin lies inside its own box");

        Write(sb);
        return sb.ToString();
    }

    private static string InBox(float value, float min, float max) =>
        value < min - 0.001f ? "before" : value > max + 0.001f ? "AFTER" : "inside";

    private static void Collect(Transform t, List<(string Name, string Source, Vector3 Pos)> into)
    {
        if (PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
            var path = source == null ? null : AssetDatabase.GetAssetPath(source);
            if (path != null && IsCloset(Path.GetFileName(path)))
                into.Add((t.name, path, t.position));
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
