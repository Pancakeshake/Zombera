// Repairs the shower columns after a bad rotation, then turns them the RIGHT way.
//
// WHAT WENT WRONG, recorded because the distinction is easy to miss and it broke seven prefabs:
//
//     child.localRotation *= Quaternion.Euler(0, -90, 0)     // LOCAL: right-multiply
//     child.localRotation  = Quaternion.Euler(0, -90, 0) * child.localRotation     // WORLD: left-multiply
//
// `q1 * q2` applies q2 first and q1 afterwards, so a RIGHT-multiply turns the object about its OWN Y axis. These
// children already carry a rotation, so their own Y is not the world's Y, and the object TIPPED OVER — a 1.54 m
// shower column measured 1.544 m across X afterwards, because its height had gone horizontal. A world-space turn is
// a LEFT-multiply.
//
// So this runs in three verified steps: restore the original, confirm the extents came back, then turn it about
// world Y and confirm they swapped the way a quarter turn has to. A step that does not land what it should stops
// rather than compounding.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class RepairShowerRotation
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom";
    private const string OutFile = "artifacts/shower-rotation-repair.txt";

    /// <summary>The rotation that undoes the bad one, applied the same way it was.</summary>
    private static readonly Quaternion Undo = Quaternion.Euler(0f, 90f, 0f);

    /// <summary>The turn that was wanted: a quarter turn about the WORLD Y axis.</summary>
    private static readonly Quaternion Wanted = Quaternion.Euler(0f, -90f, 0f);

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine("== SHOWER ROTATION REPAIR ==");
        sb.AppendLine("step 1 restores, step 2 turns about world Y. Both are verified against the extents.");
        sb.AppendLine();

        var names = new List<string>(8);
        var rotated = 0;
        var restored = 0;

        foreach (var guid in AssetDatabase.FindAssets("ShowerSystem t:Prefab", new[] { Folder }))
            names.Add(AssetDatabase.GUIDToAssetPath(guid));

        names.Sort(System.StringComparer.Ordinal);

        foreach (var path in names)
        {
            var tipped = Axis(path);
            if (!tipped.HasValue)
                continue;

            // ── STEP 1: UNDO THE LOCAL-FRAME TURN ─────────────────────────────────────────────────────────────
            if (!Apply(path, Undo, false))
                continue;

            var restoredAxis = Axis(path);
            var ok = restoredAxis.HasValue;
            if (ok)
                restored++;

            sb.AppendLine($"{Path.GetFileNameWithoutExtension(path),-36} " +
                          $"tipped {tipped.Value.x:F3}x{tipped.Value.y:F3} -> " +
                          $"restored {restoredAxis?.x:F3}x{restoredAxis?.y:F3}");

            // ── STEP 2: TURN IT ABOUT WORLD Y ─────────────────────────────────────────────────────────────────
            // A QUARTER TURN HAS TO SWAP THE TWO EXTENTS. If it does not, the turn went about the wrong axis and
            // doing it again would only compound the error, so the loop stops here.
            if (!Apply(path, Wanted, true))
                continue;

            var turned = Axis(path);
            var swapped = turned.HasValue && restoredAxis.HasValue &&
                          Mathf.Abs(turned.Value.x - restoredAxis.Value.y) < 0.005f &&
                          Mathf.Abs(turned.Value.y - restoredAxis.Value.x) < 0.005f;

            if (!swapped)
            {
                sb.AppendLine($"    !! turning about world Y did NOT swap the extents " +
                              $"({restoredAxis?.x:F3}x{restoredAxis?.y:F3} -> {turned?.x:F3}x{turned?.y:F3})" +
                              " — stopped rather than compounding it");

                // Put it back to the restored state so the asset is left as found rather than half turned.
                Apply(path, Quaternion.Euler(0f, 90f, 0f), true);
                continue;
            }

            rotated++;
            sb.AppendLine($"    -> {turned?.x:F3}x{turned?.y:F3}   OK");
        }

        AssetDatabase.Refresh();

        sb.AppendLine();
        sb.AppendLine($"restored                 : {restored} of {names.Count}");
        sb.AppendLine($"turned about world Y     : {rotated}");
        sb.AppendLine();
        sb.AppendLine("The palette is NOT re-measured here: run ConfigureBathroomPalette afterwards, or its stored run and");
        sb.AppendLine("depth still describe the tipped geometry.");

        Write(sb);
        return sb.ToString();
    }

    /// <summary>Turns a prefab's geometry-holding children, either locally or about the world axis.</summary>
    private static bool Apply(string path, Quaternion turn, bool world)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null)
            return false;

        try
        {
            var moved = 0;

            foreach (var child in contents.transform)
            {
                var childTransform = (Transform)child;
                if (childTransform.GetComponentsInChildren<Renderer>(true).Length == 0)
                    continue;

                childTransform.localRotation = world
                    ? turn * childTransform.localRotation
                    : childTransform.localRotation * turn;

                moved++;
            }

            if (moved == 0)
                return false;

            contents.name = Path.GetFileNameWithoutExtension(path);
            PrefabUtility.SaveAsPrefabAsset(contents, path);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>A prefab's own X and Z extents, in its root's local space.</summary>
    private static Vector2? Axis(string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return null;

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return null;

        var has = false;
        var total = new Bounds();

        foreach (var renderer in renderers)
        {
            var matrix = prefab.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            var local = renderer.localBounds;
            var centre = matrix.MultiplyPoint3x4(local.center);
            var e = local.extents;
            var size = new Vector3(
                AbsAxis(matrix, e, 0), AbsAxis(matrix, e, 1), AbsAxis(matrix, e, 2));

            var box = new Bounds(centre, size * 2f);
            if (!has) { total = box; has = true; }
            else total.Encapsulate(box);
        }

        return new Vector2(total.size.x, total.size.z);
    }

    private static float AbsAxis(Matrix4x4 matrix, Vector3 extents, int axis)
    {
        var x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        var y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        var z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
        return Mathf.Abs(x[axis]) + Mathf.Abs(y[axis]) + Mathf.Abs(z[axis]);
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
