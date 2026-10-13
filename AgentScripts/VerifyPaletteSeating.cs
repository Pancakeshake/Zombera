using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Runs the SHIPPED palettes through the placer and measures the result against the room, so the seating
///     rule is checked on real measured props rather than on synthetic ones.
/// </summary>
/// <remarks>
///     <para>
///     NO SCENE IS TOUCHED. The placer is pure geometry and the caller owns instantiation, so every room below
///     is packed in memory and measured in room-local coordinates. That is the only way to check the rule on
///     the real data without re-placing a room in Prop Studio — and the studio holds the user's own dress of a
///     building, so a placement run there is destructive.
///     </para>
///     <para>
///     WHAT IT IS CHECKING, in the rule's own terms: every placed prop is ON THE FLOOR, and is either AGAINST A
///     WALL or one of the three free-standing cases — a lounge, a dining table, or a kitchen island.
///     </para>
/// </remarks>
public static class VerifyPaletteSeating
{
    private const float TouchGap = 0.060f;
    private const float FloorTolerance = 0.005f;

    public static string Run()
    {
        var sb = new StringBuilder(16384);

        sb.AppendLine("SHIPPED PALETTES THROUGH THE PLACER - real measured props, no scene touched.");
        sb.AppendLine("columns: floorY = prop bottom minus floor (0.000 is seated); wallGap = signed distance to");
        sb.AppendLine("         the nearest wall face (0.020 is a wall-backed prop, NEGATIVE is inside the wall).");

        Report(sb, "Bathroom", 2.9f, 5.9f);
        Report(sb, "Dining", 5.9f, 5.8f);
        Report(sb, "LivingRoom", 5.8f, 8.8f);
        Report(sb, "Kitchen", 5.9f, 5.9f);
        Report(sb, "Bedroom", 2.9f, 8.9f);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Report(StringBuilder sb, string roomType, float width, float depth)
    {
        var palette = LoadPalette(roomType);
        if (palette == null)
        {
            sb.AppendLine($"\n=== {roomType}: no palette");
            return;
        }

        var request = Build(palette, width, depth);
        var modules = palette.BuildModules();
        var into = new List<RoomPropPlacement>(16);

        sb.AppendLine($"\n=== {roomType} {width:F1} x {depth:F1} m   " +
                      $"required=[{string.Join(",", palette.RequiredRoles)}]  " +
                      $"optional=[{string.Join(",", palette.OptionalRoles)}]  " +
                      $"group={(request.HasSeatGroup ? $"{request.SeatRole} around {request.SeatAnchorRole}" : "none")}");

        if (!RoomPropPlacer.TryPack(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                into, out var reason))
        {
            sb.AppendLine($"    REFUSED: {reason}");
            return;
        }

        var room = request.Interior;
        var freestanding = 0;
        var onWall = 0;
        var faults = 0;

        sb.AppendLine("    prop                        role       yaw   floorY   wallGap  verdict");

        foreach (var p in into)
        {
            var module = Find(modules, p.Prefab);
            if (!module.IsValid)
            {
                sb.AppendLine($"    {p.Prefab,-26} (no module)");
                continue;
            }

            var gap = NearestWallGap(p, module, room);
            var free = module.Freestanding || (request.HasSeatGroup && p.Role == request.SeatAnchorRole);

            if (free)
                freestanding++;
            else if (gap >= -FloorTolerance && gap <= TouchGap)
                onWall++;

            var verdict = Verdict(p, module, gap, free);

            if (verdict.StartsWith("FAULT", System.StringComparison.Ordinal))
                faults++;

            sb.AppendLine($"    {Trim(p.Prefab),-26} {p.Role,-10} {p.Yaw,5:F0}  {p.Pivot.y,7:F3}  " +
                          $"{gap,8:F3}  {verdict}");
        }

        sb.AppendLine($"    {into.Count} prop(s): {onWall} against a wall, {freestanding} free-standing" +
                      (faults > 0 ? $", {faults} FAULT(S)" : ", 0 faults"));

        if (request.HasSeatGroup)
            DescribeSeatGroup(sb, into, modules, request);
    }

    /// <summary>
    ///     Why a seat group ended up with the number of chairs it did.
    /// </summary>
    /// <remarks>
    ///     THE COUNT IS A RULE, NOT A DETAIL, and it used to silently halve: a chair is about 0.5 m wide and the
    ///     seats were spread EVENLY along the anchor, so on a table whose run did not divide by the count the
    ///     neighbours overlapped and the clash test dropped them. The numbers that say whether that is still
    ///     happening — the anchor's run, the chair's own width, the count that width allows, and the count
    ///     actually placed — are printed here, because a bare "2 chairs" reads like a placer bug.
    /// </remarks>
    private static void DescribeSeatGroup(
        StringBuilder sb, List<RoomPropPlacement> into, IReadOnlyList<RoomPropModule> modules,
        in RoomPlacementRequest request)
    {
        var anchor = default(RoomPropModule);
        var chairs = 0;
        var chairRun = 0f;

        foreach (var p in into)
        {
            var module = Find(modules, p.Prefab);
            if (!module.IsValid)
                continue;

            if (p.Role == request.SeatAnchorRole)
                anchor = module;
            else if (p.Role == request.SeatRole)
            {
                chairs++;
                chairRun = Mathf.Max(chairRun, module.MaxAlongRun - module.MinAlongRun);
            }
        }

        if (!anchor.IsValid)
            return;

        var anchorRun = anchor.MaxAlongRun - anchor.MinAlongRun;
        var perSide = RoomPropPlacer.SeatsPerSide(anchorRun, chairRun, request.ModuleGap);
        var expected = perSide * 2;

        sb.AppendLine($"    seat group: anchor run {anchorRun:F3} m, chair width {chairRun:F3} m, " +
                      $"gap {request.ModuleGap:F3} m -> {perSide} per side ({expected} total), placed {chairs}" +
                      (chairs < expected ? "  <- SEATS DROPPED by the fit tests" : string.Empty));
    }

    /// <summary>One prop's compliance with the rule, judged on its geometry rather than its pivot.</summary>
    /// <remarks>
    ///     THE FLOOR TEST IS ON THE GEOMETRY, NOT THE PIVOT, and getting that wrong faults a correct placement.
    ///     A prop's pivot is wherever its author put it: measured, <c>ShowerSystem06</c>'s pivot sits 0.624 m up
    ///     so that its body BOTTOMS ON THE FLOOR, and <c>TowelHanger07</c>'s sits 0.098 m up for the same
    ///     reason. Reading the pivot as the prop's height reported both as floating, when the geometry under
    ///     them was on the floor to the millimetre.
    /// </remarks>
    private static string Verdict(in RoomPropPlacement p, in RoomPropModule module, float gap, bool freestanding)
    {
        var aboveFloor = module.MountHeight > 0f ? module.MountHeight : 0f;
        var floorClr = p.Pivot.y - module.BelowPivot - aboveFloor;

        if (floorClr < -FloorTolerance)
            return "FAULT sunk below the floor";

        if (gap < -FloorTolerance)
            return "FAULT through a wall";

        if (module.MountHeight > 0f)
            return $"wall clutter at {module.MountHeight:F2} above the floor";

        if (floorClr > FloorTolerance)
            return $"FAULT floating {floorClr:F3} above the floor";

        if (freestanding)
            return "free-standing (clear of the walls)";

        return gap <= TouchGap ? "on the floor, back to a wall" : $"FAULT off the wall by {gap:F3}";
    }

    private static RoomPlacementRequest Build(RoomPropPalette palette, float width, float depth)
    {
        var request = new RoomPlacementRequest
        {
            Interior = new Rect(0f, 0f, width, depth),
            FloorY = 0f,
            DoorBand = palette.doorBand,
            WindowBand = palette.windowBand,
            ModuleGap = palette.moduleGap,
            EndInset = palette.endInset,
            FreestandingGap = palette.freestandingGap,
            WallBackGap = palette.wallBackGap,
            MaxAccessories = palette.maxAccessories,
            Label = palette.roomTypeName,
            Seed = 0,
            SeatRole = ParseRole(palette.seatRole),
            SeatAnchorRole = ParseRole(palette.seatAnchorRole),
        };

        return request;
    }

    /// <summary>
    ///     A blank field parses to the enum's default, and the group is active only when the two roles DIFFER —
    ///     so a palette that asks for no group leaves both blank and gets none. Mirrors the tool's own parse.
    /// </summary>
    private static RoomPropRole ParseRole(string csv) =>
        System.Enum.TryParse<RoomPropRole>(csv?.Trim() ?? string.Empty, true, out var role)
            ? role
            : default;

    private static RoomPropPalette LoadPalette(string roomTypeName)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(AssetDatabase.GUIDToAssetPath(guid));
            if (palette != null &&
                string.Equals(palette.roomTypeName, roomTypeName, System.StringComparison.OrdinalIgnoreCase))
                return palette;
        }

        return null;
    }

    private static RoomPropModule Find(IReadOnlyList<RoomPropModule> modules, string prefab)
    {
        for (var i = 0; i < modules.Count; i++)
            if (string.Equals(modules[i].Prefab, prefab, System.StringComparison.Ordinal))
                return modules[i];

        return default;
    }

    /// <summary>The room-local XZ rectangle a placement's geometry occupies, from its measured extents.</summary>
    private static Rect FootprintOf(in RoomPropPlacement p, in RoomPropModule m)
    {
        var rad = p.Yaw * Mathf.Deg2Rad;
        var cos = Mathf.Cos(rad);
        var sin = Mathf.Sin(rad);

        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;

        for (var corner = 0; corner < 4; corner++)
        {
            var lx = (corner & 1) == 0 ? m.MinAlongRun : m.MaxAlongRun;
            var lz = (corner & 2) == 0 ? m.MinDepth : m.MaxDepth;

            var wx = p.Pivot.x + lx * cos + lz * sin;
            var wz = p.Pivot.z - lx * sin + lz * cos;

            minX = Mathf.Min(minX, wx);
            maxX = Mathf.Max(maxX, wx);
            minZ = Mathf.Min(minZ, wz);
            maxZ = Mathf.Max(maxZ, wz);
        }

        return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
    }

    private static float NearestWallGap(in RoomPropPlacement p, in RoomPropModule m, in Rect room)
    {
        var f = FootprintOf(p, m);

        var gaps = new[]
        {
            f.xMin - room.xMin,
            room.xMax - f.xMax,
            f.yMin - room.yMin,
            room.yMax - f.yMax,
        };

        var best = gaps[0];
        for (var i = 1; i < gaps.Length; i++)
            best = Mathf.Min(best, gaps[i]);

        return best;
    }

    private static string Trim(string name) => name.Length <= 26 ? name : name.Substring(0, 26);
}
