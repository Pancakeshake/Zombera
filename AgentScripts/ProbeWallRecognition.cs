// Does the placer seat furniture against walls that were never built?
//
// For every room of the newest generated building this prints, per wall, how many of the probe's three
// sample points found wall-like geometry — and then, for every prop, which wall plane its back is standing
// on. A prop backed on a wall whose sample count is ZERO is standing against nothing.
//
// The probe's fallback is what makes this possible: a wall it cannot measure keeps the room's AUTHORED bound,
// and RoomPropPlacer.BuildWallRuns emits all four walls unconditionally — so an open boundary, which carries
// no wall-like geometry at all, is indistinguishable from plaster to everything downstream.
//
// Read-only. Writes artifacts/wall-recognition.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Editor;

public static class ProbeWallRecognition
{
    private const string Folder =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

    /// <summary>How close a prop's back must be to a wall plane to count as standing on it.</summary>
    private const float BackedTolerance = 0.15f;

    /// <summary>
    ///     How many buildings to measure before stopping.
    /// </summary>
    /// <remarks>
    ///     A BUDGET, NOT A CONVENIENCE. Each building is instantiated and scanned, and the scan walks the whole
    ///     transform hierarchy once per room to find its openings — so this is bounded here rather than left to
    ///     run for however long the library happens to be. Truncation is reported, never silent.
    /// </remarks>
    private const int MaxBuildings = 14;

    /// <summary>Wall names in RoomWallProbe's own id order.</summary>
    private static readonly string[] WallNames = { "-Z", "+X", "+Z", "-X" };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Folder });
        System.Array.Sort(guids, (a, b) => string.CompareOrdinal(
            AssetDatabase.GUIDToAssetPath(a), AssetDatabase.GUIDToAssetPath(b)));

        var rooms = 0;
        var absentWalls = 0;
        var propsOnAbsent = 0;
        var measured = 0;

        // How many walls landed in each coverage quartile, so a wall covered for only PART of its run stays
        // visible instead of being averaged away into "measured".
        var histogram = new int[5];

        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            for (var g = 0; g < guids.Length; g++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guids[g]));
                if (prefab == null)
                    continue;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                if (instance == null)
                    continue;

                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                var candidates = RoomScan.FindRooms(instance, RoomPropPlacementTool.DefaultCellSize);
                var roomLines = new List<string>(8);
                var roomAbsent = 0;
                var roomPropsOnAbsent = 0;

                for (var c = 0; c < candidates.Count; c++)
                {
                    var room = candidates[c];
                    var line = Describe(instance.transform, room, ref roomAbsent, ref roomPropsOnAbsent,
                        histogram);
                    if (line != null)
                        roomLines.Add(line);
                }

                if (roomLines.Count == 0)
                {
                    Object.DestroyImmediate(instance);
                    continue;
                }

                measured++;
                if (measured > MaxBuildings)
                {
                    Object.DestroyImmediate(instance);
                    break;
                }

                rooms += roomLines.Count;
                absentWalls += roomAbsent;
                propsOnAbsent += roomPropsOnAbsent;

                foreach (var l in roomLines)
                    sb.AppendLine(l);
                sb.AppendLine();

                Object.DestroyImmediate(instance);
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        var header = $"WALL RECOGNITION - {measured} building(s), {rooms} room(s): " +
                     $"{absentWalls} wall(s) with NO wall-like geometry, " +
                     $"{propsOnAbsent} prop(s) seated against one.\n" +
                     $"Coverage: 0% = {histogram[0]}, 1-25% = {histogram[1]}, 26-50% = {histogram[2]}, " +
                     $"51-75% = {histogram[3]}, 76-100% = {histogram[4]}.\n" +
                     "Coverage below 50% is NOT measured, so the authored bound is kept and the placer\n" +
                     "treats the WHOLE run as solid — including the tiles that carry no wall.\n" +
                     (measured > MaxBuildings
                         ? $"TRUNCATED at the {MaxBuildings}-building budget; more of the library was not read.\n"
                         : string.Empty) +
                     "\n";

        var text = header + sb;
        File.WriteAllText("artifacts/wall-recognition.txt", text);
        return text;
    }

    /// <summary>One room's walls and the props standing on them, or null when it holds nothing.</summary>
    private static string Describe(
        Transform root, RoomScan.RoomCandidate room, ref int absentWalls, ref int propsOnAbsent,
        int[] histogram)
    {
        var insets = new float[RoomWallProbe.WallCount];
        var readings = new RoomWallProbe.WallReading[RoomWallProbe.WallCount];

        // Read again rather than trusting the scan's own call, so the per-wall sample counts come back too.
        RoomWallProbe.ResolveInterior(root, Authored(root, room), room.FloorY, insets, out _, readings);

        var folder = FindRoomFolder(root, room);
        var props = new List<Bounds>(16);
        if (folder != null)
            CollectBounds(folder, props);

        var sb = new StringBuilder(1024);
        sb.AppendLine($"  {room.RoomName,-12} {room.Interior.width:F1} x {room.Interior.height:F1} m   " +
                      $"({room.CellsX}x{room.CellsZ} cells)   props {props.Count}");

        var absent = 0;
        for (var id = 0; id < RoomWallProbe.WallCount; id++)
        {
            var r = readings[id];
            if (r.Absent)
                absent++;

            var bucket = Mathf.Clamp(Mathf.RoundToInt(r.Coverage * 4f), 0, 4);
            histogram[bucket]++;

            sb.AppendLine($"      wall {WallNames[id],-3} coverage {r.Coverage * 100f,5:F1}%  " +
                          $"solid {r.SolidFrom,7:F3}..{r.SolidTo,7:F3} ({r.SolidLength:F2} m)  " +
                          $"{(r.Measured ? $"inset {r.Inset:F4}" : "NOT MEASURED - bound kept")}" +
                          (r.Absent ? "   <-- NO WALL GEOMETRY HERE" : string.Empty) +
                          (!r.Measured && !r.Absent ? "   <-- SHORT: bound kept" : string.Empty));
        }

        absentWalls += absent;

        // WHAT THE PLACER WILL ACTUALLY GET. room.WallSolid comes from RoomScan, so this also proves the
        // candidate -> request plumbing, not just the run builder on its own.
        var used = RoomPropPlacer.BuildWallRuns(room.Interior, room.WallSolid);
        var runs = new StringBuilder(128);
        var dropped = 0;
        var shortened = 0;
        for (var i = 0; i < used.Count; i++)
        {
            var nominal = used[i].Id == 0 || used[i].Id == 2
                ? room.Interior.width
                : room.Interior.height;

            if (used[i].Length <= 1e-4f)
                dropped++;
            else if (used[i].Length < nominal - 1e-3f)
                shortened++;

            runs.Append($"{WallNames[used[i].Id]}={used[i].Length:F2}/{nominal:F2}m ");
        }

        sb.AppendLine($"      placer runs: {runs}" +
                      (dropped > 0 ? $"  <-- {dropped} wall(s) DROPPED" : string.Empty) +
                      (shortened > 0 ? $"  <-- {shortened} SHORTENED" : string.Empty));

        // Which wall each prop's back actually sits on, in the placer's own room-local frame.
        var onAbsent = 0;
        for (var p = 0; p < props.Count; p++)
        {
            var id = WallBacking(room, props[p], root);
            if (id < 0 || !readings[id].Absent)
                continue;

            onAbsent++;
            propsOnAbsent++;
            sb.AppendLine($"      !! prop at room-local " +
                          $"{Local(room, root, props[p].center).x:F2}, " +
                          $"{Local(room, root, props[p].center).z:F2} is backed on wall {WallNames[id]}, " +
                          $"which has NO geometry");
        }

        return props.Count == 0 && absent == 0 ? null : sb.ToString();
    }

    /// <summary>
    ///     The authored rectangle, recovered from the measured one.
    /// </summary>
    /// <remarks>
    ///     <c>RoomScan</c> replaces the rect with the measured one and keeps no copy, so the authored bounds
    ///     are read back off the volume — which is what the probe was actually given.
    /// </remarks>
    private static Rect Authored(Transform root, RoomScan.RoomCandidate room)
    {
        var volume = room.Volume;
        if (volume == null)
            return room.Interior;

        return Rect.MinMaxRect(
            volume.boundsMin.x, volume.boundsMin.z, volume.boundsMax.x, volume.boundsMax.z);
    }

    /// <summary>Which wall plane a prop's back is standing on, or -1 when it touches none.</summary>
    private static int WallBacking(RoomScan.RoomCandidate room, in Bounds world, Transform root)
    {
        var min = Local(room, root, new Vector3(world.min.x, 0f, world.min.z));
        var max = Local(room, root, new Vector3(world.max.x, 0f, world.max.z));

        var best = -1;
        var bestGap = BackedTolerance;

        // Wall planes in room-local space: -Z at 0, +X at width, +Z at height, -X at 0.
        Consider(0, min.z, ref best, ref bestGap);
        Consider(1, room.Interior.width - max.x, ref best, ref bestGap);
        Consider(2, room.Interior.height - max.z, ref best, ref bestGap);
        Consider(3, min.x, ref best, ref bestGap);
        return best;
    }

    private static void Consider(int id, float gap, ref int best, ref float bestGap)
    {
        if (gap < 0f || gap >= bestGap)
            return;

        bestGap = gap;
        best = id;
    }

    /// <summary>A world point in the placer's room-local frame, whose origin is the interior's low corner.</summary>
    private static Vector3 Local(RoomScan.RoomCandidate room, Transform root, Vector3 world)
    {
        var building = root.InverseTransformPoint(world);
        return new Vector3(
            building.x - room.Interior.xMin,
            building.y - room.FloorY,
            building.z - room.Interior.yMin);
    }

    private static void CollectBounds(Transform folder, List<Bounds> into)
    {
        var renderers = folder.GetComponentsInChildren<Renderer>(true);
        for (var i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            into.Add(r.bounds);
        }
    }

    private static Transform FindRoomFolder(Transform root, RoomScan.RoomCandidate room)
    {
        var layouts = root.Find(RoomObjectHierarchy.RootName);
        var typeFolder = layouts?.Find(room.RoomName);
        if (typeFolder == null)
            return null;

        var name = RoomObjectHierarchy.RoomFolderName(
            room.RoomName,
            room.Volume == null ? 0 : room.Volume.floorIndex,
            room.Volume == null
                ? Vector3.zero
                : (room.Volume.boundsMin + room.Volume.boundsMax) * 0.5f);

        return typeFolder.Find(name);
    }
}
