// Compares the two ways a room's rectangles can be grouped, on the same buildings RoomScan scans.
//
// RoomScan.FindRooms keys on "{roomName}#{floorIndex}". The generator puts every rectangle of ONE room on
// ONE label GameObject (PlaceRoomVolume adds a RoomVolume per rectangle to the same label), so the identity
// it should key on is that GameObject — name+floor also merges DIFFERENT rooms of the same type, which is
// what a building with twelve hallways shows.
//
// Read-only. Writes artifacts/room-grouping.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class ProbeRoomGrouping
{
    private const string Folder = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
    private const int MaxBuildings = 1;

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Folder });
        System.Array.Sort(guids, (a, b) => string.CompareOrdinal(
            AssetDatabase.GUIDToAssetPath(a), AssetDatabase.GUIDToAssetPath(b)));

        var measured = 0;
        var byNameRooms = 0;
        var byLabelRooms = 0;
        var mergedRooms = 0;
        var multiRect = 0;
        var droppedRects = 0;
        var candidates = 0;
        var folderNames = new HashSet<string>();

        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            for (var g = 0; g < guids.Length && measured < MaxBuildings; g++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guids[g]));
                if (prefab == null)
                    continue;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                if (instance == null)
                    continue;

                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                measured++;

                var volumes = instance.GetComponentsInChildren<RoomVolume>(true);
                var byName = new Dictionary<string, List<RoomVolume>>(16);
                var byLabel = new Dictionary<GameObject, List<RoomVolume>>(16);

                foreach (var v in volumes)
                {
                    if (v == null || string.IsNullOrEmpty(v.roomName))
                        continue;

                    var nameKey = $"{v.roomName}#{v.floorIndex}";
                    if (!byName.TryGetValue(nameKey, out var nl))
                        byName[nameKey] = nl = new List<RoomVolume>(2);
                    nl.Add(v);

                    if (!byLabel.TryGetValue(v.gameObject, out var ll))
                        byLabel[v.gameObject] = ll = new List<RoomVolume>(2);
                    ll.Add(v);
                }

                byNameRooms += byName.Count;
                byLabelRooms += byLabel.Count;

                // AND WHAT FindRooms ACTUALLY RETURNS NOW. The old key produced byName.Count; the room's own
                // GameObject should produce byLabel.Count.
                // Would two DIFFERENT rooms be filed under one folder? RoomFolderName keys on X alone.
                foreach (var pair in byLabel)
                {
                    RoomVolume biggest = null;
                    var biggestArea = 0f;
                    foreach (var v in pair.Value)
                    {
                        var a = (v.boundsMax.x - v.boundsMin.x) * (v.boundsMax.z - v.boundsMin.z);
                        if (a <= biggestArea) continue;
                        biggestArea = a;
                        biggest = v;
                    }

                    if (biggest != null)
                        folderNames.Add(RoomObjectHierarchy.RoomFolderName(
                            biggest.roomName, biggest.floorIndex,
                            (biggest.boundsMin + biggest.boundsMax) * 0.5f));
                }

                var found = RoomScan.FindRooms(instance, 3f);
                candidates += found.Count;

                // A name key holding volumes from more than one GameObject is several rooms merged into one.
                var merged = 0;
                foreach (var pair in byName)
                {
                    var owners = new HashSet<GameObject>();
                    foreach (var v in pair.Value)
                        owners.Add(v.gameObject);

                    if (owners.Count <= 1)
                        continue;

                    merged++;
                    sb.Append($"  {prefab.name}: key '{pair.Key}' covers {owners.Count} DIFFERENT room(s) " +
                              $"({pair.Value.Count} rectangle(s)) - only the largest is dressed\n");
                }

                mergedRooms += merged;

                // And how many rooms are genuinely non-rectangular, whose extra rectangles get dropped.
                foreach (var pair in byLabel)
                {
                    if (pair.Value.Count <= 1)
                        continue;

                    multiRect++;
                    droppedRects += pair.Value.Count - 1;
                }

                Object.DestroyImmediate(instance);
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        var header = $"ROOM GROUPING - {measured} building(s)\n" +
                     $"  grouped by name#floor (what FindRooms does now): {byNameRooms} room(s)\n" +
                     $"  grouped by label GameObject (one per room):       {byLabelRooms} room(s)\n" +
                     $"  name keys that MERGE separate rooms:              {mergedRooms}\n" +
                     $"  RoomScan.FindRooms NOW returns:                    {candidates} candidate(s)`n" +
                     $"  distinct room FOLDER names for those rooms:        {folderNames.Count} " +
                     $"  rooms made of more than one rectangle:            {multiRect} " +
                     $"(dropping {droppedRects} rectangle(s) that belong to a room)\n\n";

        var text = header + sb;
        File.WriteAllText("artifacts/room-grouping.txt", text);
        return header;
    }
}




