using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Every room type the project defines, and how far each one actually gets: whether it has behavioural
///     settings, whether it has a prop palette, and whether that palette has content.
/// </summary>
/// <remarks>
///     <para>
///     THE ENUM IS NOT THE ANSWER TO "WHAT ROOMS DO WE HAVE". <see cref="RoomType" /> lists what the
///     generator may plan; a palette lists what can be FURNISHED, and the two are bound by string equality on
///     <c>RoomPropPalette.roomTypeName</c> — so a room type can exist, be planned into every building, and
///     still be dressed by nothing. Printing the enum alone would report every room and hide how many of
///     them are empty shells.
///     </para>
///     <para>
///     A PALETTE IS THE FIRST OF TWO FURNISHING STEPS, NOT THE LAST. Nothing in the generator reads a
///     palette. It stamps a hand-authored <c>RoomLayoutSet</c> from <c>RoomSettings.LayoutSets</c>, and falls
///     back to scattering <c>InteriorPropConfig</c> props when no layout fits. A palette is the input the
///     authoring tool packs a layout FROM. So "palette = yes" means a room CAN be dressed, and only a
///     registered layout means one IS — which is why the bathroom, the sole room with layouts, is the sole
///     room that currently comes out furnished in a generated building.
///     </para>
///     <para>
///     Read only. Every palette is loaded from the asset database; nothing is instantiated.
///     </para>
/// </remarks>
public static class SurveyRooms
{
    private const string RoomSettingsPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";

    /// <summary>Root of the hand-authored layout tree: one folder per room type, then one per size.</summary>
    private const string LayoutRoot = "Assets/02_Shared/Prefabs/Prop_Placement";

    /// <summary>Root of the per-room prop authoring tree: one folder per room type, named for the room.</summary>
    private const string PropsPerRoomRoot = "Assets/02_Shared/Prefabs/Props_Per_Room";

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var settings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath);

        // Palettes by roomTypeName, which is how the tools pair a palette to a room.
        var palettes = new Dictionary<string, RoomPropPalette>(System.StringComparer.Ordinal);
        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette != null && !string.IsNullOrEmpty(palette.roomTypeName))
                palettes[palette.roomTypeName] = palette;
        }

        var types = (RoomType[])System.Enum.GetValues(typeof(RoomType));

        // Registered hand-authored layouts, by room type. THIS is the column that says whether a room comes
        // out furnished: the generator stamps one of these, and reads no palette at all. The room a layout
        // belongs to is its own folder name under Prop_Placement — RoomLayoutSet carries no room type field,
        // which is why this is read off the path rather than off the component.
        var layouts = new Dictionary<string, int>(System.StringComparer.Ordinal);
        if (settings != null && settings.LayoutSets != null)
            foreach (var set in settings.LayoutSets)
            {
                if (set == null)
                    continue;

                var room = RoomTypeOfPath(AssetDatabase.GetAssetPath(set));
                if (string.IsNullOrEmpty(room))
                    continue;

                layouts.TryGetValue(room, out var count);
                layouts[room] = count + 1;
            }

        // The per-room authoring folders, read off the DISK rather than through the AssetDatabase.
        //
        // AssetDatabase.IsValidFolder is case-insensitive, so it cannot answer "is this folder spelled the
        // way the enum spells it" — measured, Props_Per_Room/Dining, /DIning and /dining all resolve to the
        // same GUID. Directory.GetDirectories returns the spelling the filesystem actually stores, which is
        // the only form that can disagree, and a disagreement is worth showing even though it does not break
        // palette resolution: it reads as a deliberate distinction from the real room type.
        var folderState = new Dictionary<string, (bool Present, bool Exact)>(System.StringComparer.Ordinal);
        if (System.IO.Directory.Exists(PropsPerRoomRoot))
            foreach (var dir in System.IO.Directory.GetDirectories(PropsPerRoomRoot))
            {
                var leaf = System.IO.Path.GetFileName(dir);

                // Matched case-insensitively, then judged case-sensitively.
                var exact = false;
                foreach (var type in types)
                    if (string.Equals(type.ToString(), leaf, System.StringComparison.Ordinal))
                        exact = true;

                folderState[leaf] = (true, exact);
            }

        var exactCount = 0;
        foreach (var pair in folderState)
            if (pair.Value.Exact)
                exactCount++;

        sb.AppendLine($"ROOM TYPES - {types.Length} defined in the RoomType enum, " +
                      $"{palettes.Count} with a prop palette, {layouts.Count} with a registered layout, " +
                      $"{exactCount}/{types.Length} with a correctly-named authoring folder.");
        sb.AppendLine();
        sb.AppendLine("room type            cfg  palette  props  layout  folder  roles required / optional");
        sb.AppendLine("                              (palette: yes = has props, empty = folder had none, - = no palette)");

        var configured = 0;
        var furnished = 0;

        foreach (var type in types)
        {
            var name = type.ToString();
            var hasConfig = settings != null && HasConfig(settings, type);
            if (hasConfig)
                configured++;

            layouts.TryGetValue(name, out var layoutCount);
            var layoutCell = layoutCount > 0 ? layoutCount.ToString() : " - ";

            // "ok" only when a folder exists AND is spelled the way this row is. A case-only mismatch shows
            // as "case" — it still resolves, so it is a warning rather than a fault.
            var folderCell = " - ";
            if (folderState.TryGetValue(name, out var state) && state.Present)
                folderCell = "ok";
            else
                foreach (var pair in folderState)
                    if (string.Equals(pair.Key, name, System.StringComparison.OrdinalIgnoreCase))
                        folderCell = "case";

            palettes.TryGetValue(name, out var palette);

            if (palette == null)
            {
                sb.AppendLine($"{name,-20} {(hasConfig ? "yes" : " - "),3}  {"-",7}  {"-",5}  " +
                              $"{layoutCell,6}  {folderCell,-6}  " +
                              "no palette, so nothing can be authored for this room");
                continue;
            }

            var enabled = 0;
            foreach (var entry in palette.entries)
                if (entry.enabled)
                    enabled++;

            // AN EMPTY PALETTE IS NOT A DRESSABLE ROOM, and reporting it as "yes" is how three room types came
            // to read as furnished with 0 props. A palette with no entries exists only because its folder
            // existed and held nothing when it was built, so it is counted and shown separately: the folder is
            // there, the palette is there, and neither has anything in it yet.
            var total = palette.entries?.Count ?? 0;
            var hasContent = total > 0;
            if (hasContent)
                furnished++;

            var paletteCell = hasContent ? "yes" : "empty";

            var required = palette.requiredRoles == null || palette.requiredRoles.Length == 0
                ? "-"
                : string.Join(", ", palette.requiredRoles);
            var optional = palette.optionalRoles == null || palette.optionalRoles.Length == 0
                ? "-"
                : string.Join(", ", palette.optionalRoles);

            sb.AppendLine($"{name,-20} {(hasConfig ? "yes" : " - "),3}  {paletteCell,7}  {enabled,5}  " +
                          $"{layoutCell,6}  {folderCell,-6}  {required} / {optional}");

            if (!hasContent)
                sb.AppendLine($"    authoring folder is EMPTY — drop props in {PropsPerRoomRoot}/{name} " +
                              "and re-run CreateRoomPalettes");

            if (folderCell == " - ")
                sb.AppendLine($"    NO AUTHORING FOLDER — drop one at {PropsPerRoomRoot}/{name} to start");
            else if (folderCell == "case")
                sb.AppendLine($"    folder is spelled differently on disk (resolves, but rename it to {name})");

            if (hasContent && layoutCount == 0)
                sb.AppendLine("    palette only — no layout wired, so a generated room of this type stays bare");

            if (!string.Equals(palette.name, name + "_RoomPropPalette", System.StringComparison.Ordinal))
                sb.AppendLine($"    NOTE asset is '{palette.name}', not {name}_RoomPropPalette");

            if (palette.entries.Count > enabled)
                sb.AppendLine($"    ({palette.entries.Count - enabled} entr(ies) disabled)");
        }

        sb.AppendLine();
        sb.AppendLine($"TOTAL  {types.Length} room types, {configured} with a RoomSettings config, " +
                      $"{furnished} with prop content, {layouts.Count} with a layout");

        // Palettes whose roomTypeName matches no enum value can never be found by a room.
        sb.AppendLine();
        foreach (var pair in palettes)
        {
            var known = false;
            foreach (var type in types)
                if (type.ToString() == pair.Key)
                    known = true;

            if (!known)
                sb.AppendLine($"ORPHAN PALETTE  '{pair.Key}' ({pair.Value.name}) matches no RoomType, " +
                              "so no room can ever select it");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static bool HasConfig(RoomSettings settings, RoomType type)
    {
        if (settings.RoomTypes == null)
            return false;

        foreach (var cfg in settings.RoomTypes)
            if (cfg.Type == type)
                return true;

        return false;
    }

    /// <summary>
    ///     The room type a layout prefab belongs to, read off its folder under <c>Prop_Placement</c>.
    /// </summary>
    /// <remarks>
    ///     The folder IS the binding — <c>Prop_Placement/&lt;RoomType&gt;/&lt;size&gt;/Layout.prefab</c> —
    ///     and it has to be, because <see cref="Zombera.Data.RoomLayoutSet" /> carries no room type field. The
    ///     same walk lives in <c>RoomLayoutSetup.RoomTypeOf</c>; it is duplicated rather than called because
    ///     that one is private and this script is read-only.
    /// </remarks>
    private static string RoomTypeOfPath(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith(LayoutRoot + "/", System.StringComparison.Ordinal))
            return null;

        var rest = path.Substring(LayoutRoot.Length + 1);
        var slash = rest.IndexOf('/');
        return slash < 0 ? null : rest.Substring(0, slash);
    }
}
