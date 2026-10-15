// HOW MANY KITCHEN SHAPES DOES THE REAL ROOM ACTUALLY OFFER?
//
// The shaped planner builds one candidate shape per fitted corner plus one per usable straight, and the seed
// picks among them. So the question "is the kitchen stuck in one corner because it is biased, or because there
// is only one candidate left" is answered by REPLAYING THE REAL ROOM ACROSS SEEDS and counting the distinct
// outcomes — one outcome means the candidate list collapsed, several means the choice is genuinely free.
//
// REAL RECT, REAL OPENINGS: the room comes from RoomScan.FindRooms on the staged building, and the request from
// RoomPropPlacementTool.BuildRequestForDiagnostics — the panel's own path, not a reconstruction of it.
//
// Read-only. Writes artifacts/kitchen-candidates.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class CheckKitchenCandidates
{
    private const string PaletteName = "Kitchen_RoomPropPalette";
    private const int Seeds = 16;

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var scene = SceneManager.GetActiveScene();

        GameObject staged = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name.EndsWith("_Stage", System.StringComparison.Ordinal))
            {
                staged = root;
                break;
            }
        }

        if (staged == null)
            return Fail("no staged building (no root ending in '_Stage') in the open scene", report);

        report.AppendLine($"staged: {staged.name}");

        var palette = LoadPalette();
        if (palette == null)
            return Fail($"{PaletteName} not found", report);

        var modules = palette.BuildModules();
        var island = -1;
        for (var i = 0; i < modules.Count; i++)
            if (modules[i].Role == RoomPropRole.Island) { island = i; break; }

        var rooms = RoomScan.FindRooms(staged, RoomPropPlacementTool.DefaultCellSize);

        RoomScan.RoomCandidate kitchen = null;
        foreach (var room in rooms)
        {
            if (room.RoomName.IndexOf("Kitchen", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            kitchen = room;
            break;
        }

        if (kitchen == null)
            return Fail("no Kitchen room in the staged building", report);

        report.AppendLine($"room {kitchen.Label}");
        report.AppendLine($"    interior x[{kitchen.Interior.xMin:F2},{kitchen.Interior.xMax:F2}] " +
                          $"z[{kitchen.Interior.yMin:F2},{kitchen.Interior.yMax:F2}]  cells " +
                          $"{kitchen.CellsX} x {kitchen.CellsZ}   floorY {kitchen.FloorY:F3}");
        report.AppendLine($"    OPENINGS: {kitchen.Doorways.Count} doorway(s), {kitchen.Windows.Count} window(s)");

        // THE OPENINGS THEMSELVES, because "how many candidates" is only interpretable against where the holes
        // actually are. Room-local, so they can be read against the interior rect above.
        report.AppendLine("    doorways, room-local:");
        for (var i = 0; i < kitchen.Doorways.Count; i++)
            report.AppendLine($"      ({kitchen.Doorways[i].Position.x:F2}, {kitchen.Doorways[i].Position.y:F2})");

        report.AppendLine();
        report.AppendLine($"--- replaying {Seeds} seeds against the REAL room");
        report.AppendLine();

        var outcomes = new Dictionary<string, int>(8);
        var wallUse = new Dictionary<int, int>(4);

        for (var seed = 0; seed < Seeds; seed++)
        {
            var request = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, false, seed);
            var plan = RoomPropPlacer.TryPlanShapedKitchen(
                request, modules, palette.jointOverlap, palette.runDepth, island, 0);

            var walls = new StringBuilder(16);
            for (var a = 0; a < plan.Arms.Count; a++)
            {
                if (a > 0)
                    walls.Append('+');
                walls.Append(plan.Arms[a].WallId);

                wallUse.TryGetValue(plan.Arms[a].WallId, out var used);
                wallUse[plan.Arms[a].WallId] = used + 1;
            }

            var key = plan.Arms.Count == 0 ? "NOTHING" : $"{plan.Kind} [{walls}]";
            outcomes.TryGetValue(key, out var seen);
            outcomes[key] = seen + 1;

            report.AppendLine($"    seed {seed,-3} {key,-18} run {plan.TotalRun:F2} m   {plan.Note}");
        }

        report.AppendLine();
        report.AppendLine("distinct outcomes:");
        foreach (var pair in outcomes)
            report.AppendLine($"    {pair.Key,-22} {pair.Value} seed(s)");

        report.AppendLine();
        report.AppendLine("walls used at all:");
        foreach (var pair in wallUse)
            report.AppendLine($"    wall {pair.Key}: {pair.Value} arm(s) across {Seeds} seeds");

        report.AppendLine();
        report.AppendLine(outcomes.Count > 1
            ? $"SEVERAL CANDIDATES — {outcomes.Count} distinct outcome(s), so the choice is free and any bias is " +
              "in which one the seed lands on."
            : "ONE CANDIDATE — the list collapsed to a single shape, so the seed has nothing to choose between.");

        File.WriteAllText("artifacts/kitchen-candidates.txt", report.ToString());
        return report.ToString();
    }

    private static RoomPropPalette LoadPalette()
    {
        foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == PaletteName)
                return UnityEditor.AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
        }

        return null;
    }

    private static string Fail(string why, StringBuilder report)
    {
        report.AppendLine($"STOPPED: {why}");
        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/kitchen-candidates.txt", report.ToString());
        return report.ToString();
    }
}
