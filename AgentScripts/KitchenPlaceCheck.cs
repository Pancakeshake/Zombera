// The asset extents are correct and the placed ones are mirrored about the origin, so the discrepancy is
// introduced when the module is instantiated. This measures that step in isolation: instantiate one module
// into a preview scene, set a KNOWN local pose, and read back where its geometry actually landed.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class KitchenPlaceCheck
{
    public static void Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== does InstantiatePrefab respect SetLocalPositionAndRotation? ===");

        string[] names = { "CabinetACorner01", "CabinetA01", "CabinetA04" };

        foreach (var name in names)
        {
            var path = "Assets/02_Shared/Prefabs/Props Library/Kitchen/" + name + ".prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;

            sb.AppendLine();
            sb.AppendLine(name + "  prefab root: pos=" + prefab.transform.localPosition.ToString("F3")
                          + " rot=" + prefab.transform.localEulerAngles.ToString("F1")
                          + " scale=" + prefab.transform.localScale.ToString("F3"));

            var preview = EditorSceneManager.NewPreviewScene();
            var parent = new GameObject("LayoutRoot");
            parent.transform.SetPositionAndRotation(new Vector3(1.45f, 0f, 1.45f), Quaternion.identity);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(parent, preview);

            // Rotation 270 is what MainArm uses; 90 is the mirrored case.
            foreach (var yaw in new[] { 0f, 270f, 90f })
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.transform);
                instance.transform.SetLocalPositionAndRotation(new Vector3(3f, 0f, 0f),
                    Quaternion.Euler(0f, yaw, 0f));

                var world = Combined(instance);
                var localCentre = parent.transform.InverseTransformPoint(world.center);
                var localSize = parent.transform.InverseTransformVector(world.size);
                localSize = new Vector3(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y),
                    Mathf.Abs(localSize.z));

                sb.AppendLine($"  yaw={yaw,5:F0}  localPos={instance.transform.localPosition.ToString("F3")}"
                              + $"  localRot={instance.transform.localEulerAngles.y:F0}"
                              + $"  localScale={instance.transform.localScale.ToString("F3")}");
                sb.AppendLine($"             geometry in LAYOUT frame: x"
                              + $" {localCentre.x - localSize.x * 0.5f,7:F3}.."
                              + $"{localCentre.x + localSize.x * 0.5f,7:F3}"
                              + $"  z {localCentre.z - localSize.z * 0.5f,7:F3}.."
                              + $"{localCentre.z + localSize.z * 0.5f,7:F3}");

                Object.DestroyImmediate(instance);
            }

            EditorSceneManager.ClosePreviewScene(preview);
        }

        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "kitchen-place-check.txt");
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenPlaceCheck] wrote " + outPath);
    }

    private static Bounds Combined(GameObject go)
    {
        var bounds = new Bounds();
        var started = false;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            var b = r.bounds;
            if (b.size == Vector3.zero) continue;
            if (!started) { bounds = b; started = true; }
            else bounds.Encapsulate(b);
        }

        return bounds;
    }
}
