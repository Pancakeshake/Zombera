using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Prints the transform chain from a building root down to one bathroom fixture, for both the SHIPPED
///     prefab and a freshly generated one.
/// </summary>
/// <remarks>
///     A fixture measured ~10 m outside its room, and the two candidates are a real placement bug or a
///     measurement that is reading the wrong frame. The chain settles it: if the room folder and the stamped
///     layout are at the room's own centre and only the leaves are far away, the props are the problem; if a
///     container is already offset, the measurement's assumption is.
/// </remarks>
public static class ProbeLayoutStamping
{
    private const string Shipped =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x5/" +
        "Residential_1_Bedroom_5x5.prefab";

    private const string Shipped3x5 =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/" +
        "Residential_1_Bedroom_3x5.prefab";

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        var preview = EditorSceneManager.NewPreviewScene();

        try
        {
            sb.AppendLine("=== SHIPPED 5x5 ===");
            Inspect(sb, preview, Shipped);
            sb.AppendLine("=== SHIPPED 3x5 (whose layout a hand check found seated correctly) ===");
            Inspect(sb, preview, Shipped3x5);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Inspect(StringBuilder sb, Scene preview, string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var instance = prefab == null ? null : (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
        if (instance == null)
        {
            sb.AppendLine($"  could not load '{path}'");
            return;
        }

        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        sb.AppendLine($"  instance '{instance.name}' world={instance.transform.position}");

        foreach (var volume in instance.GetComponentsInChildren<RoomVolume>(true))
        {
            if (volume == null || volume.roomName != "Bathroom")
                continue;

            var min = volume.boundsMin;
            var max = volume.boundsMax;
            var centre = (min + max) * 0.5f;

            sb.AppendLine($"  volume bounds {min} .. {max}   centre {centre}");
            sb.AppendLine($"  volume GO '{volume.name}' world={volume.transform.position}");

            var layouts = instance.transform.Find(RoomObjectHierarchy.RootName);
            sb.AppendLine($"  {RoomObjectHierarchy.RootName}: " +
                          $"{(layouts == null ? "MISSING" : $"world={layouts.position}")}");

            var typeFolder = layouts?.Find(volume.roomName);
            sb.AppendLine($"  {volume.roomName} folder: " +
                          $"{(typeFolder == null ? "MISSING" : $"world={typeFolder.position}")}");

            var roomName = RoomObjectHierarchy.RoomFolderName(volume.roomName, volume.floorIndex, centre);
            var room = typeFolder?.Find(roomName);
            sb.AppendLine($"  room folder '{roomName}': " +
                          $"{(room == null ? "MISSING" : $"world={room.position} local={room.localPosition}")}");

            if (room == null)
                continue;

            foreach (Transform child in room)
                sb.AppendLine($"    child '{child.name}' world={child.position} " +
                              $"local={child.localPosition} rot={child.eulerAngles.y:F1}");

            // The first non-container descendant, so the chain down to an actual fixture is visible.
            var renderers = room.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length && i < 3; i++)
            {
                var t = renderers[i].transform;
                sb.AppendLine($"    mesh '{t.name}' world={t.position} local={t.localPosition} " +
                              $"parent='{(t.parent == null ? "-" : t.parent.name)}'");
            }
        }

        Object.DestroyImmediate(instance);
    }
}
