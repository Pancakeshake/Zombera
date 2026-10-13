using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Writes the seating rule onto the shipped palettes: which entries STAND CLEAR OF THE WALL.
/// </summary>
/// <remarks>
///     <para>
///     A MIGRATION, RUN ONCE, BECAUSE THE FLAG IS NEW. <c>freestanding</c> is a fresh serialized field, so
///     every one of the 512 existing entries deserializes to <c>false</c> — the role default is applied when
///     an entry is first MEASURED, which is not a thing that happens to an entry that already exists. Without
///     this the rule would be implemented and inert.
///     </para>
///     <para>
///     IT SETS THE FLAG FROM THE ROLE and does not re-measure, except for the one palette whose entries are
///     genuinely incomplete. A re-measure of every palette to set one boolean would also churn 512 sets of
///     measured geometry, and geometry that is already right is not worth risking for a flag.
///     </para>
/// </remarks>
public static class ApplySeatingRule
{
    /// <summary>
    ///     Entries that keep the WALL placement despite a free-standing role, with the reason recorded at the
    ///     call site.
    /// </summary>
    /// <remarks>
    ///     A KITCHEN'S SEATING IS COUNTER SEATING. <c>Seating</c> is the rule's free-standing role because a
    ///     LOUNGE is arranged in the room, but the same role covers a stool or a chair at a kitchen counter,
    ///     which belongs at the run it serves. There is no group for it to belong to yet — a counter stool
    ///     wants the kitchen's run/slot model, which does not exist — so the conservative reading is kept:
    ///     wall-backed, exactly as it behaves today, rather than a lone chair centred in a 2x2 kitchen.
    /// </remarks>
    private static readonly Dictionary<string, RoomPropRole[]> s_wallRolesByRoom =
        new(System.StringComparer.OrdinalIgnoreCase)
        {
            { "Kitchen", new[] { RoomPropRole.Seating } },
        };

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var changed = 0;

        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette == null)
                continue;

            sb.AppendLine($"=== {palette.name}  ({palette.roomTypeName})");

            if (IsDining(palette))
                MeasureMissingEntries(sb, palette);

            changed += ApplyFlags(sb, palette);
            ApplyRoomShape(sb, palette);

            EditorUtility.SetDirty(palette);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        sb.AppendLine();
        sb.AppendLine($"entries changed: {changed}");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     The dining room is the one palette missing its anchor: 25 prefabs live in its folder and only the 11
    ///     chairs were ever measured in, so <c>Table</c> had no entry and a dining room could only ever be a
    ///     chair against a wall.
    /// </summary>
    private static bool IsDining(RoomPropPalette palette) =>
        string.Equals(palette.roomTypeName, "Dining", System.StringComparison.OrdinalIgnoreCase);

    private static void MeasureMissingEntries(StringBuilder sb, RoomPropPalette palette)
    {
        var before = palette.entries?.Count ?? 0;
        var problems = new List<string>(8);

        var measured = RoomPropMeasure.MeasureFolder(palette.roomPropFolder, palette.entries, problems);
        if (measured.Count == 0)
        {
            sb.AppendLine("    measure added nothing - see the problems below");
            foreach (var p in problems)
                sb.AppendLine($"      {p}");
            return;
        }

        palette.entries = measured;
        sb.AppendLine($"    measured {palette.roomPropFolder}: {before} -> {measured.Count} entries");

        foreach (var p in problems)
            sb.AppendLine($"      note: {p}");
    }

    /// <summary>Sets each entry's free-standing flag from its role, honouring the per-room wall overrides.</summary>
    private static int ApplyFlags(StringBuilder sb, RoomPropPalette palette)
    {
        if (palette.entries == null)
            return 0;

        s_wallRolesByRoom.TryGetValue(palette.roomTypeName ?? string.Empty, out var keepOnWalls);

        var changed = 0;
        var free = 0;

        for (var i = 0; i < palette.entries.Count; i++)
        {
            var entry = palette.entries[i];
            if (entry == null)
                continue;

            var wanted = RoomPropRoles.IsFreestandingByDefault(entry.role) &&
                         !KeepsWall(keepOnWalls, entry.role) &&
                         !entry.IsAccessory;

            if (entry.freestanding == wanted)
                continue;

            entry.freestanding = wanted;
            changed++;
        }

        for (var i = 0; i < palette.entries.Count; i++)
            if (palette.entries[i] != null && palette.entries[i].freestanding)
                free++;

        sb.AppendLine($"    freestanding entries: {free} of {palette.entries.Count}   " +
                      $"(changed {changed})" +
                      (keepOnWalls != null ? $"   kept on walls: {string.Join(",", keepOnWalls)}" : string.Empty));

        return changed;
    }

    private static bool KeepsWall(RoomPropRole[] roles, RoomPropRole role)
    {
        if (roles == null)
            return false;

        for (var i = 0; i < roles.Length; i++)
            if (roles[i] == role)
                return true;

        return false;
    }

    /// <summary>
    ///     Wires the room shapes the rule depends on: a dining room is a TABLE with its chairs arranged around
    ///     it, which is the only spelling of "dining table and chairs" the placer has.
    /// </summary>
    private static void ApplyRoomShape(StringBuilder sb, RoomPropPalette palette)
    {
        if (!IsDining(palette))
            return;

        var table = CountRole(palette, RoomPropRole.Table);
        if (table == 0)
        {
            sb.AppendLine("    NOT rewired: no Table entry, so there is no anchor to arrange chairs around.");
            return;
        }

        palette.requiredRoles = "Table";
        palette.optionalRoles = string.Empty;
        palette.seatRole = "Seating";
        palette.seatAnchorRole = "Table";

        sb.AppendLine($"    wired: required=Table ({table} entries)  seatRole=Seating  seatAnchorRole=Table");
    }

    private static int CountRole(RoomPropPalette palette, RoomPropRole role)
    {
        var count = 0;
        if (palette.entries == null)
            return 0;

        for (var i = 0; i < palette.entries.Count; i++)
            if (palette.entries[i] != null && palette.entries[i].role == role && palette.entries[i].IsUsable)
                count++;

        return count;
    }
}
