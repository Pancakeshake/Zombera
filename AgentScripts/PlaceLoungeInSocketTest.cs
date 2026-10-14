// Runs the REAL living-room placer and instantiates what it decides, into the socket test scene — so the lounge
// can be looked at rather than only measured.
//
// It uses RoomPropPlacer.TryPack exactly as the placement tool does; the only thing this adds is turning the
// room-local placements into scene objects, plus the socketed children (the television on its table, a cushion on
// every seat), which the tool normally attaches at instantiation time.
//
// Writes artifacts/socket-place.txt. Leaves the lounge under 'SocketTest_PlacedLounge'.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;
using Zombera.Editor;

public static class PlaceLoungeInSocketTest
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/LivingRoom_RoomPropPalette.asset";

    private const string RootName = "SocketTest_PlacedLounge";

    /// <summary>A room big enough that the placer is not fighting itself, placed clear of the test layouts.</summary>
    private static readonly Vector2 Room = new(5.8f, 5.8f);

    private static readonly Vector3 Origin = new(-16f, 0f, 8f);

    public static string Run()
    {
        var existing = GameObject.Find(RootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"no palette at {PalettePath}";

        var catalog = palette.BuildModules();
        var placed = new List<RoomPropPlacement>(16);
        var report = new StringBuilder(4096);

        // TWO PASSES, BECAUSE A CORNER-BEARING SHAPE IS THE POINT. The placer draws its shape from the seed, so
        // the only way to see a chaise or a U placed is to keep drawing until one comes up — and a straight run
        // exercises none of the corner joints this scene exists to check. The first assembled seed is kept as a
        // fallback so a run with no reachable corner still shows something.
        var fallbackSeed = -1;
        var cornerSeed = -1;

        for (var seed = 0; seed < 200 && cornerSeed < 0; seed++)
        {
            placed.Clear();

            if (!RoomPropPlacer.TryPack(Request(seed), catalog, palette.RequiredRoles, palette.OptionalRoles,
                    placed, out _))
                continue;

            var kit = KitCount(placed);
            if (kit == 0)
                continue;

            if (fallbackSeed < 0)
                fallbackSeed = seed;

            // THE SHAPE THE PLACER SAYS IT BUILT, not a piece name found in the result. Counting corners in the
            // placement list also counts the ONE free-standing seat the room is given before the lounge phase
            // runs — so a seed whose lounge never assembled was chosen for carrying a corner that had nothing to
            // do with it. LastModularShape is assigned only on a path that succeeded.
            if (RoomPropPlacer.LastModularShape == 1 || RoomPropPlacer.LastModularShape == 2)
                cornerSeed = seed;
        }

        var chosen = cornerSeed >= 0 ? cornerSeed : fallbackSeed;

        if (chosen < 0)
        {
            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/socket-place.txt", "no seed in 0..199 produced an assembled lounge");
            return "no seed in 0..199 produced an assembled lounge";
        }

        placed.Clear();
        RoomPropPlacer.TryPack(Request(chosen), catalog, palette.RequiredRoles, palette.OptionalRoles,
            placed, out _);

        var made = Instantiate(placed, palette, report);
        report.AppendLine($"seed {chosen}: '{RoomPropPlacer.ModularShapeName(RoomPropPlacer.LastModularShape)}', " +
                          $"{placed.Count} placement(s), {KitCount(placed)} kit piece(s), " +
                          $"{CornerCount(placed)} corner(s), {made} object(s)" +
                          (cornerSeed < 0 ? "   (no corner-bearing seed found; showing a straight run)" : string.Empty));

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/socket-place.txt", report.ToString());
        return $"placed seed {chosen} into '{RootName}'\n{report}";
    }

    /// <summary>How many corner units are in a placement list.</summary>
    private static int CornerCount(List<RoomPropPlacement> placed)
    {
        var corners = 0;

        for (var i = 0; i < placed.Count; i++)
            if (placed[i].Prefab.Contains("Corner"))
                corners++;

        return corners;
    }

    private static int Instantiate(
        List<RoomPropPlacement> placed, RoomPropPalette palette, StringBuilder report)
    {
        var root = new GameObject(RootName).transform;
        var made = 0;

        for (var i = 0; i < placed.Count; i++)
        {
            var (module, folder) = Sourced(palette, placed[i].Prefab);
            var prefab = RoomPropPlacementTool.ResolveProp(palette, placed[i].Prefab, placed[i].Guid, folder);
            if (prefab == null)
            {
                report.AppendLine($"    MISSING prefab '{placed[i].Prefab}'");
                continue;
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root);
            instance.name = placed[i].Prefab;
            instance.transform.SetPositionAndRotation(
                Origin + placed[i].Pivot, Quaternion.Euler(0f, placed[i].Yaw, 0f));
            made++;

            report.AppendLine($"    {placed[i].Prefab,-40} at ({placed[i].Pivot.x:F2},{placed[i].Pivot.z:F2}) " +
                              $"yaw {placed[i].Yaw:F0}");

            made += Dress(instance, palette, placed[i], folder);
            _ = module;
        }

        return made;
    }

    /// <summary>Attaches the socketed children — the television on the table, a cushion on every seat.</summary>
    private static int Dress(
        GameObject parent, RoomPropPalette palette, in RoomPropPlacement placement, string folder)
    {
        var rules = palette.ChildrenFor(placement.Prefab);
        rules.AddRange(palette.ChildrenForRole(placement.Role));

        var made = 0;

        for (var r = 0; r < rules.Count; r++)
        {
            var rule = rules[r];
            var childPrefab = RoomPropPlacementTool.ResolveProp(palette, rule.prefabName, null, folder);
            if (childPrefab == null)
                continue;

            var sockets = new List<Transform>(4);
            PropSnapSockets.FindSocketsByPrefix(parent.transform, rule.parentSocket, sockets);

            for (var s = 0; s < sockets.Count; s++)
            {
                var child = (GameObject)PrefabUtility.InstantiatePrefab(childPrefab, parent.transform);
                child.name = childPrefab.name;

                if (PropSnapSockets.TryMateTo(child.transform, rule.childSocket, sockets[s]))
                    made++;
                else
                    Object.DestroyImmediate(child);
            }
        }

        return made;
    }

    /// <summary>How many of a placement list are pieces of the socketed kit.</summary>
    private static int KitCount(List<RoomPropPlacement> placed)
    {
        var prefixes = new[] { "Left_End", "Right_End", "RunPiece", "Left_Corner", "Right_Corner", "Ottoman" };
        var kit = 0;

        for (var i = 0; i < placed.Count; i++)
            for (var p = 0; p < prefixes.Length; p++)
                if (placed[i].Prefab.StartsWith(prefixes[p], System.StringComparison.Ordinal))
                {
                    kit++;
                    break;
                }

        return kit;
    }

    private static (RoomPropModule Module, string Folder) Sourced(RoomPropPalette palette, string prefab)    {
        var sourced = palette.BuildSourcedModules();
        for (var i = 0; i < sourced.Count; i++)
            if (string.Equals(sourced[i].Module.Prefab, prefab, System.StringComparison.Ordinal))
                return (sourced[i].Module, sourced[i].Folder);

        return (default, null);
    }

    private static RoomPlacementRequest Request(int seed) => new()
    {
        Interior = new Rect(0f, 0f, Room.x, Room.y),
        FloorY = 0f,
        ModuleGap = 0.10f,
        EndInset = 0.05f,
        FreestandingGap = 0.05f,
        WallBackGap = 0.002f,
        MaxAccessories = 2,
        DoorFrontClearance = 0.25f,
        DoorBand = 0.7f,
        Label = "socket-test",
        Seed = seed,
        CentredRoles = "Table",
        CornerClearance = 1f,
        LoungeRole = RoomPropRole.Seating,
        LoungeFocusRole = RoomPropRole.Table,
    };
}
