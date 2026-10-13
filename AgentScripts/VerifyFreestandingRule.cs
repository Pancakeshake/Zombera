using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Pure-logic verification of the seating rule: furniture on the floor with its back to a wall, except the
///     free-standing roles.
/// </summary>
/// <remarks>
///     <para>
///     NO SCENE, NO ASSETS, NO INSTANTIATION. Every check builds a synthetic catalog and request and reads the
///     placer's own output, so it can run whatever the editor has open — which matters here because the test
///     runner refuses to start on a dirty scene and the Prop Studio workbench is normally dirty, so a
///     scene-based check is unavailable exactly when the work is in progress.
///     </para>
///     <para>
///     IT ASSERTS ON THE GEOMETRY, NOT THE PIVOT. A pivot stays inside a room while the prop's body is through
///     the wall, and stays centred while the body is off-centre, so every expectation below is the measured
///     run x depth rectangle rotated by the yaw — the same derivation the placer's own clash budget uses.
///     </para>
/// </remarks>
public static class VerifyFreestandingRule
{
    private const float Tolerance = 0.002f;

    /// <summary>A wall-backed fixture, the shape of a bath: 1.7 m of run, 0.7 m deep, centred on its pivot.</summary>
    private static RoomPropModule WallFixture(string name, RoomPropRole role, float run, float depth) =>
        new(name, role, run, depth, depth * 0.5f, 0f, true, 0f, null,
            -run * 0.5f, run * 0.5f, -depth * 0.5f, depth * 0.5f, false, false);

    /// <summary>A free-standing piece: a lounge, flagged by its role's default.</summary>
    private static RoomPropModule FreeFixture(string name, RoomPropRole role, float run, float depth) =>
        new(name, role, run, depth, depth * 0.5f, 0f, false, 0f, null,
            -run * 0.5f, run * 0.5f, -depth * 0.5f, depth * 0.5f, false, true);

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var failures = 0;

        CheckWallFixturesStillSeatOnWalls(sb, ref failures);
        CheckDiningTableStandsClearOfEveryWall(sb, ref failures);
        CheckDiningChairsSurroundTheirTable(sb, ref failures);
        CheckIslandStandsClearOfEveryWall(sb, ref failures);
        CheckLoungeIsFlagDrivenNotNameDriven(sb, ref failures);
        CheckGeometryIsCentredNotThePivot(sb, ref failures);
        CheckSeatCountNeverExceedsTheRun(sb, ref failures);

        sb.AppendLine();
        sb.AppendLine(failures == 0
            ? "PASS - every seating-rule check holds."
            : $"FAIL - {failures} check(s) did not hold.");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     The rule's main clause, as a regression guard: a wall role is still seated on a wall at floor level.
    /// </summary>
    private static void CheckWallFixturesStillSeatOnWalls(StringBuilder sb, ref int failures)
    {
        sb.AppendLine("WALL ROLES - a bath and a toilet must still be on a wall, on the floor.");

        var catalog = new List<RoomPropModule>
        {
            WallFixture("Bath01", RoomPropRole.Bathing, 1.70f, 0.70f),
            WallFixture("Toilet01", RoomPropRole.Sanitary, 0.40f, 0.70f),
        };

        var into = Pack(catalog, new[] { RoomPropRole.Bathing, RoomPropRole.Sanitary }, null, NewRequest(3.0f, 6.0f));

        if (into.Count != 2)
        {
            Fail(sb, ref failures, $"expected 2 props, got {into.Count}");
            return;
        }

        foreach (var p in into)
        {
            var gap = NearestWallGap(p, Find(catalog, p.Prefab), RoomRect);
            sb.AppendLine($"    {p.Prefab,-10} floorY={p.Pivot.y:F3}  nearestWallGap={gap:F3}");

            if (Mathf.Abs(p.Pivot.y) > Tolerance)
                Fail(sb, ref failures, $"{p.Prefab} is not on the floor (y={p.Pivot.y:F3})");

            if (gap < -Tolerance || gap > 0.060f)
                Fail(sb, ref failures, $"{p.Prefab} is not against a wall (gap {gap:F3})");
        }
    }

    /// <summary>A dining table is an exception by REQUEST — it is the anchor a seat group is arranged around.</summary>
    private static void CheckDiningTableStandsClearOfEveryWall(StringBuilder sb, ref int failures)
    {
        sb.AppendLine();
        sb.AppendLine("DINING TABLE - the anchor of a seat group owns no wall, and is centred on the floor.");

        var table = new RoomPropModule("Table11", RoomPropRole.Table, 1.90f, 0.90f, 0.45f, 0f, true, 0f, null,
            -0.95f, 0.95f, -0.45f, 0.45f, false, false);

        var catalog = new List<RoomPropModule> { table };
        var request = NewRequest(5.9f, 5.8f);
        request.SeatRole = RoomPropRole.Seating;
        request.SeatAnchorRole = RoomPropRole.Table;

        var into = Pack(catalog, new[] { RoomPropRole.Table }, null, request);

        if (into.Count != 1)
        {
            Fail(sb, ref failures, $"expected the table to be placed, got {into.Count} prop(s)");
            return;
        }

        var placed = into[0];
        var footprint = FootprintOf(placed, table);
        var gap = NearestWallGap(placed, table, RoomRect);

        sb.AppendLine($"    pivot=({placed.Pivot.x:F3}, {placed.Pivot.y:F3}, {placed.Pivot.z:F3})  " +
                      $"yaw={placed.Yaw:F1}  centre=({footprint.center.x:F3}, {footprint.center.y:F3})  " +
                      $"nearestWallGap={gap:F3}");

        if (Mathf.Abs(placed.Pivot.y) > Tolerance)
            Fail(sb, ref failures, $"the table is not on the floor (y={placed.Pivot.y:F3})");

        // 5.9 x 5.8 m room, so the floor centre is (2.95, 2.90).
        if (Mathf.Abs(footprint.center.x - 2.95f) > Tolerance || Mathf.Abs(footprint.center.y - 2.90f) > Tolerance)
            Fail(sb, ref failures,
                $"the table's geometry is not centred: ({footprint.center.x:F3}, {footprint.center.y:F3})");

        if (gap < 1.0f)
            Fail(sb, ref failures, $"the table is still against a wall (gap {gap:F3})");
    }

    /// <summary>The chairs are the other half of the dining exception: arranged around the table, not on a wall.</summary>
    private static void CheckDiningChairsSurroundTheirTable(StringBuilder sb, ref int failures)
    {
        sb.AppendLine();
        sb.AppendLine("DINING CHAIRS - filled around the table, facing it, and clear of the walls.");

        var table = new RoomPropModule("Table11", RoomPropRole.Table, 1.90f, 0.90f, 0.45f, 0f, true, 0f, null,
            -0.95f, 0.95f, -0.45f, 0.45f, false, false);
        var chair = FreeFixture("Chair04", RoomPropRole.Seating, 0.50f, 0.50f);

        var catalog = new List<RoomPropModule> { table, chair };
        var request = NewRequest(5.9f, 5.8f);
        request.SeatRole = RoomPropRole.Seating;
        request.SeatAnchorRole = RoomPropRole.Table;

        var into = Pack(catalog, new[] { RoomPropRole.Table }, null, request);
        var chairs = 0;
        var onWalls = 0;

        foreach (var p in into)
        {
            if (p.Role != RoomPropRole.Seating)
                continue;

            chairs++;
            var gap = NearestWallGap(p, chair, RoomRect);
            if (gap <= 0.060f)
            {
                onWalls++;
                sb.AppendLine($"    {p.Prefab} at ({p.Pivot.x:F3}, {p.Pivot.z:F3}) is only {gap:F3} off a wall");
            }
        }

        var perSide = RoomPropPlacer.SeatsPerSide(1.90f, 0.50f, 0.10f);
        sb.AppendLine($"    table={into.Count - chairs}  chairs={chairs}  chairsAgainstAWall={onWalls}" +
                      $"  (a 1.90 m table with 0.50 m chairs takes {perSide} per side)");

        if (chairs < 4)
            Fail(sb, ref failures, $"only {chairs} chair(s) were arranged around the table");

        if (onWalls > 0)
            Fail(sb, ref failures, $"{onWalls} chair(s) were pushed onto a wall");
    }

    /// <summary>An island is free-standing by ROLE, with no group involved at all.</summary>
    private static void CheckIslandStandsClearOfEveryWall(StringBuilder sb, ref int failures)
    {
        sb.AppendLine();
        sb.AppendLine("KITCHEN ISLAND - free-standing by its own role, with no seat group in the request.");

        var island = FreeFixture("Island01", RoomPropRole.Island, 2.00f, 0.90f);
        var run = WallFixture("CabinetA01", RoomPropRole.Counter, 1.20f, 0.60f);

        var catalog = new List<RoomPropModule> { island, run };
        var into = Pack(catalog, new[] { RoomPropRole.Counter, RoomPropRole.Island }, null, NewRequest(5.9f, 5.9f));

        if (into.Count != 2)
        {
            Fail(sb, ref failures, $"expected a counter and an island, got {into.Count} prop(s)");
            return;
        }

        foreach (var p in into)
        {
            var module = Find(catalog, p.Prefab);
            var gap = NearestWallGap(p, module, RoomRect);
            sb.AppendLine($"    {p.Prefab,-12} yaw={p.Yaw,5:F1}  nearestWallGap={gap:F3}");

            if (p.Prefab == "Island01")
            {
                if (Mathf.Abs(p.Pivot.y) > Tolerance)
                    Fail(sb, ref failures, $"the island is not on the floor (y={p.Pivot.y:F3})");
                if (gap < 0.5f)
                    Fail(sb, ref failures, $"the island is against a wall (gap {gap:F3})");
            }
            else if (gap < -Tolerance || gap > 0.060f)
            {
                Fail(sb, ref failures, $"the counter run is not against a wall (gap {gap:F3})");
            }
        }
    }

    /// <summary>
    ///     The flag is per ENTRY, not per role: a counter stool is Seating by name and belongs at a wall.
    /// </summary>
    private static void CheckLoungeIsFlagDrivenNotNameDriven(StringBuilder sb, ref int failures)
    {
        sb.AppendLine();
        sb.AppendLine("ROLE DEFAULT vs ENTRY FLAG - a Seating entry with the flag cleared stays on the wall.");

        var stool = new RoomPropModule("Stool01", RoomPropRole.Seating, 0.45f, 0.45f, 0.225f, 0f, true, 0f, null,
            -0.225f, 0.225f, -0.225f, 0.225f, false, false);

        var catalog = new List<RoomPropModule> { stool };
        var into = Pack(catalog, new[] { RoomPropRole.Seating }, null, NewRequest(3.0f, 3.0f));

        if (into.Count != 1)
        {
            Fail(sb, ref failures, $"expected the stool to be placed, got {into.Count} prop(s)");
            return;
        }

        var gap = NearestWallGap(into[0], stool, RoomRect);
        sb.AppendLine($"    Stool01 floorY={into[0].Pivot.y:F3}  nearestWallGap={gap:F3}");

        if (gap < -Tolerance || gap > 0.060f)
            Fail(sb, ref failures,
                $"a Seating entry with freestanding cleared did not stay on a wall (gap {gap:F3})");
    }

    /// <summary>
    ///     A free-standing prop's GEOMETRY is centred, not its pivot.
    /// </summary>
    /// <remarks>
    ///     A pivot sits wherever its author put it — measured in this project, <c>BathTub06</c>'s is 0.512 m
    ///     from one edge and 0.688 m from the other — so centring the PIVOT puts the piece off centre by half
    ///     that difference while every clearance check still reads clean. Only the geometry catches it.
    /// </remarks>
    private static void CheckGeometryIsCentredNotThePivot(StringBuilder sb, ref int failures)
    {
        sb.AppendLine();
        sb.AppendLine("PIVOT vs GEOMETRY - a lopsided piece must still centre its BODY on the floor.");

        // 0.20 m behind and 0.60 m ahead on the run, so a centred pivot is 0.20 m out.
        var bench = new RoomPropModule("Bench01", RoomPropRole.Island, 0.80f, 0.60f, 0.10f, 0f, true, 0f, null,
            -0.20f, 0.60f, -0.10f, 0.50f, false, true);

        var catalog = new List<RoomPropModule> { bench };
        var into = Pack(catalog, new[] { RoomPropRole.Island }, null, NewRequest(6.0f, 4.0f));

        if (into.Count != 1)
        {
            Fail(sb, ref failures, $"expected the bench to be placed, got {into.Count} prop(s)");
            return;
        }

        var f = FootprintOf(into[0], bench);
        sb.AppendLine($"    geometry span x=[{f.xMin:F3}..{f.xMax:F3}] z=[{f.yMin:F3}..{f.yMax:F3}]  " +
                      $"centre=({f.center.x:F3}, {f.center.y:F3})  room centre=(3.000, 2.000)");

        if (Mathf.Abs(f.center.x - 3f) > Tolerance || Mathf.Abs(f.center.y - 2f) > Tolerance)
            Fail(sb, ref failures,
                $"the geometry is not centred: ({f.center.x:F3}, {f.center.y:F3}) — the pivot was centred");
    }

    /// <summary>
    ///     The seat count may never ask for chairs the run cannot hold at the gap.
    /// </summary>
    /// <remarks>
    ///     THE OLD RULE BROKE THIS IDENTITY, which is why chairs were dropped: it counted from the table alone
    ///     and then spread the seats evenly, so the count and the packing disagreed. Whatever the new count
    ///     returns must fit by construction, or the same silent dropping comes back.
    /// </remarks>
    private static void CheckSeatCountNeverExceedsTheRun(StringBuilder sb, ref int failures)
    {
        const float Chair = 0.496f;
        const float Gap = 0.10f;

        sb.AppendLine();
        sb.AppendLine("SEAT COUNT - n chairs need n*chair + (n-1)*gap of run; the count must never exceed it.");

        foreach (var run in new[] { 0.40f, 0.80f, 1.00f, 1.198f, 1.45f, 1.80f, 1.90f, 2.40f, 4.00f })
        {
            var perSide = RoomPropPlacer.SeatsPerSide(run, Chair, Gap);
            var span = perSide == 0 ? 0f : perSide * Chair + (perSide - 1) * Gap;

            sb.AppendLine($"    run {run,6:F3} -> {perSide} per side, needing {span,6:F3} m");

            if (perSide > 0 && span > run + Tolerance)
                Fail(sb, ref failures, $"a {run:F3} m run was asked for {perSide} chair(s) needing {span:F3} m");

            if (perSide == 0 && run >= Chair)
                Fail(sb, ref failures, $"a {run:F3} m run refused a chair it could hold");
        }
    }

    // ── Harness ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The room every check is measured in, in room-local XZ with the origin at the corner.</summary>
    private static Rect RoomRect;

    private static RoomPlacementRequest NewRequest(float width, float depth)
    {
        RoomRect = new Rect(0f, 0f, width, depth);

        return new RoomPlacementRequest
        {
            Interior = RoomRect,
            FloorY = 0f,
            ModuleGap = 0.10f,
            EndInset = 0.05f,
            FreestandingGap = 0.05f,
            WallBackGap = 0.02f,
            MaxAccessories = 2,
            Label = "check",
            Seed = 0,
        };
    }

    private static List<RoomPropPlacement> Pack(
        List<RoomPropModule> catalog, RoomPropRole[] required, RoomPropRole[] optional,
        RoomPlacementRequest request)
    {
        var into = new List<RoomPropPlacement>(8);
        var ok = RoomPropPlacer.TryPack(request, catalog, required,
            optional ?? System.Array.Empty<RoomPropRole>(), into, out var reason);

        if (!ok)
            Debug.LogWarning($"[VerifyFreestandingRule] pack refused: {reason}");

        return into;
    }

    private static RoomPropModule Find(List<RoomPropModule> catalog, string prefab)
    {
        foreach (var m in catalog)
            if (string.Equals(m.Prefab, prefab, System.StringComparison.Ordinal))
                return m;

        return default;
    }

    /// <summary>
    ///     The room-local XZ rectangle a placement's GEOMETRY occupies — the measured run x depth box, rotated
    ///     by the yaw, exactly as the placer's own clash budget derives it.
    /// </summary>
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

    /// <summary>The smallest signed gap from a placement's geometry to any of the room's four walls.</summary>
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

    private static void Fail(StringBuilder sb, ref int failures, string message)
    {
        failures++;
        sb.AppendLine($"    FAIL  {message}");
    }
}
