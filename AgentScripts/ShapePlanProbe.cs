using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Editor;

public static class ShapePlanProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("== PlanShapes / ChooseShape PROBE ==");
        const float pitch = 0.4207f;
        const float overlap = -0.01f;
        sb.AppendLine($"pitch {pitch:F4} overlap {overlap:F3} => essentialRun " +
                      $"{RoomPropPlacer.EssentialRunLength(pitch, overlap):F3} m, cornerSpan " +
                      $"{RoomPropPlacer.DefaultCornerSpan:F4}");
        sb.AppendLine();

        sb.AppendLine("── SHAPES OFFERED, NO DOORS ──");
        Case(sb, "1.6 x 1.6", 1.6f, 1.6f, null, pitch, overlap);
        Case(sb, "2.9 x 1.6", 2.9f, 1.6f, null, pitch, overlap);
        Case(sb, "2.9 x 2.2", 2.9f, 2.2f, null, pitch, overlap);
        Case(sb, "4.0 x 3.6", 4.0f, 3.6f, null, pitch, overlap);
        Case(sb, "6.0 x 2.9 (the 4x3 kitchen)", 6.0f, 2.9f, null, pitch, overlap);

        sb.AppendLine();
        sb.AppendLine("── SHAPES OFFERED, DOORS (6.0 x 2.9) ──");
        Case(sb, "door mid wall 0", 6f, 2.9f, new Vector2(3.0f, 0.2f), pitch, overlap);
        Case(sb, "door mid wall 1", 6f, 2.9f, new Vector2(5.8f, 1.45f), pitch, overlap);
        Case(sb, "door IN wall-0 corner", 6f, 2.9f, new Vector2(0.4f, 0.2f), pitch, overlap);
        Case(sb, "door IN wall-3 corner", 6f, 2.9f, new Vector2(0.2f, 0.4f), pitch, overlap);

        sb.AppendLine();
        sb.AppendLine("── ChooseShape OVER 8 SEEDS, 4.0 x 3.6 (gated on) ──");
        for (var seed = 0; seed < 8; seed++)
        {
            var req = Req(4.0f, 3.6f, null, seed);
            var chosen = RoomPropPlacer.ChooseShape(req, pitch, overlap, 0);
            sb.AppendLine($"   seed {seed}: {chosen.Kind,-8} totalRun {chosen.TotalRun:F2} m  {chosen.Note}");
        }

        sb.AppendLine();
        sb.AppendLine("── ChooseShape OVER 8 SEEDS, 1.6 x 1.6 (only straight fits) ──");
        for (var seed = 0; seed < 8; seed++)
        {
            var req = Req(1.6f, 1.6f, null, seed);
            var chosen = RoomPropPlacer.ChooseShape(req, pitch, overlap, 0);
            sb.AppendLine($"   seed {seed}: {chosen.Kind,-8} totalRun {chosen.TotalRun:F2} m");
        }
        return sb.ToString();
    }

    private static void Case(StringBuilder sb, string label, float w, float h, Vector2? door,
        float pitch, float overlap)
    {
        var req = Req(w, h, door, 0);
        var shapes = RoomPropPlacer.PlanShapes(req, pitch, overlap);
        sb.Append($"{label,-30} offered {shapes.Count}:");
        foreach (var s in shapes)
            sb.Append($" [{s.Kind} {s.TotalRun:F2}m]");
        sb.AppendLine();
        foreach (var s in shapes)
            sb.AppendLine($"      {s.Note}");
    }

    private static RoomPlacementRequest Req(float w, float h, Vector2? door, int seed)
    {
        var doors = new List<RoomDoorway>();
        if (door.HasValue) doors.Add(new RoomDoorway(door.Value));
        return new RoomPlacementRequest
        {
            Interior = new Rect(0f, 0f, w, h),
            Doorways = doors,
            DoorBand = 0.7f,
            BlockedWalls = 0,
            Seed = seed,
            RandomiseLayout = true,
        };
    }
}
