// Builds a synthetic THREE-TILE L — a 2x2 with one tile missing — and reports what the placer is offered.
//
// Layout, one cell = 3 m, cells on the generator's own convention (cell centre at ix*3 - 1.5):
//
//     (0,1) | (1,1) missing        A = the 1x2 arm, cells (0,0)+(0,1)   <- largest, CHOSEN
//     (0,0) | (1,0)                B = the 1x1 arm, cell  (1,0)         <- the other arm
//
// A and B are RoomVolumes on ONE GameObject, which is how the generator writes a non-rectangular room.
// The seam between them is interior to the room and carries NO wall, so the chosen arm's +X side is wall for
// its second half only:
//
//     A.x[-1.5..1.5]  z[-1.5..4.5]   A's +X side runs z 0.0..6.0 in room-local terms
//     B.x[ 1.5..4.5]  z[-1.5..1.5]   B abuts it over z 0.0..3.0
//     => +X is solid over 3.0..6.0, and OPEN over 0.0..3.0
//
// A CONTROL RECTANGLE IS RUN TOO — a plain 1x2 with a single volume — which must come back with every side
// solid, because the fix must not touch the ordinary case.
//
// Writes artifacts/room-l-shape.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class ProbeRoomLShape
{
    private const float Cell = 3f;
    private static readonly string[] WallNames = { "-Z", "+X", "+Z", "-X" };

    public static string Run()
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset");

        if (palette == null)
            return "the Kitchen palette did not load";

        var sb = new StringBuilder(4096);
        var preview = EditorSceneManager.NewPreviewScene();

        try
        {
            // ── the three-tile L ──────────────────────────────────────────────────────────────────────────
            var l = new GameObject("Kitchen_L0");
            AddVolume(l, Rect.MinMaxRect(-1.5f, -1.5f, 1.5f, 4.5f));    // A: 1x2, the larger arm
            AddVolume(l, Rect.MinMaxRect(1.5f, -1.5f, 4.5f, 1.5f));     // B: 1x1, the arm left out

            Describe(sb, "THREE-TILE L (2x2 minus one tile)", l, palette, true);

            // ── the control: an ordinary rectangle ────────────────────────────────────────────────────────
            var plain = new GameObject("Kitchen_L0_Control");
            AddVolume(plain, Rect.MinMaxRect(-1.5f, -1.5f, 1.5f, 4.5f));

            Describe(sb, "CONTROL: a plain 1x2 rectangle", plain, palette, false);

            Object.DestroyImmediate(l);
            Object.DestroyImmediate(plain);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        var text = sb.ToString();
        File.WriteAllText("artifacts/room-l-shape.txt", text);
        return text;
    }

    private static void Describe(
        StringBuilder sb, string label, GameObject root, RoomPropPalette palette, bool expectOpen)
    {
        var rooms = RoomScan.FindRooms(root, Cell);
        sb.AppendLine($"=== {label} ===");
        sb.AppendLine($"  RoomScan.FindRooms -> {rooms.Count} candidate(s) " +
                      "(1 means the two arms were grouped as ONE room)");

        if (rooms.Count == 0)
        {
            sb.AppendLine("  !!! no candidate — the arms were not grouped");
            sb.AppendLine();
            return;
        }

        var room = rooms[0];
        sb.AppendLine($"  chosen interior {room.Interior.width:F2} x {room.Interior.height:F2} m " +
                      $"at x {room.Interior.xMin:F2} z {room.Interior.yMin:F2}");

        var request = RoomPropPlacementTool.BuildRequestForDiagnostics(room, palette, false, 0);
        sb.AppendLine($"  request.WallSolid {(request.WallSolid == null ? "null (every side solid)" : "set")}");

        if (request.WallSolid != null)
        {
            for (var id = 0; id < request.WallSolid.Length; id++)
                sb.AppendLine($"      wall {WallNames[id],-3} solid {request.WallSolid[id].x:F2}.." +
                              $"{request.WallSolid[id].y:F2}");
        }

        var runs = RoomPropPlacer.BuildWallRuns(request);
        var verdict = "unchanged (all sides full length)";
        for (var i = 0; i < runs.Count; i++)
        {
            var nominal = runs[i].Id == 0 || runs[i].Id == 2 ? room.Interior.width : room.Interior.height;
            sb.AppendLine($"      run {WallNames[runs[i].Id],-3} {runs[i].Length:F2} m of {nominal:F2} m" +
                          (runs[i].Length < nominal - 0.001f ? "   <-- CLIPPED" : string.Empty));

            if (runs[i].Length < nominal - 0.001f)
                verdict = "clipped";
        }

        sb.AppendLine($"  -> {verdict}");

        if (expectOpen)
        {
            // The whole point: the +X run must be 3.00 m, not 6.00.
            var plusX = runs[1];
            sb.AppendLine(plusX.Length is > 2.9f and < 3.1f
                ? $"  PASS: the +X side is {plusX.Length:F2} m, so the 3.00 m seam with the other arm is not " +
                  "offered as wall"
                : $"  FAIL: the +X side is {plusX.Length:F2} m, expected 3.00 m — the seam is still wall");
            sb.AppendLine(room.WallSolid == null
                ? "  FAIL: WallSolid is null, so no seam was detected at all"
                : "  WallSolid was derived from the room's own two rectangles");
        }
        else
        {
            sb.AppendLine(room.WallSolid == null
                ? "  PASS: a rectangular room is untouched — no seam, every side solid"
                : "  FAIL: a rectangular room grew a seam it cannot have");
        }

        sb.AppendLine();
    }

    /// <summary>
    ///     One RoomVolume for one rectangle, on the room's own GameObject — the layout PlaceRoomLabel writes.
    /// </summary>
    private static void AddVolume(GameObject room, Rect xz)
    {
        var v = room.AddComponent<RoomVolume>();
        v.roomName = "Kitchen";
        v.floorIndex = 0;
        v.boundsMin = new Vector3(xz.xMin, 0f, xz.yMin);
        v.boundsMax = new Vector3(xz.xMax, 0f, xz.yMax);
    }
}
