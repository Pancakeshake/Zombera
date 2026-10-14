using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Editor;

public static class ShapeProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("== SHAPE FEASIBILITY PROBE ==");
        sb.AppendLine("cornerSpan 0.7805  minArm 0.55  doorBand 0.7  cabinet pitch ~0.4107");
        sb.AppendLine();

        sb.AppendLine("── SQUARES, NO DOORS ──");
        float[] sizes = { 1.6f, 2.2f, 2.9f, 3.6f, 5.0f, 6.0f, 8.0f };
        foreach (var s in sizes)
            sb.Append(Row($"{s:F1} x {s:F1}", s, s, null));

        sb.AppendLine();
        sb.AppendLine("── RECTANGLES, NO DOORS ──");
        float[] longs = { 2.9f, 4.0f, 6.0f, 8.0f };
        float[] shorts = { 1.6f, 2.2f, 2.9f, 3.6f };
        foreach (var l in longs)
            foreach (var s in shorts)
                sb.Append(Row($"{l:F1} x {s:F1}", l, s, null));

        sb.AppendLine();
        sb.AppendLine("── 6.0 x 2.9, ONE DOOR PER CASE (door centre given, band 0.7) ──");
        var cases = new (string Label, Vector2 Door)[]
        {
            ("mid wall 0 (z=0, x=3.0)", new Vector2(3.0f, 0.2f)),
            ("mid wall 1 (x=6, z=1.45)", new Vector2(5.8f, 1.45f)),
            ("mid wall 2 (z=2.9, x=3.0)", new Vector2(3.0f, 2.7f)),
            ("mid wall 3 (x=0, z=1.45)", new Vector2(0.2f, 1.45f)),
            ("IN wall-0 corner span (x=0.4)", new Vector2(0.4f, 0.2f)),
            ("IN wall-3 corner span (z=0.4)", new Vector2(0.2f, 0.4f)),
        };
        foreach (var c in cases)
            sb.Append(Row(c.Label, 6f, 2.9f, new List<RoomDoorway> { new RoomDoorway(c.Door) }));

        return sb.ToString();
    }

    private static string Row(string label, float w, float h, List<RoomDoorway> doors)
    {
        var interior = new Rect(0f, 0f, w, h);
        var request = new RoomPlacementRequest
        {
            Interior = interior,
            Doorways = doors ?? new List<RoomDoorway>(),
            DoorBand = 0.7f,
            BlockedWalls = 0,
        };

        var corners = RoomPropPlacer.FindFittedCorners(request);
        var runs = RoomPropPlacer.BuildWallRuns(interior);

        var sb = new StringBuilder();
        var free = new List<string>();
        for (var i = 0; i < runs.Count; i++)
        {
            var has = RoomPropPlacer.TryGetFreeInterval(runs[i], request.Doorways, request.DoorBand,
                out var f, out var t);
            var len = has ? t - f : runs[i].Length;
            free.Add($"w{i}:{len:F2}");
        }

        sb.Append($"{label,-30} corners {corners.Count}  free {string.Join(" ", free)}");

        if (corners.Count > 0)
        {
            var best = corners[0];
            sb.Append($"  | best corner backWall {best.BackWallId} arms {best.BackArmLength:F2}+{best.OtherArmLength:F2}");
        }

        // CAN A WHOLE KITCHEN FIT? corner unit + sink cab + oven + fridge, at ~0.4107 pitch with 10 mm joints.
        const float pitch = 0.4107f;
        var essentials = pitch * 3f + 0.02f;          // sink cab + oven + fridge
        var withCorner = RoomPropPlacer.DefaultCornerSpan + essentials;
        var longestFree = 0f;
        for (var i = 0; i < runs.Count; i++)
        {
            var has = RoomPropPlacer.TryGetFreeInterval(runs[i], request.Doorways, request.DoorBand,
                out var f, out var t);
            var len = has ? t - f : runs[i].Length;
            if (len > longestFree) longestFree = len;
        }

        var straightOk = longestFree >= essentials;
        var lOk = corners.Count > 0 && corners[0].BackArmLength >= essentials &&
                  corners[0].OtherArmLength >= pitch * 2f;
        var uOk = corners.Count >= 2 && lOk;

        sb.Append($"  | straight {(straightOk ? "YES" : "no ")} L {(lOk ? "YES" : "no ")} U {(uOk ? "YES" : "no ")}" +
                  $" (need {essentials:F2} for essentials, {withCorner:F2} with a corner)");

        return sb.AppendLine().ToString();
    }
}
