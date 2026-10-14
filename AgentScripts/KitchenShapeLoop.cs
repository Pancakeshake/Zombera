// Proves the two halves of the shaped-kitchen gate on a REAL building:
//   OFF — the single-wall run must come out exactly as it did before the shaped path existed.
//   ON  — the shaped builder must place a corner unit and chain one arm per wall.
//
// One prefab per run on purpose: staging a whole building is a world-sized loop and three of them in one
// call is what timed out at 30 s. Read artifacts/kitchen-fitted-run.txt and artifacts/kitchen-shaped.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class KitchenShapeLoop
{
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
        "Residential_1_Bedroom_4x3.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string OutFile = "artifacts/kitchen-shape-loop.txt";

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! palette not found";

        var authored = palette.randomiseLayout;

        sb.AppendLine("== KITCHEN SHAPE LOOP ==");
        sb.AppendLine($"palette.randomiseLayout (as authored) = {palette.randomiseLayout}");
        sb.AppendLine();

        var session = RoomPropPlacementTool.Stage(BuildingPath, RoomPropPlacementTool.DefaultCellSize, true,
            out var studio);
        if (session == null) return "!! staging returned null";
        sb.AppendLine($"studio: {studio}");

        RoomScan.RoomCandidate kitchen = null;
        foreach (var r in session.Rooms)
            if (r.RoomName != null && r.RoomName.StartsWith("Kitchen")) kitchen = r;

        if (kitchen == null) return "!! no kitchen room";
        sb.AppendLine($"kitchen {kitchen.Label}  interior {kitchen.Interior.width:F2} x " +
                      $"{kitchen.Interior.height:F2} m  doors {kitchen.Doorways.Count}");
        sb.AppendLine();

        var request = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, true, 0);
        sb.AppendLine($"request: blockedWalls={request.BlockedWalls} doorBand={request.DoorBand:F2}");

        // ── WHICH SHAPES THIS ROOM OFFERS, and why any are refused ────────────────────────────────────────
        var pitch = MeasurePitch(palette);
        sb.AppendLine($"measured base cabinet pitch = {pitch:F4} m");
        sb.AppendLine();

        var shapes = RoomPropPlacer.PlanShapes(request, pitch, palette.jointOverlap);
        sb.AppendLine($"PlanShapes -> {shapes.Count} candidate(s)");
        foreach (var s in shapes)
            sb.AppendLine($"   {s.Kind,-8} totalRun {s.TotalRun:F3} m | {s.Note}");
        sb.AppendLine();

        // ── THE CORNER AUDIT ──────────────────────────────────────────────────────────────────────────────
        // Each of the room's four corners, with the DOOR SPAN measured at the end the corner is actually at.
        // This is the check the two swapped flags broke: a span measured at the wrong end excuses a corner unit
        // standing in a doorway.
        var runs = RoomPropPlacer.BuildWallRuns(request.Interior);
        for (var corner = 0; corner < 4; corner++)
        {
            var rightHalf = corner == 1 || corner == 2;
            var topHalf = corner >= 2;
            var zWallId = topHalf ? 2 : 0;
            var xWallId = rightHalf ? 1 : 3;
            var zRun = runs[zWallId];
            var xRun = runs[xWallId];

            var zAtStart = !rightHalf;
            var xAtStart = !topHalf;
            var zSolid = RoomPropPlacer.IsWallSolid(zRun, request.Doorways, request.DoorBand, 0f,
                RoomPropPlacer.DefaultCornerSpan, zAtStart);
            var xSolid = RoomPropPlacer.IsWallSolid(xRun, request.Doorways, request.DoorBand, 0f,
                RoomPropPlacer.DefaultCornerSpan, xAtStart);

            sb.AppendLine($"   corner {corner} ({(rightHalf ? "xMax" : "xMin")},{(topHalf ? "yMax" : "yMin")}): " +
                          $"zWall {zWallId} span@{(zAtStart ? "start" : "end  ")} solid={zSolid} | " +
                          $"xWall {xWallId} span@{(xAtStart ? "start" : "end  ")} solid={xSolid}");
        }

        var fitted = RoomPropPlacer.FindFittedCorners(request);
        sb.AppendLine($"FindFittedCorners -> {fitted.Count}");
        foreach (var c in fitted)
            sb.AppendLine($"   back {c.BackWallId} other {c.OtherWallId} backOn {c.BackOn} " +
                          $"arms {c.BackArmLength:F3}/{c.OtherArmLength:F3} at " +
                          $"({c.CornerPoint.x:F2},{c.CornerPoint.y:F2})");
        sb.AppendLine();

        // ── GATE OFF ──────────────────────────────────────────────────────────────────────────────────────
        palette.randomiseLayout = false;
        var off = RoomPropPlacementTool.Place(session, kitchen, palette, true, 4242);
        sb.AppendLine($"── GATE OFF (seed 4242) ──");
        sb.AppendLine($"   ok={off.Ok} placed={off.Placed} reason={off.Reason}");
        sb.AppendLine(Summarise("artifacts/kitchen-fitted-run.txt"));
        sb.AppendLine();

        // ── GATE ON, several seeds ────────────────────────────────────────────────────────────────────────
        palette.randomiseLayout = true;
        sb.AppendLine("── GATE ON — eight seeds, to show the layout really does vary ──");

        var outcomes = new List<string>(8);
        foreach (var seed in new[] { 0, 1, 2, 3, 4, 5, 6, 7 })
        {
            var on = RoomPropPlacementTool.Place(session, kitchen, palette, true, seed);
            var shaped = ReadIfPresent("artifacts/kitchen-shaped.txt");
            if (shaped == null) continue;

            File.WriteAllText($"artifacts/kitchen-shaped-seed{seed}.txt", shaped);

            var shape = "?";
            var walls = new List<string>(3);
            var pieces = new List<string>(3);
            var problems = new List<string>(3);

            foreach (var line in shaped.Split('\n'))
            {
                if (line.StartsWith("   shape ")) shape = line.Substring(9).Trim();
                if (line.StartsWith("── ARM"))
                {
                    walls.Add(Field(line, "wall"));
                    pieces.Add(Before(line, "piece(s)"));
                }

                if (line.Contains("OUTSIDE") || line.Contains("dropped upper") ||
                    line.Contains("no shape could be built") || line.Contains("could not mate"))
                    problems.Add(line.Trim());
            }

            var summary = $"{shape} | walls {string.Join(",", walls)} | pieces {string.Join("+", pieces)}";
            outcomes.Add(summary);
            sb.AppendLine($"   seed {seed,-2} placed={on.Placed,-3} {summary}" +
                          (problems.Count > 0 ? $"   !! {string.Join(" ; ", problems)}" : string.Empty));
            sb.AppendLine($"            {on.Reason}");
        }

        var distinct = new HashSet<string>(outcomes);
        sb.AppendLine($"   distinct outcomes across 8 seeds: {distinct.Count}");

        // ── THE SHAPED GEOMETRY OF ONE L, in full ────────────────────────────────────────────────────────

        // Leave the in-memory flag as it was FOUND. The asset is never written, but the loaded instance is cached
        // for the whole editor session, so hard-coding `false` here makes every later probe read the wrong value.
        palette.randomiseLayout = authored;
        sb.AppendLine();
        sb.AppendLine("== END ==");
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>The whole word after a label in a report line — e.g. "wall" in "── ARM 0: wall 2 (...)".</summary>
    private static string Field(string line, string label)
    {
        var at = line.IndexOf(label, System.StringComparison.Ordinal);
        if (at < 0) return "?";

        var rest = line.Substring(at + label.Length).TrimStart();
        var end = rest.IndexOfAny(new[] { ' ', '(', ',' });
        return end < 0 ? rest : rest.Substring(0, end);
    }

    /// <summary>The whole word BEFORE a label — e.g. "piece(s)" in "..., 10 piece(s) ──".</summary>
    private static string Before(string line, string label)
    {
        var at = line.IndexOf(label, System.StringComparison.Ordinal);
        if (at < 0) return "?";

        var head = line.Substring(0, at).TrimEnd();
        var start = head.LastIndexOf(' ');
        return start < 0 ? head : head.Substring(start + 1);
    }

    /// <summary>Narrowest plain base cupboard in the palette, which is the run's advance.</summary>
    private static float MeasurePitch(RoomPropPalette palette)
    {
        var pitch = float.MaxValue;
        foreach (var module in palette.BuildModules())
        {
            if (!module.IsValid || module.Role != RoomPropRole.Counter || !module.StandsOnFloor ||
                module.IsCornerUnit)
                continue;

            if (module.AxisFootprint > 0f && module.AxisFootprint < pitch)
                pitch = module.AxisFootprint;
        }

        return pitch == float.MaxValue ? 0f : pitch;
    }

    private static string Summarise(string path)
    {
        var text = ReadIfPresent(path);
        if (text == null) return "      (no report)";

        var kept = new List<string>(6);
        foreach (var line in text.Split('\n'))
            if (line.Contains("worst joint") || line.Contains("run 0.050") || line.Contains("upper row") ||
                line.Contains("style family") || line.Contains("── BASE"))
                kept.Add("      | " + line.TrimEnd());

        return kept.Count == 0 ? "      (report had none of the expected lines)" : string.Join("\n", kept);
    }

    private static string ReadIfPresent(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
}
