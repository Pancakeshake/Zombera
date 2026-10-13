using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Rolls the bathroom placer over many seeds and reports what the randomisation actually produces.
/// </summary>
/// <remarks>
///     <para>
///     WHY THIS EXISTS AS WELL AS THE TESTS. The sweep test asserts that the mix is not degenerate; it cannot
///     show WHAT the mix is, and "random but correct distribution" is a judgement about the shape of the
///     distribution — one bath in nine rooms out of ten would pass a test that only asked for variety. This
///     prints the frequencies so the shape can be read and argued with.
///     </para>
///     <para>
///     IT GOES THROUGH THE PALETTE, not the generator's internal catalog, so it measures the same modules,
///     roles and clearances the authoring tool places with — and it is public API, which an AgentScript can
///     reach where the <c>internal</c> bathroom catalog cannot.
///     </para>
///     <para>
///     PURE GEOMETRY AND NO SCENE: nothing is instantiated, nothing is dirtied, no building is generated.
///     </para>
///     <para>
///     REFUSALS ARE PART OF THE ANSWER. A room the placer declines is a room left bare in a generated
///     building, so the refusal rate is reported per shape rather than hidden by counting successes only.
///     </para>
/// </remarks>
public static class RandomisationReport
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const int Rolls = 400;

    private static readonly (string Label, Rect Room)[] Shapes =
    {
        ("3x6 galley", Rect.MinMaxRect(-1.5f, -3f, 1.5f, 3f)),
        ("6x3 galley", Rect.MinMaxRect(-3f, -1.5f, 3f, 1.5f)),
        ("3x3 square", Rect.MinMaxRect(-1.5f, -1.5f, 1.5f, 1.5f)),
        ("2.4x4 tight", Rect.MinMaxRect(-1.2f, -2f, 1.2f, 2f)),
    };

    public static string Run()
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return "no palette at " + PalettePath;

        var sb = new StringBuilder(4096);

        foreach (var (label, room) in Shapes)
            Append(sb, palette, label, room);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, RoomPropPalette palette, string label, Rect room)
    {
        var modules = palette.BuildModules();
        var layouts = new HashSet<string>();
        var pieces = new Dictionary<string, int>();
        var walls = new Dictionary<string, int>();
        var accessories = new Dictionary<int, int>();
        var placed = 0;
        var refused = 0;

        for (var seed = 0; seed < Rolls; seed++)
        {
            var placements = new List<RoomPropPlacement>();
            if (!RoomPropPlacer.TryPack(Request(palette, room, seed), modules, palette.RequiredRoles,
                    palette.OptionalRoles, placements, out _))
            {
                refused++;
                continue;
            }

            placed++;
            var keys = new List<string>(placements.Count);
            var extras = 0;

            foreach (var p in placements)
            {
                var wall = WallName(room, p);
                keys.Add($"{p.Prefab}@{wall}");
                Bump(pieces, p.Prefab);
                Bump(walls, $"{p.Role} {wall}");

                if (p.Role == RoomPropRole.Accessory)
                    extras++;
            }

            Bump(accessories, extras);
            keys.Sort(System.StringComparer.Ordinal);
            layouts.Add(string.Join("|", keys));
        }

        sb.AppendLine($"{label}  ({room.width:F1} x {room.height:F1} m), {Rolls} rolls, door on -Z");
        sb.AppendLine($"  placed {placed}   refused {refused}   distinct layouts {layouts.Count}");
        sb.AppendLine($"  accessories per room: {Distribution(accessories, placed)}");
        sb.AppendLine("  pieces:");
        AppendTable(sb, pieces, placed);
        sb.AppendLine("  walls:");
        AppendTable(sb, walls, placed);
        sb.AppendLine();
    }

    /// <summary>The request the tool would build for this room, minus the scene: same clearances, same seed.</summary>
    private static RoomPlacementRequest Request(RoomPropPalette palette, Rect room, int seed) => new()
    {
        Interior = Rect.MinMaxRect(0f, 0f, room.width, room.height),
        FloorY = 0f,
        DoorBand = palette.doorBand,
        WindowBand = palette.windowBand,
        ModuleGap = palette.moduleGap,
        EndInset = palette.endInset,
        FreestandingGap = palette.freestandingGap,
        WallBackGap = palette.wallBackGap,
        MaxAccessories = palette.maxAccessories,
        Label = "report",
        Seed = seed,

        // A doorway in the middle of the -Z wall, in the request's own room-local frame.
        Doorways = { new RoomDoorway(new Vector2(room.width * 0.5f, 0f)) },
    };

    private static void AppendTable(StringBuilder sb, Dictionary<string, int> counts, int total)
    {
        var keys = new List<string>(counts.Keys);
        keys.Sort(System.StringComparer.Ordinal);

        foreach (var key in keys)
            sb.AppendLine($"    {key,-28} {counts[key],5}  {Percent(counts[key], total)}");
    }

    private static string Distribution(Dictionary<int, int> counts, int rooms)
    {
        var keys = new List<int>(counts.Keys);
        keys.Sort();

        var sb = new StringBuilder(128);
        foreach (var key in keys)
        {
            if (sb.Length > 0)
                sb.Append("   ");
            sb.Append($"{key}: {Percent(counts[key], rooms)}");
        }

        return sb.Length == 0 ? "none" : sb.ToString();
    }

    private static string Percent(int count, int total) =>
        total == 0 ? "0%" : $"{100f * count / total:F0}%";

    private static void Bump<T>(Dictionary<T, int> counts, T key)
    {
        counts.TryGetValue(key, out var n);
        counts[key] = n + 1;
    }

    /// <summary>
    ///     The wall a prop is against, from its GEOMETRY rather than its yaw — the yaw carries the front datum,
    ///     so two props on one wall can differ by 180 and would otherwise read as two walls.
    /// </summary>
    private static string WallName(Rect room, in RoomPropPlacement p)
    {
        var module = Find(p.Prefab);
        var rad = p.Yaw * Mathf.Deg2Rad;
        var cos = Mathf.Cos(rad);
        var sin = Mathf.Sin(rad);

        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;

        for (var corner = 0; corner < 4; corner++)
        {
            var lx = (corner & 1) == 0 ? module.MinAlongRun : module.MaxAlongRun;
            var lz = (corner & 2) == 0 ? module.MinDepth : module.MaxDepth;
            var wx = p.Pivot.x + lx * cos + lz * sin;
            var wz = p.Pivot.z - lx * sin + lz * cos;
            minX = Mathf.Min(minX, wx);
            maxX = Mathf.Max(maxX, wx);
            minZ = Mathf.Min(minZ, wz);
            maxZ = Mathf.Max(maxZ, wz);
        }

        var gaps = new[] { minX - room.xMin, room.xMax - maxX, minZ - room.yMin, room.yMax - maxZ };
        var names = new[] { "-X", "+X", "-Z", "+Z" };
        var best = 0;

        for (var i = 1; i < gaps.Length; i++)
            if (gaps[i] < gaps[best])
                best = i;

        return names[best];
    }

    private static RoomPropModule Find(string prefabName)
    {
        // The palette's own modules, so this reads the same extents the placer seated the prop with.
        var modules = AssetDatabase
            .LoadAssetAtPath<RoomPropPalette>(PalettePath)
            .BuildModules();

        for (var i = 0; i < modules.Count; i++)
            if (string.Equals(modules[i].Prefab, prefabName, System.StringComparison.Ordinal))
                return modules[i];

        return default;
    }
}
