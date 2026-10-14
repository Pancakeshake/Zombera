// Asks the shaped planner what it would do with rooms it cannot currently be given, so the U's refusal is a
// MEASURED statement rather than an assertion in a comment.
//
// The real prefabs offer no U: the 4x3 kitchen's only buildable turn is an L, the 3x5's Ls are on 2.9 m walls
// and the 4x6 reserves all four walls with 29 doorways. So the question "what happens to a U" is asked here on
// a synthetic square, which is what the 4x6 kitchen would be if its doorways were thinner.
//
// Read-only. Writes artifacts/kitchen-shape-feasibility.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class KitchenShapeFeasibility
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string OutFile = "artifacts/kitchen-shape-feasibility.txt";

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! palette not found";

        var modules = palette.BuildModules();
        var category = new List<string>();

        sb.AppendLine("== KITCHEN SHAPE FEASIBILITY ==");
        sb.AppendLine($"palette {palette.entries.Count} entries, jointOverlap {palette.jointOverlap:F3}, " +
                      $"runDepth {palette.runDepth:F2}");
        sb.AppendLine();

        // 5.90 x 5.90 is the 4x6 kitchen's real footprint, with its 29 doorways taken out.
        Room(5.90f, 5.90f, 0, sb, palette, modules, category);
        Room(5.90f, 5.90f, 71, sb, palette, modules, category);
        Room(4.00f, 3.60f, 0, sb, palette, modules, category);
        Room(3.00f, 2.90f, 0, sb, palette, modules, category);

        sb.AppendLine();
        sb.AppendLine($"distinct outcomes: {new HashSet<string>(category).Count} of {category.Count} seed(s)");
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>Plans every seed for one room and reports the shapes it offers and the layout it builds.</summary>
    private static void Room(float w, float h, int doors, StringBuilder sb, RoomPropPalette palette,
        List<RoomPropModule> modules, List<string> category)
    {
        var request = new RoomPlacementRequest
        {
            Interior = new Rect(0f, 0f, w, h),
            FloorY = 0f,
            DoorBand = 0.7f,
            Label = $"{w:F2} x {h:F2}",
            RandomiseLayout = true,
        };

        // Doors in the middle of the bottom wall, as the synthetic probes do: one per 0.8 m of wall.
        for (var i = 0; i < doors; i++)
            request.Doorways.Add(new RoomDoorway(new Vector2(0.40f + 0.20f * i, 0f)));

        sb.AppendLine($"── {w:F2} x {h:F2} m, {doors} doorway(s), blockedWalls {request.BlockedWalls} ──");

        var shapes = RoomPropPlacer.PlanShapes(request, 0.4207f, palette.jointOverlap);
        sb.AppendLine($"   PlanShapes -> {shapes.Count}");
        foreach (var s in shapes)
            sb.AppendLine($"      {s.Kind,-8} {s.TotalRun:F3} m | {s.Note}");

        for (var seed = 0; seed < 3; seed++)
        {
            request.Seed = seed;

            // THE PLAN'S OWN NOTE CARRIES THE REFUSALS, so this reads them instead of capturing the console:
            // `Application.logMessageReceived` does not fire for a script run through the CLI pipeline, and a
            // probe that reported "no refusal" because its sink was never called would be a false negative.
            var plan = RoomPropPlacer.TryPlanShapedKitchen(request, modules, palette.jointOverlap,
                palette.runDepth, -1, 0);

            if (!plan.Ok)
            {
                sb.AppendLine($"   seed {seed}: NO PLAN");
                category.Add("none");
                continue;
            }

            var arms = "";
            for (var i = 0; i < plan.Arms.Count; i++)
                arms += $"{(i > 0 ? " + " : "")}{plan.Arms[i].Length:F2}";

            sb.AppendLine($"   seed {seed}: {plan.Kind} on arms {arms} m, {plan.Arms.Count} arm(s), " +
                          $"hob arm {plan.HobArmIndex}");
            category.Add($"{plan.Kind}:{plan.Arms.Count}");

            var marker = plan.Note.IndexOf("refused first:", System.StringComparison.Ordinal);
            if (marker >= 0)
                sb.AppendLine($"      {plan.Note.Substring(marker)}");
        }

        sb.AppendLine();
    }
}
