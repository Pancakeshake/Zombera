// Does the kitchen run move between walls across seeds?
//
// Calls RoomPropPlacer.TryPlanFittedKitchen directly with an EMPTY room — no doorways, no arches — so all four
// walls lay identical runs and the tie-break is the only thing that can decide. Before the change every seed
// returned wall 0; the point of the change is that they should not.
//
// Read-only. Writes artifacts/kitchen-wall-choice.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class CheckKitchenWallChoice
{
    private const string PaletteName = "Kitchen_RoomPropPalette";

    public static string Run()
    {
        var report = new StringBuilder(4096);
        var palette = LoadPalette();
        if (palette == null)
            return Fail($"{PaletteName} not found", report);

        var modules = palette.BuildModules();
        if (modules.Count == 0)
            return Fail("the kitchen palette builds no modules", report);

        var island = -1;
        for (var i = 0; i < modules.Count; i++)
            if (modules[i].Role == RoomPropRole.Island) { island = i; break; }

        // A SQUARE ROOM, so no wall is longer than another and the piece count is the same on all four. That is
        // the case the old tie-break resolved by order, and the case a room of archways falls into.
        var interior = new Rect(0f, 0f, 5.9f, 5.9f);

        report.AppendLine($"palette {palette.name}  modules {modules.Count}  island {island}");
        report.AppendLine($"room {interior.width:F1} x {interior.height:F1} m, NO openings — every wall is free");
        report.AppendLine();

        var byWall = new Dictionary<int, int>(4);
        var shapes = new Dictionary<string, int>(8);

        for (var seed = 0; seed < 12; seed++)
        {
            var request = new RoomPlacementRequest
            {
                Interior = interior,
                FloorY = 0f,
                Seed = seed,
                DoorBand = palette.doorBand,
                WindowBand = palette.windowBand,
                ModuleGap = palette.moduleGap,
                EndInset = palette.endInset,
                FreestandingGap = palette.freestandingGap,
                WallBackGap = palette.wallBackGap,
                MaxAccessories = palette.maxAccessories,
                RandomiseLayout = palette.randomiseLayout,
            };

            var plan = RoomPropPlacer.TryPlanShapedKitchen(
                request, modules, palette.jointOverlap, palette.runDepth, island, 0);

            var walls = new StringBuilder(24);
            for (var a = 0; a < plan.Arms.Count; a++)
            {
                if (a > 0)
                    walls.Append('+');
                walls.Append(plan.Arms[a].WallId);
            }

            var key = $"{plan.Kind} [{walls}]";
            byWall.TryGetValue(plan.Arms.Count == 0 ? -1 : plan.Arms[0].WallId, out var count);
            byWall[plan.Arms.Count == 0 ? -1 : plan.Arms[0].WallId] = count + 1;
            shapes.TryGetValue(key, out var seen);
            shapes[key] = seen + 1;

            report.AppendLine($"    seed {seed,-3} {key,-18} run {plan.TotalRun:F2} m   {plan.Note}");
        }

        report.AppendLine();
        report.AppendLine("shapes chosen across 12 seeds:");
        foreach (var pair in shapes)
            report.AppendLine($"    {pair.Key,-22} {pair.Value} seed(s)");

        report.AppendLine();
        report.AppendLine(shapes.Count > 1
            ? "OK — the shape and its walls vary with the seed."
            : "!! STILL FIXED — every seed chose the same shape on the same walls.");

        File.WriteAllText("artifacts/kitchen-wall-choice.txt", report.ToString());
        return report.ToString();
    }

    private static RoomPropPalette LoadPalette()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == PaletteName)
                return AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
        }

        return null;
    }

    private static string Fail(string why, StringBuilder report)
    {
        report.AppendLine($"STOPPED: {why}");
        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/kitchen-wall-choice.txt", report.ToString());
        return report.ToString();
    }
}
