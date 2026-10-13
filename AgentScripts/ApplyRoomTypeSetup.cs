using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Brings every room type up to the layout the prop pipeline expects: an authoring folder under
///     <c>Props_Per_Room</c> named for the room, and an explicit entry in <c>RoomSettings.asset</c>.
/// </summary>
/// <remarks>
///     <para>
///     WHY THIS IS A SCRIPT AND NOT A HAND EDIT. <c>RoomSettings.asset</c> holds the per-room-type configs as
///     a serialized array. Appending to it by editing YAML directly means hand-writing field names into a
///     generated asset, where a single wrong field name is silently ignored on import rather than reported —
///     the file still loads and the config still reads as absent. Going through <see cref="RoomTypeConfig" />
///     in C# makes the compiler the check.
///     </para>
///     <para>
///     THE FOLDER NAME IS THE BINDING, SO IT IS TAKEN FROM THE ENUM AND NEVER TYPED. A palette reaches its
///     props through <c>Props_Per_Room/&lt;RoomType&gt;</c>, matched by exact string equality against the enum
///     value's own name. Measured: a folder spelled <c>DIning</c> resolves for <c>Dining</c> never, and
///     nothing anywhere reports it — the folder simply looks empty to the tool that reads it, while looking
///     populated to a human in the Project window. Deriving the name from <c>typeof(RoomType)</c> is what
///     makes that class of typo impossible rather than merely discouraged.
///     </para>
///     <para>
///     ADD-ONLY, in the same spirit as <see cref="RoomSettings.MergeMissingRules" />. An existing config is
///     never rewritten and an existing folder is never touched, so this is safe to re-run.
///     </para>
/// </remarks>
public static class ApplyRoomTypeSetup
{
    private const string RoomSettingsPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";

    private const string PropsPerRoom = "Assets/02_Shared/Prefabs/Props_Per_Room";

    /// <summary>Known mis-spellings to migrate, keyed by the wrong name and valued by the right one.</summary>
    /// <remarks>
    ///     <para>
    ///     A CASE-ONLY MIGRATION, and it is COSMETIC rather than a repair — which is worth stating because the
    ///     opposite is the natural assumption. Unity's <c>AssetDatabase</c> is case-INSENSITIVE: measured,
    ///     <c>Dining</c>, <c>DIning</c>, <c>dining</c> and <c>DINing</c> all report <c>IsValidFolder = true</c>
    ///     and all resolve to the same GUID, so a palette asking for <c>Props_Per_Room/Dining</c> has always
    ///     found the folder spelled <c>DIning</c>. Nothing was ever broken by it.
    ///     </para>
    ///     <para>
    ///     It is still worth correcting, for two reasons that are not about resolution. It cannot be done
    ///     through <see cref="AssetDatabase.MoveAsset" /> at all — the destination "already exists" because
    ///     the database folds case, so the move aborts — which means the wrong spelling silently defeats the
    ///     tool a maintainer would reach for. And the stray capital reads as a deliberate distinction next to
    ///     a real <c>Dining</c> room type, which is exactly the kind of ambiguity that costs someone an hour.
    ///     </para>
    /// </remarks>
    private static readonly Dictionary<string, string> FolderRenames = new()
    {
        ["DIning"] = "Dining",
    };

    public static string Run()
    {
        var sb = new StringBuilder(3072);

        sb.AppendLine("=== AUTHORING FOLDERS");
        RepairMisnamedFolders(sb);

        var missing = 0;
        var present = 0;
        var withPrefabs = 0;

        foreach (RoomType type in System.Enum.GetValues(typeof(RoomType)))
        {
            var path = $"{PropsPerRoom}/{type}";
            if (AssetDatabase.IsValidFolder(path))
            {
                present++;
                if (AssetDatabase.FindAssets("t:Prefab", new[] { path }).Length > 0)
                    withPrefabs++;
                continue;
            }

            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(PropsPerRoom, type.ToString())))
            {
                sb.AppendLine($"    {type,-18} FAILED to create");
                continue;
            }

            missing++;
            sb.AppendLine($"    {type,-18} created (empty — drop prefabs in and re-run CreateRoomPalettes)");
        }

        var total = System.Enum.GetValues(typeof(RoomType)).Length;
        sb.AppendLine($"    {total} room type(s): {present} already present, {missing} created, " +
                      $"{withPrefabs} holding prefabs");

        sb.AppendLine();
        sb.AppendLine("=== RoomSettings.asset");
        AppendRoomSettings(sb);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Renames a mis-spelled room folder onto its enum name, reporting anything it finds inside.
    /// </summary>
    /// <remarks>
    ///     <see cref="AssetDatabase.RenameAsset" /> rather than <c>MoveAsset</c>: a case-only rename is refused
    ///     by the move API, because the case-insensitive database reports the destination as already occupied
    ///     by the very folder being moved. Rename goes through the path the platform actually stores, and
    ///     keeps the folder's GUID, so any reference already pointing at it survives.
    /// </remarks>
    private static void RepairMisnamedFolders(StringBuilder sb)
    {
        foreach (var pair in FolderRenames)
        {
            // Every existence check available here folds case — AssetDatabase.IsValidFolder does, and so does
            // Directory.Exists on this filesystem — so both spellings report as present and a rename guarded
            // on "does the target exist" refuses itself. The ONLY thing that can tell them apart is the
            // spelling the parent directory actually stores, so that is what gets compared.
            var actual = FindActualSpelling(PropsPerRoom, pair.Key);
            if (actual == null)
                continue;

            if (string.Equals(actual, pair.Value, System.StringComparison.Ordinal))
                continue;

            var path = $"{PropsPerRoom}/{actual}";
            var contents = AssetDatabase.FindAssets("t:Prefab", new[] { path }).Length;

            var error = AssetDatabase.RenameAsset(path, pair.Value);
            sb.AppendLine(string.IsNullOrEmpty(error)
                ? $"    {actual} -> {pair.Value}  renamed (case only), {contents} prefab(s) carried over"
                : $"    {actual} -> {pair.Value}  FAILED: {error}");
        }
    }

    /// <summary>
    ///     The spelling a child folder is actually stored under, or null when there is no such child.
    /// </summary>
    private static string FindActualSpelling(string parent, string name)
    {
        foreach (var child in System.IO.Directory.GetDirectories(parent))
        {
            var leaf = System.IO.Path.GetFileName(child);
            if (string.Equals(leaf, name, System.StringComparison.OrdinalIgnoreCase))
                return leaf;
        }

        return null;
    }

    /// <summary>
    ///     The appended room types, in enum order, each with the flags
    ///     <see cref="RoomTypeConfig.DefaultFor" /> gives it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     NONE of these five may host the front door or merge into an open-plan area. A holding cell, a
    ///     storage bay, a workshop, a dispensary and a chapel are all rooms with a door of their own, and a
    ///     chapel that merged into a hallway would lose the one thing that makes it read as a chapel.
    ///     </para>
    ///     <para>
    ///     The floor bands are the generator's default 5-25%. They are left there deliberately: every one of
    ///     these is a room a building has ONE of, and the band only decides how the floor left over after
    ///     every minimum is shared out, so a tighter band here would fight the minimums rather than shape
    ///     the plan.
    ///     </para>
    /// </remarks>
    private static readonly (RoomType Type, bool AllowOpenPlan, bool BlockFrontDoor, int MinPct, int MaxPct)[]
        NewTypes =
        {
            (RoomType.Workshop,    false, true, 5, 25),
            (RoomType.StorageUnit, false, true, 5, 25),
            (RoomType.JailCell,    false, true, 5, 25),
            (RoomType.Pharmacy,    false, true, 5, 25),
            (RoomType.Chapel,      false, true, 5, 25),
        };

    /// <summary>
    ///     Appends a <see cref="RoomTypeConfig" /> for each appended type that has none.
    /// </summary>
    private static void AppendRoomSettings(StringBuilder sb)
    {
        var settings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath);
        if (settings == null)
        {
            sb.AppendLine($"    no RoomSettings at {RoomSettingsPath}");
            return;
        }

        var existing = new List<RoomTypeConfig>(
            settings.RoomTypes ?? System.Array.Empty<RoomTypeConfig>());

        var added = 0;
        foreach (var (type, allowOpenPlan, blockFrontDoor, minPct, maxPct) in NewTypes)
        {
            var found = false;
            foreach (var cfg in existing)
                if (cfg.Type == type)
                    found = true;

            if (found)
            {
                sb.AppendLine($"    {type,-12} already configured, left alone");
                continue;
            }

            existing.Add(new RoomTypeConfig
            {
                Type = type,
                AllowOpenPlan = allowOpenPlan,
                BlockFrontDoor = blockFrontDoor,
                FloorPercentageMin = minPct,
                FloorPercentageMax = maxPct,

                // Left at 0 = "not authored", so MinTilesFor / MinTileSideFor fall through to the
                // per-type defaults instead of a zero being read as a deliberate request.
                MinTiles = 0,
                HostsFrontDoor = false,
                MinExternalWallCells = 0,
                MinTileSide = 0
            });

            added++;
            sb.AppendLine($"    {type,-12} added  openPlan={allowOpenPlan} blockFrontDoor={blockFrontDoor} " +
                          $"floor={minPct}-{maxPct}%");
        }

        if (added == 0)
        {
            sb.AppendLine($"    nothing to add, {existing.Count} config(s) present");
            return;
        }

        settings.RoomTypes = existing.ToArray();
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();

        sb.AppendLine($"    {existing.Count} config(s) total, {added} added");
        sb.AppendLine("    -> re-run SurveyRooms to see the new types report cfg=yes");
    }
}
