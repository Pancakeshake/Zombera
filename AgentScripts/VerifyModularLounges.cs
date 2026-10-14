// Checks the MODULAR lounge two ways, without opening a scene.
//
// PART A — THE JOINT AUDIT. The placer derives each socket's position from the palette's measurements rather than
// loading the prefab. That is only sound if the derivation agrees with what the authoring tool actually wrote, so
// this re-derives the same numbers INDEPENDENTLY and measures the distance to the socket on the asset. A placer
// that agrees with itself is not evidence; this is the outside check.
//
// PART B — THE ASSEMBLY SWEEP. Packs the real living-room palette into rooms of several sizes and seeds, then for
// every piece of the modular kit asks two things the placement itself cannot fake: whether it is actually JOINED
// to a piece already in the lounge (minimum socket-to-socket distance, which must be ~0), and whether every seat
// is looking at the television.
//
// Read-only. Writes artifacts/modular-lounge.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Editor;

public static class VerifyModularLounges
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/LivingRoom_RoomPropPalette.asset";

    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

    /// <summary>The kit's name prefixes, which are also how this script knows a piece is modular.</summary>
    private static readonly string[] KitPrefixes =
    {
        "Left_End", "Right_End", "RunPiece", "Left_Corner", "Right_Corner", "Ottoman",
    };

    private static readonly string[] SocketNames =
    {
        PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight, PropSnapSockets.SocketBack,
        PropSnapSockets.SocketFrontLeft, PropSnapSockets.SocketFrontRight,
    };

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
            return $"[VerifyModularLounges] '{PalettePath}' did not load.";

        var catalog = palette.BuildModules();
        var report = new StringBuilder(32768);

        JointAudit(catalog, report);
        report.AppendLine();
        Sweep(palette, catalog, report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/modular-lounge.txt", report.ToString());
        return $"wrote artifacts/modular-lounge.txt ({report.Length} chars)";
    }

    // ---------------------------------------------------------------- PART A

    private static void JointAudit(List<RoomPropModule> catalog, StringBuilder report)
    {
        report.AppendLine("=== JOINT AUDIT — the placer's derived joint against the socket written on the prefab");
        report.AppendLine("    the derivation is (max|min along run, -belowPivot, maxDepth): LEFT is the MAX end facing +X,");
        report.AppendLine("    because the Left/Right sockets were EXCHANGED on both ranges. Re-done here by hand.");
        report.AppendLine();

        var worst = 0f;
        var pieces = 0;
        var rows = new StringBuilder(4096);

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);
            var module = ModuleOf(catalog, name);
            if (!module.IsValid)
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var row = new StringBuilder(256);
            if (!AuditPiece(prefab.transform, module, row, ref worst))
                continue;

            pieces++;
            rows.Append(row);
        }

        report.AppendLine($"  {pieces} kit piece(s) audited; worst delta {worst * 1000f:F3} mm.");
        report.AppendLine(worst > 0.001f
            ? "  !! A joint is more than a millimetre from where the placer thinks it is — every run built from it is off by that much."
            : "  OK — every derived joint sits on the socket to within a millimetre.");
        report.AppendLine();
        report.Append(rows);
    }

    /// <summary>Compares all five derived joints of one prefab against the sockets it carries.</summary>
    private static bool AuditPiece(Transform root, in RoomPropModule m, StringBuilder row, ref float worst)
    {
        var floor = -m.BelowPivot;
        var centre = (m.MinAlongRun + m.MaxAlongRun) * 0.5f;

        var derived = new[]
        {
            new Vector3(m.MaxAlongRun, floor, m.MaxDepth),   // Left       — at the MAX end, facing +X
            new Vector3(m.MinAlongRun, floor, m.MaxDepth),   // Right      — at the MIN end, facing -X
            new Vector3(centre, floor, m.MaxDepth),          // Back       — mid-X on the back plane
            new Vector3(m.MaxAlongRun, floor, m.MinDepth),   // FrontLeft  — follows Left's side
            new Vector3(m.MinAlongRun, floor, m.MinDepth),   // FrontRight — follows Right's side
        };

        var header = false;
        var found = 0;

        for (var i = 0; i < SocketNames.Length; i++)
        {
            var socket = PropSnapSockets.FindSocket(root, SocketNames[i]);
            if (socket == null)
                continue;

            found++;
            var delta = (socket.localPosition - derived[i]).magnitude;
            worst = Mathf.Max(worst, delta);

            if (delta <= 0.001f)
                continue;

            if (!header)
            {
                row.Append("  ").Append(root.name).AppendLine();
                header = true;
            }

            row.AppendLine($"      {SocketNames[i],-22} derived ({derived[i].x:F4},{derived[i].y:F4},{derived[i].z:F4})" +
                           $"  actual ({socket.localPosition.x:F4},{socket.localPosition.y:F4},{socket.localPosition.z:F4})" +
                           $"  delta {delta * 1000f:F2} mm");
        }

        return found > 0;
    }

    // ---------------------------------------------------------------- PART B

    private static void Sweep(RoomPropPalette palette, List<RoomPropModule> catalog, StringBuilder report)
    {
        report.AppendLine("=== ASSEMBLY SWEEP — real measured props, packed into real room sizes");
        report.AppendLine("    joined = worst socket-to-socket distance from this piece to one already in the lounge");
        report.AppendLine("             (0 for a joined piece; the ottoman is pulled up in front of the run, not joined)");
        report.AppendLine("    angle  = between the seat's own FRONT and the direction to the table; 0 is square on");
        report.AppendLine("    the placer's OWN log lines are in the Unity console — subscribinging to logMessageReceived");
        report.AppendLine("    here wedged the editor past the 30 s cap, so they are read from Editor.log instead.");
        report.AppendLine();

        for (var room = 0; room < Rooms.Length; room++)
        {
            report.AppendLine($"--- {Rooms[room].x:F1} x {Rooms[room].y:F1} m");

            for (var seed = 0; seed < 8; seed++)
            {
                var placed = new List<RoomPropPlacement>(16);

                if (!RoomPropPlacer.TryPack(Request(palette, Rooms[room], seed), catalog, palette.RequiredRoles,
                        palette.OptionalRoles, placed, out var reason))
                {
                    report.AppendLine($"    seed {seed}: REFUSED — {reason}");
                    continue;
                }

                report.AppendLine(Describe(placed, catalog, seed));
                report.AppendLine(Cushions(placed, palette));

                if (RoomPropPlacer.LastModularFailure != null)
                    report.AppendLine($"        abandoned: {RoomPropPlacer.LastModularFailure}");
            }

            report.AppendLine();
        }

        report.AppendLine("shapes, from the placer's own names:");
        for (var i = 0; i < RoomPropPlacer.ModularShapeCount; i++)
            report.AppendLine($"    {i} {RoomPropPlacer.ModularShapeName(i)}");
    }

    /// <summary>
    ///     Reports which LOUNGE GROUP each seat landed in, and the single cushion that group implies.
    /// </summary>
    /// <remarks>
    ///     THE POINT OF THE GROUP IS THAT ONE LOUNGE WEARS ONE CUSHION. So this checks the two things that can go
    ///     wrong with it and neither of which the placement itself can show: that the seats of a lounge really do
    ///     share a group, and that the group did not leak onto a seat outside the lounge.
    /// </remarks>
    private static string Cushions(List<RoomPropPlacement> placed, RoomPropPalette palette)
    {
        var groups = new Dictionary<int, List<string>>();

        foreach (var p in placed)
        {
            if (p.Group == 0)
                continue;

            if (!groups.TryGetValue(p.Group, out var list))
            {
                list = new List<string>(4);
                groups[p.Group] = list;
            }

            list.Add(p.Prefab);
        }

        if (groups.Count == 0)
            return "        cushions: no lounge group — every seat dresses from its own position";

        var names = new List<string>(64);
        if (palette.entries != null)
            foreach (var entry in palette.entries)
                if (entry != null && entry.prefabName != null &&
                    entry.prefabName.StartsWith("Cushion", System.StringComparison.Ordinal))
                    names.Add(entry.prefabName);

        names.Sort(System.StringComparer.Ordinal);

        var text = new StringBuilder(256);
        foreach (var group in groups)
        {
            var pick = names.Count == 0
                ? "(no cushion entries in the palette)"
                : names[(group.Key & 0x7FFFFFFF) % names.Count];

            text.Append($"        cushions: group {group.Key}, {group.Value.Count} seat(s), " +
                        $"ALL wearing '{pick}'  [{string.Join(", ", group.Value)}]");
        }

        return text.ToString();
    }

    private static string Describe(List<RoomPropPlacement> placed, List<RoomPropModule> catalog, int seed)
    {
        var table = -1;
        for (var i = 0; i < placed.Count && table < 0; i++)
        {
            var m = ModuleOf(catalog, placed[i]);
            if (m.IsValid && m.Role == RoomPropRole.Table)
                table = i;
        }

        if (table < 0)
            return $"    seed {seed}: no table, so nothing to face";

        var focusCentre = Centre(placed[table], ModuleOf(catalog, placed[table]));
        var kit = new List<int>(8);
        var seats = 0;
        var worstAngle = 0f;

        for (var i = 0; i < placed.Count; i++)
        {
            var m = ModuleOf(catalog, placed[i]);
            if (!m.IsValid || m.Role != RoomPropRole.Seating)
                continue;

            seats++;
            worstAngle = Mathf.Max(worstAngle, AngleTo(placed[i], m, focusCentre));

            if (IsKit(m.Prefab))
                kit.Add(i);
        }

        // A FAILED MODULAR DRAW IS THE DISCRIMINATOR, and it is the only reliable one: a spread never calls the
        // assembler, so the field stays null for a spread AND for an assembly, but it is set for a modular draw
        // that was abandoned. The kit pieces themselves cannot tell the two apart — which is exactly the defect
        // this sweep now looks for, since a spread holding kit pieces used to be read as an assembled lounge.
        if (RoomPropPlacer.LastModularFailure != null || kit.Count == 0)
        {
            var leaked = kit.Count > 0
                ? $"  !! SPREAD CONTAINS {kit.Count} MODULAR PIECE(S): " +
                  string.Join(", ", KitNames(placed, catalog))
                : string.Empty;

            return $"    seed {seed}: spread, {seats} loose seat(s)  worst={worstAngle:F0}deg  " +
                   $"{Colours(placed, catalog)}{leaked}";
        }

        var parts = new List<string>(kit.Count);
        for (var k = 0; k < kit.Count; k++)
            parts.Add($"{Short(catalog, placed[kit[k]])}/{JointGap(placed, catalog, kit, k):F1}mm");

        return $"    seed {seed}: ASSEMBLED {kit.Count} piece(s)  seats={seats}  worst={worstAngle:F0}deg  " +
               $"{Shape(kit, catalog, placed)}{Colours(placed, catalog)}| {string.Join(" ", parts)}";
    }

    /// <summary>The kit pieces in a placement list, by name, so a leak can say WHICH pieces escaped.</summary>
    private static List<string> KitNames(List<RoomPropPlacement> placed, List<RoomPropModule> catalog)
    {
        var names = new List<string>(4);

        for (var i = 0; i < placed.Count; i++)
        {
            var m = ModuleOf(catalog, placed[i]);
            if (m.IsValid && m.Role == RoomPropRole.Seating && IsKit(m.Prefab))
                names.Add(Short(catalog, placed[i]));
        }

        return names;
    }

    /// <summary>
    ///     Every DISTINCT colour among the room's seating, and a flag when there is more than one.
    /// </summary>
    /// <remarks>
    ///     THIS IS THE CHECK THE FIT TESTS CANNOT MAKE. A lounge assembled from two colours is inside the room,
    ///     clear of the doorway and touching nothing — every clearance in the pack passes and the room is still
    ///     wrong in the way a person notices first. Re-derived here from the names rather than read back from
    ///     the placer's own choice.
    /// </remarks>
    private static string Colours(List<RoomPropPlacement> placed, List<RoomPropModule> catalog)
    {
        var seen = new List<string>(4);

        for (var i = 0; i < placed.Count; i++)
        {
            var m = ModuleOf(catalog, placed[i]);
            if (!m.IsValid || m.Role != RoomPropRole.Seating)
                continue;

            var colour = ColourOf(m.Prefab);
            if (colour.Length > 0 && !seen.Contains(colour))
                seen.Add(colour);
        }

        if (seen.Count == 0)
            return string.Empty;

        return seen.Count > 1
            ? $"COLOURS MIXED [{string.Join("+", seen)}] "
            : $"{seen[0]} ";
    }

    /// <summary>The colour token, read as the word after the <c>NNNxNNNxNNN</c> size.</summary>
    private static string ColourOf(string name)
    {
        var tokens = name.Split('_');

        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var parts = tokens[i].Split('x');
            if (parts.Length == 3 && int.TryParse(parts[0], out _) && int.TryParse(parts[1], out _))
                return tokens[i + 1];
        }

        return string.Empty;
    }

    /// <summary>The worst distance from this kit piece to any kit piece placed before it, over every socket.</summary>
    private static float JointGap(
        List<RoomPropPlacement> placed, List<RoomPropModule> catalog, List<int> kit, int k)
    {
        if (k == 0)
            return 0f;

        var mine = SocketPoints(placed[kit[k]], ModuleOf(catalog, placed[kit[k]]));
        var best = float.MaxValue;

        for (var j = 0; j < k; j++)
        {
            var theirs = SocketPoints(placed[kit[j]], ModuleOf(catalog, placed[kit[j]]));
            for (var a = 0; a < mine.Count; a++)
                for (var b = 0; b < theirs.Count; b++)
                    best = Mathf.Min(best, Vector3.Distance(mine[a], theirs[b]));
        }

        return best;
    }

    private static List<Vector3> SocketPoints(in RoomPropPlacement p, in RoomPropModule m)
    {
        var floor = -m.BelowPivot;
        var centre = (m.MinAlongRun + m.MaxAlongRun) * 0.5f;
        var rot = Quaternion.Euler(0f, p.Yaw, 0f);

        return new List<Vector3>(4)
        {
            p.Pivot + rot * new Vector3(m.MinAlongRun, floor, m.MaxDepth),
            p.Pivot + rot * new Vector3(m.MaxAlongRun, floor, m.MaxDepth),
            p.Pivot + rot * new Vector3(centre, floor, m.MaxDepth),
            p.Pivot + rot * new Vector3(m.MinAlongRun, floor, m.MinDepth),
            p.Pivot + rot * new Vector3(m.MaxAlongRun, floor, m.MinDepth),
        };
    }

    /// <summary>What the run came out as, read off the piece names rather than from the placer's own claim.</summary>
    private static string Shape(List<int> kit, List<RoomPropModule> catalog, List<RoomPropPlacement> placed)
    {
        var ends = 0;
        var corners = 0;
        var runs = 0;
        var ottomans = 0;

        for (var k = 0; k < kit.Count; k++)
        {
            var name = placed[kit[k]].Prefab;
            if (name.StartsWith("RunPiece", System.StringComparison.Ordinal)) runs++;
            else if (name.Contains("Corner")) corners++;
            else if (name.Contains("End")) ends++;
            else if (name.StartsWith("Ottoman", System.StringComparison.Ordinal)) ottomans++;
        }

        var shape = corners >= 2 ? "U" : corners == 1 ? "chaise" : "run";
        return $"[{shape} ends={ends} runs={runs} corners={corners} ott={ottomans}] ";
    }

    private static string Short(List<RoomPropModule> catalog, in RoomPropPlacement p)
    {
        var m = ModuleOf(catalog, p);
        var name = m.IsValid ? m.Prefab : p.Prefab;
        var cut = name.IndexOf('_');
        return cut > 0 ? name.Substring(0, cut) : name;
    }

    private static bool IsKit(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;

        for (var i = 0; i < KitPrefixes.Length; i++)
            if (name.StartsWith(KitPrefixes[i], System.StringComparison.Ordinal))
                return true;

        return false;
    }

    private static float AngleTo(in RoomPropPlacement p, in RoomPropModule m, Vector3 focusCentre)
    {
        var seatCentre = Centre(p, m);
        var toScreen = new Vector2(focusCentre.x - seatCentre.x, focusCentre.z - seatCentre.z);
        var forward = Quaternion.Euler(0f, p.Yaw, 0f) * (m.FrontIsNegativeZ ? Vector3.back : Vector3.forward);

        return Vector2.Angle(new Vector2(forward.x, forward.z), toScreen);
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

    private static RoomPlacementRequest Request(RoomPropPalette palette, Vector2 size, int seed) => new()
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
        Seed = seed,
        CentredRoles = palette.centredRoles,
        CornerClearance = palette.cornerClearance,
        LoungeRole = RoomPropRole.Seating,
        LoungeFocusRole = RoomPropRole.Table,
    };

    private static RoomPropModule ModuleOf(List<RoomPropModule> catalog, in RoomPropPlacement p)
    {
        for (var i = 0; i < catalog.Count; i++)
            if (string.Equals(catalog[i].Prefab, p.Prefab, System.StringComparison.Ordinal))
                return catalog[i];

        return default;
    }

    private static RoomPropModule ModuleOf(List<RoomPropModule> catalog, string name)
    {
        for (var i = 0; i < catalog.Count; i++)
            if (string.Equals(catalog[i].Prefab, name, System.StringComparison.Ordinal))
                return catalog[i];

        return default;
    }
}
