using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Measures every room of every modular building, to check the wall probe beyond the one room it was
///     written against.
/// </summary>
/// <remarks>
///     <para>
///     EACH BUILDING IS INSTANTIATED INTO A PREVIEW SCENE, which is the point of this script. The probe needs
///     real renderers to read mesh bounds from, and instantiating into the open Prop Studio would both dirty
///     a scene the user has unsaved work in and put a second building in the same space as the staged one.
///     A preview scene has no such coupling and is closed at the end.
///     </para>
///     <para>
///     IT CALLS THE PROBE DIRECTLY rather than through <c>RoomScan</c>, so the numbers are the probe's own and
///     the floor probe's raycasts do not add a per-room warning to the console.
///     </para>
///     <para>
///     WHAT WOULD BE A FAILURE HERE: an inset much larger than a wall's thickness (the probe locked onto
///     something that is not a wall), or a room where fewer than four walls were found at all (it would fall
///     back to the volume's bounds and bury props again). Both are counted and listed.
///     </para>
/// </remarks>
public static class SurveyWallInsets
{
    private const string Folder = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

    /// <summary>Past this an inset is not a wall's thickness, so the probe read something else.</summary>
    private const float SuspiciousInset = 0.2f;

    public static string Run()
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Folder });
        System.Array.Sort(guids, (a, b) => string.CompareOrdinal(
            AssetDatabase.GUIDToAssetPath(a), AssetDatabase.GUIDToAssetPath(b)));

        var sb = new StringBuilder(16384);
        var preview = EditorSceneManager.NewPreviewScene();

        var rooms = 0;
        var insetted = 0;
        var incomplete = 0;
        var suspicious = 0;

        try
        {
            for (var g = 0; g < guids.Length; g++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[g]);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                if (instance == null)
                    continue;

                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                var volumes = instance.GetComponentsInChildren<RoomVolume>(true);
                for (var v = 0; v < volumes.Length; v++)
                {
                    var volume = volumes[v];
                    if (volume == null)
                        continue;

                    var authored = Rect.MinMaxRect(
                        volume.boundsMin.x, volume.boundsMin.z, volume.boundsMax.x, volume.boundsMax.z);
                    if (authored.width <= 0f || authored.height <= 0f)
                        continue;

                    rooms++;
                    var insets = new float[RoomWallProbe.WallCount];
                    var measured = RoomWallProbe.ResolveInterior(
                        instance.transform, authored, volume.boundsMin.y, insets, out var walls);

                    var inset = !Mathf.Approximately(measured.width, authored.width) ||
                                !Mathf.Approximately(measured.height, authored.height);
                    var worst = Mathf.Max(Mathf.Max(insets[0], insets[1]), Mathf.Max(insets[2], insets[3]));

                    if (inset)
                        insetted++;
                    if (walls < RoomWallProbe.WallCount)
                        incomplete++;
                    if (worst > SuspiciousInset)
                        suspicious++;

                    // Rooms with nothing to say are one short line; anything unusual gets the full row.
                    if (inset || walls < RoomWallProbe.WallCount)
                        sb.AppendLine($"{prefab.name,-34} {volume.roomName,-14} " +
                                      $"authored {authored.width,5:F2}x{authored.height,5:F2}  " +
                                      $"insets(-Z {insets[0]:F3}, +X {insets[1]:F3}, " +
                                      $"+Z {insets[2]:F3}, -X {insets[3]:F3})  walls={walls}" +
                                      (worst > SuspiciousInset ? "   <-- INSET TOO LARGE" : string.Empty) +
                                      (walls < RoomWallProbe.WallCount ? "   <-- PARTIAL" : string.Empty));
                }

                Object.DestroyImmediate(instance);
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        var header = $"WALL INSET SURVEY - {guids.Length} prefab(s), {rooms} room(s): " +
                     $"{insetted} with a measured inset, {rooms - insetted} sitting on their bounds, " +
                     $"{incomplete} with fewer than {RoomWallProbe.WallCount} walls found, " +
                     $"{suspicious} with an inset over {SuspiciousInset:F2} m.";

        sb.Insert(0, header + "\n\n");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
