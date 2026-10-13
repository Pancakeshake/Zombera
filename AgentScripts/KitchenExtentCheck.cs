// Decides the one question blocking the kitchen run: is a module's geometry on the +x side of its origin or
// the -x side? The audit reported CabinetA04 as x 0..0.42 and CabinetA01 as x -0.42..0, but placing either from
// those numbers produces geometry mirrored about the origin, so exactly one of the two is being measured in a
// frame that is not the prefab's own.
//
// This measures both ways and prints them side by side, together with the pivot's position within the bounds,
// which is the fact that cannot be argued with.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class KitchenExtentCheck
{
    public static void Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== authored extents vs placed extents ===");

        string[] names = { "CabinetACorner01", "CabinetA01", "CabinetA02", "CabinetA04", "CabinetA_Sink",
                           "GasStove07", "CabinetA05", "CabinetA06", "CabinetA07", "Refrigerator03" };

        foreach (var name in names)
        {
            var path = "Assets/02_Shared/Prefabs/Props Library/Kitchen/" + name + ".prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                sb.AppendLine($"{name,-20} MISSING");
                continue;
            }

            // 1. The asset's own renderer bounds, which is what the builder measures.
            var min = new Vector3(float.MaxValue, 0f, float.MaxValue);
            var max = new Vector3(float.MinValue, 0f, float.MinValue);
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            var counted = 0;

            foreach (var r in renderers)
            {
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                min = Vector3.Min(min, b.min);
                max = Vector3.Max(max, b.max);
                counted++;
            }

            if (counted == 0) { sb.AppendLine($"{name,-20} no bounds"); continue; }

            // 2. The same prefab INSTANTIATED into a preview scene at the origin with identity rotation, so its
            //    world bounds can be read the way the placed layout reads them. If the two disagree, the asset
            //    measurement is being taken in a frame that is not the prefab's own.
            var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var imin = new Vector3(float.MaxValue, 0f, float.MaxValue);
            var imax = new Vector3(float.MinValue, 0f, float.MinValue);
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                imin = Vector3.Min(imin, b.min);
                imax = Vector3.Max(imax, b.max);
            }

            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview);

            sb.AppendLine($"{name,-20}"
                          + $"  asset: x {min.x,7:F3}..{max.x,7:F3}  z {min.z,7:F3}..{max.z,7:F3}"
                          + $"   y {min.y,7:F3}..{max.y,7:F3}");
            sb.AppendLine($"{' ',20}"
                          + $"  placed: x {imin.x,7:F3}..{imax.x,7:F3}  z {imin.z,7:F3}..{imax.z,7:F3}"
                          + $"   AGREE={(Mathf.Abs(min.x - imin.x) < 0.001f && Mathf.Abs(max.z - imax.z) < 0.001f)}");
            sb.AppendLine($"{' ',20}"
                          + $"  pivot sits at x={-min.x:F3} from the x-min edge,"
                          + $" {-min.z:F3} from the z-min edge");
            sb.AppendLine($"{' ',20}  renderers={counted}");
        }

        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "kitchen-extent-check.txt");
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenExtentCheck] wrote " + outPath);
    }
}
