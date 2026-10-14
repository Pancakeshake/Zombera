// Checks the lounge spreads WITHOUT A SCENE: packs the real living-room palette into rooms of several sizes and
// asks, for every seat placed, whether it is actually looking at the television.
//
// WHY THE ANGLE AND NOT THE POSITION. "The spread is arranged around the screen" is a claim about which way each
// piece FACES, and a placement's yaw alone does not say that: a seat authored with its front on local -Z is
// turned a further 180 degrees, so the same yaw means opposite things for two prefabs in the same room. The check
// therefore re-derives the facing from the module's own flag and measures the angle to the screen — the same
// independent re-derivation the seating-rule suite uses, and the reason a facing error cannot hide behind a
// plausible-looking coordinate.
//
// Read-only. Writes artifacts/livingroom-lounge.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class VerifyLoungeSpreads
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/LivingRoom_RoomPropPalette.asset";

    /// <summary>Room sizes taken from the one-bedroom houses the audit reports.</summary>
    private static readonly Vector2[] Rooms =
    {
        new(5.8f, 5.8f),
        new(5.8f, 11.8f),
        new(5.8f, 8.8f),
        new(5.8f, 2.9f),
        new(2.9f, 2.9f),
    };

    public static string Run()
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"[VerifyLoungeSpreads] '{PalettePath}' did not load.";

        var catalog = palette.BuildModules();
        var report = new StringBuilder(16384);

        report.AppendLine("LOUNGE SPREADS - real measured living-room props, no scene touched.");
        report.AppendLine("angle = between the seat's own FRONT and the direction to the table (0 is square on).");
        report.AppendLine();

        foreach (var room in Rooms)
        {
            report.AppendLine($"=== {room.x:F1} x {room.y:F1} m   " +
                              $"required=[{palette.requiredRoles}]  {catalog.Count} module(s)");

            for (var seed = 0; seed < 8; seed++)
            {
                var placed = new List<RoomPropPlacement>(16);

                if (!RoomPropPlacer.TryPack(Request(room, seed), catalog, palette.RequiredRoles,
                        palette.OptionalRoles, placed, out var reason))
                {
                    report.AppendLine($"    seed {seed}: REFUSED — {reason}");
                    continue;
                }

                report.AppendLine(Describe(placed, catalog, seed));
            }

            report.AppendLine();
        }

        report.AppendLine("spread names, from the placer's own log line per room:");
        for (var i = 0; i < RoomPropPlacer.LoungeSpreadCount; i++)
            report.AppendLine($"    {i} {RoomPropPlacer.LoungeSpreadName(i)}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/livingroom-lounge.txt", report.ToString());
        return $"wrote artifacts/livingroom-lounge.txt ({report.Length} chars)";
    }

    private static RoomPlacementRequest Request(Vector2 size, int seed) => new()
    {
        Interior = new Rect(0f, 0f, size.x, size.y),
        FloorY = 0f,
        ModuleGap = 0.10f,
        EndInset = 0.05f,
        FreestandingGap = 0.05f,
        WallBackGap = 0.002f,
        MaxAccessories = 2,
        DoorFrontClearance = 0.25f,
        DoorBand = 0.7f,
        Label = "lounge",
        Seed = seed,
        LoungeRole = RoomPropRole.Seating,
        LoungeFocusRole = RoomPropRole.Table,
    };

    private static string Describe(
        List<RoomPropPlacement> placed, List<RoomPropModule> catalog, int seed)
    {
        // The focus is the first Table, which is what the television stands on.
        var focus = default(RoomPropPlacement);
        var focusModule = default(RoomPropModule);
        var found = false;

        foreach (var p in placed)
        {
            var m = ModuleOf(catalog, p);
            if (!m.IsValid || m.Role != RoomPropRole.Table)
                continue;

            focus = p;
            focusModule = m;
            found = true;
            break;
        }

        if (!found)
            return $"    seed {seed}: no table, so nothing to face";

        var focusCentre = Centre(focus, focusModule);
        var seats = new List<string>(4);
        var worst = 0f;

        foreach (var p in placed)
        {
            var m = ModuleOf(catalog, p);
            if (!m.IsValid || m.Role != RoomPropRole.Seating)
                continue;

            var seatCentre = Centre(p, m);
            var toScreen = new Vector2(focusCentre.x - seatCentre.x, focusCentre.z - seatCentre.z);
            var facing = Facing(p.Yaw, m.FrontIsNegativeZ);

            var angle = Vector2.Angle(facing, toScreen);
            worst = Mathf.Max(worst, angle);
            seats.Add($"{p.Prefab.Replace(" Variant", string.Empty)}@{angle:F0}deg");
        }

        return $"    seed {seed}: {seats.Count} seat(s)  worst={worst:F0}deg  " +
               $"{string.Join(", ", seats)}";
    }

    private static Vector3 Centre(in RoomPropPlacement p, in RoomPropModule m)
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

        return new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
    }

    /// <summary>A prop's facing on the floor plane, re-derived from its own front datum.</summary>
    private static Vector2 Facing(float yaw, bool frontIsNegativeZ)
    {
        var rotation = Quaternion.Euler(0f, yaw, 0f);
        var forward = rotation * (frontIsNegativeZ ? Vector3.back : Vector3.forward);
        return new Vector2(forward.x, forward.z);
    }

    private static RoomPropModule ModuleOf(List<RoomPropModule> catalog, in RoomPropPlacement p)
    {
        for (var i = 0; i < catalog.Count; i++)
            if (string.Equals(catalog[i].Prefab, p.Prefab, System.StringComparison.Ordinal))
                return catalog[i];

        return default;
    }
}
