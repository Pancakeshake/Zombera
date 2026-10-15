// Finds every NON-RECTANGULAR room in the library and reports what RoomScan does with it.
//
// RoomScan.FindRooms groups a room's RoomVolumes by name and floor and keeps the LARGEST rectangle,
// discarding the rest. An L of three cells — a 2x2 with one tile missing — decomposes into a 1x2 and a 1x1,
// so the room is dressed as the 1x2 and the third tile is thrown away. The chosen rectangle's edge along the
// seam with that discarded tile is then OPEN FLOOR, but RoomPropPlacer.BuildWallRuns emits it as a wall.
//
// This prints, for each such room: the rectangles the volumes describe, which one is chosen, and which sides
// of the chosen one abut a SIBLING volume of the same room — because a side shared with the same room is not
// a wall, and that is what a coverage signal should be derived from rather than from renderer bounds.
//
// Read-only. Writes artifacts/room-shapes.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class ProbeRoomShapes
{
    private const string Folder = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
    private const int MaxBuildings = 12;

    /// <summary>Wall names in RoomWallProbe's own id order.</summary>
    private static readonly string[] WallNames = { "-Z", "+X", "+Z", "-X" };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Folder });
        System.Array.Sort(guids, (a, b) => string.CompareOrdinal(
            AssetDatabase.GUIDToAssetPath(a), AssetDatabase.GUIDToAssetPath(b)));

        var measured = 0;
        var lRooms = 0;
        var openSides = 0;
        var propsOnOpen = 0;

        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            for (var g = 0; g < guids.Length; g++)
            {
                if (measured >= MaxBuildings)
                    break;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guids[g]));
                if (prefab == null)
                    continue;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                if (instance == null)
                    continue;

                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                measured++;

                var groups = GroupVolumes(instance);
                var lines = new List<string>(8);

                foreach (var group in groups)
                {
                    if (group.Value.Count < 2)
                        continue;

                    lRooms++;
                    var line = Describe(instance.transform, group.Key, group.Value, ref openSides, ref propsOnOpen);
                    if (line != null)
                        lines.Add(line);
                }

                if (lines.Count > 0)
                {
                    sb.AppendLine($"== {prefab.name} ==");
                    foreach (var l in lines)
                        sb.AppendLine(l);
                    sb.AppendLine();
                }

                Object.DestroyImmediate(instance);
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        var header = $"ROOM SHAPES - {measured} building(s): {lRooms} room(s) made of MORE THAN ONE rectangle, " +
                     $"{openSides} side(s) of a chosen rectangle shared with the room's own other tiles, " +
                     $"{propsOnOpen} prop(s) standing on one.\n" +
                     "A side shared with the same room is NOT a wall, and BuildWallRuns emits it as one.\n\n";

        var text = header + sb;
        File.WriteAllText("artifacts/room-shapes.txt", text);
        return text;
    }

    /// <summary>Volumes of one room — same name and floor — which is what FindRooms groups on.</summary>
    private static Dictionary<string, List<RoomVolume>> GroupVolumes(GameObject root)
    {
        var groups = new Dictionary<string, List<RoomVolume>>(16);
        var volumes = root.GetComponentsInChildren<RoomVolume>(true);

        for (var i = 0; i < volumes.Length; i++)
        {
            var v = volumes[i];
            if (v == null || string.IsNullOrEmpty(v.roomName))
                continue;

            var key = $"{v.roomName}#{v.floorIndex}";
            if (!groups.TryGetValue(key, out var list))
                groups[key] = list = new List<RoomVolume>(2);

            list.Add(v);
        }

        return groups;
    }

    /// <summary>One multi-rectangle room: its rectangles, the chosen one, and its open sides.</summary>
    private static string Describe(
        Transform root, string key, List<RoomVolume> volumes, ref int openSides, ref int propsOnOpen)
    {
        var best = volumes[0];
        var bestArea = 0f;
        foreach (var v in volumes)
        {
            var area = (v.boundsMax.x - v.boundsMin.x) * (v.boundsMax.z - v.boundsMin.z);
            if (area <= bestArea)
                continue;

            bestArea = area;
            best = v;
        }

        var chosen = Rect.MinMaxRect(
            best.boundsMin.x, best.boundsMin.z, best.boundsMax.x, best.boundsMax.z);

        var sb = new StringBuilder(1024);
        sb.AppendLine($"  {key}: {volumes.Count} rectangle(s), {volumes.Count * 3} tile(s)-ish");
        foreach (var v in volumes)
        {
            var r = Rect.MinMaxRect(v.boundsMin.x, v.boundsMin.z, v.boundsMax.x, v.boundsMax.z);
            sb.AppendLine($"      {(ReferenceEquals(v, best) ? "CHOSEN" : "dropped")} " +
                          $"x {r.xMin,7:F2}..{r.xMax,7:F2}  z {r.yMin,7:F2}..{r.yMax,7:F2}  " +
                          $"{r.width:F2} x {r.height:F2} m");
        }

        // Which sides of the CHOSEN rectangle touch a sibling volume of the same room: those are open floor.
        var shared = new bool[RoomWallProbe.WallCount];
        foreach (var v in volumes)
        {
            if (ReferenceEquals(v, best))
                continue;

            var r = Rect.MinMaxRect(v.boundsMin.x, v.boundsMin.z, v.boundsMax.x, v.boundsMax.z);
            var touchesX = r.yMax > chosen.yMin + 0.01f && r.yMin < chosen.yMax - 0.01f;
            var touchesZ = r.xMax > chosen.xMin + 0.01f && r.xMin < chosen.xMax - 0.01f;

            if (touchesX && Mathf.Abs(r.xMax - chosen.xMin) < 0.01f) shared[3] = true;
            if (touchesX && Mathf.Abs(r.xMin - chosen.xMax) < 0.01f) shared[1] = true;
            if (touchesZ && Mathf.Abs(r.yMax - chosen.yMin) < 0.01f) shared[0] = true;
            if (touchesZ && Mathf.Abs(r.yMin - chosen.yMax) < 0.01f) shared[2] = true;
        }

        var open = new StringBuilder();
        for (var id = 0; id < RoomWallProbe.WallCount; id++)
        {
            if (!shared[id])
                continue;

            openSides++;
            open.Append(WallNames[id]).Append(' ');
        }

        sb.AppendLine(open.Length > 0
            ? $"      OPEN SIDES (shared with the room's own other tile): {open}  <-- emitted as wall"
            : "      no side is shared with another tile of this room");

        // And what is actually standing there.
        var folder = FindRoomFolder(root, best);
        if (folder != null)
        {
            var props = folder.GetComponentsInChildren<Renderer>(true);
            var onOpen = 0;
            for (var i = 0; i < props.Length; i++)
            {
                var r = props[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                var c = root.InverseTransformPoint(r.bounds.center);
                if (IsOnOpenSide(c, chosen, shared))
                    onOpen++;
            }

            if (onOpen > 0)
            {
                propsOnOpen += onOpen;
                sb.AppendLine($"      {onOpen} renderer(s) of props sitting on an open side");
            }
        }

        return sb.ToString();
    }

    /// <summary>True when a building-local point hugs a side that is shared with the room's own other tile.</summary>
    private static bool IsOnOpenSide(Vector3 c, in Rect chosen, bool[] shared)
    {
        const float Band = 0.9f;
        if (shared[0] && c.z < chosen.yMin + Band) return true;
        if (shared[2] && c.z > chosen.yMax - Band) return true;
        if (shared[3] && c.x < chosen.xMin + Band) return true;
        if (shared[1] && c.x > chosen.xMax - Band) return true;
        return false;
    }

    private static Transform FindRoomFolder(Transform root, RoomVolume volume)
    {
        var layouts = root.Find(RoomObjectHierarchy.RootName);
        var typeFolder = layouts?.Find(volume.roomName);
        if (typeFolder == null)
            return null;

        var name = RoomObjectHierarchy.RoomFolderName(
            volume.roomName, volume.floorIndex,
            (volume.boundsMin + volume.boundsMax) * 0.5f);

        return typeFolder.Find(name);
    }
}
