using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Removes any room palette that is not sourced from its own <c>Props_Per_Room</c> folder.
/// </summary>
/// <remarks>
///     <para>
///     Under the per-room rule a palette means nothing unless it was built from that room's own folder. Two
///     kinds survive otherwise. A STALE one still points at the shared gallery — a genuine Hallway palette
///     carrying five entries whose <c>roomPropFolder</c> is <c>Props Library/Tables_0</c> — and since it has
///     entries, every reader counts the room as dressable while its own folder is empty. An EMPTY one has no
///     entries and a nonsense default folder, so it contributes nothing but still shows as a palette.
///     </para>
///     <para>
///     Both are deleted so the survey prints "no palette", which is the accurate statement. The room is not
///     lost: the folder and its RoomSettings entry stay, and re-running CreateRoomPalettes once props exist
///     rebuilds the palette from them.
///     </para>
/// </remarks>
public static class DropUnsourceablePalettes
{
    private const string PaletteFolder = "Assets/02_Shared/ScriptableObjects/Buildings/Props";
    private const string RoomPropRoot = "Assets/02_Shared/Prefabs/Props_Per_Room";

    public static string Run()
    {
        var sb = new StringBuilder(1024);

        foreach (var room in new[]
                 {
                     "LivingRoom", "Kitchen", "Bedroom", "Bathroom", "Hallway", "Dining",
                     "Storage", "Garage", "Entry", "Utility", "SalesFloor", "Stockroom",
                     "CommercialKitchen", "ChangeRoom", "Office", "StaffRoom", "Stairwell",
                     "Workshop", "StorageUnit", "JailCell", "Pharmacy", "Chapel"
                 })
        {
            var expected = $"{RoomPropRoot}/{room}";
            var path = $"{PaletteFolder}/{room}_RoomPropPalette.asset";

            // Existence is asked of the FILE, not of LoadAssetAtPath. In a long-lived editor session the
            // AssetDatabase can hand back a cached instance whose fields no longer match what is on disk — a
            // palette whose roomPropFolder was changed in memory but never saved reads as already-correct, so
            // a guard built on the loaded object reports KEPT for a file that still names the old gallery.
            // Measured: Hallway reported "sourced from its own folder" on every run while its .asset on disk
            // still said Props Library/Tables_0.
            var full = System.IO.Path.GetFullPath(path);
            if (!System.IO.File.Exists(full))
                continue;

            RoomPropPalette palette = null;
            try
            {
                palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            }
            catch (System.Exception e)
            {
                sb.AppendLine($"    {room,-18} could not load ({e.GetType().Name}) — removed anyway");
            }

            var entries = palette?.entries?.Count ?? 0;
            var source = palette?.roomPropFolder ?? "(unknown)";

            // The disk text is the authority on what the asset actually says.
            var onDisk = System.IO.File.ReadAllText(full);
            var matchesOwnFolder = onDisk.Contains($"roomPropFolder: {expected}");

            if (matchesOwnFolder)
            {
                sb.AppendLine($"    {room,-18} KEPT — file names its own folder, {entries} entr(ies)");
                continue;
            }

            var removed = AssetDatabase.DeleteAsset(path);

            // A refresh as well as the delete: the cached instance is what made this look correct, so the
            // import cache has to be told the file is gone.
            AssetDatabase.Refresh();

            sb.AppendLine(removed
                ? $"    {room,-18} removed — file named '{source}', not '{expected}' ({entries} entr(ies))"
                : $"    {room,-18} FAILED to remove {path}");
        }

        AssetDatabase.SaveAssets();
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
