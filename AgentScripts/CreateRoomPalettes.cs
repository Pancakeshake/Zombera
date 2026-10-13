using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Creates a RoomPropPalette for every room type that has prop content, measures it, and then checks that
///     the room it is for can actually be dressed with it.
/// </summary>
/// <remarks>
///     <para>
///     THE ROLES ARE TAKEN FROM WHAT WAS MEASURED, not from a list someone typed. A palette that REQUIRES a
///     role no prop in its folder can fill leaves the room bare — the placer refuses a partial set on purpose,
///     because a bathroom with a bath and no toilet reads as broken — so a required role has to be one the
///     content actually provides. Required is the first two roles present, in the room type's own preference
///     order; optional is everything else that is present.
///     </para>
///     <para>
///     IT VERIFIES AT THE END, in the same run: for each palette it packs a room of the size the real building
///     has, so "the palette exists" and "the room gets props" are answered together rather than one build
///     later. Pure geometry — nothing is instantiated and no building is generated.
///     </para>
/// </remarks>
public static class CreateRoomPalettes
{
    private const string PaletteFolder = "Assets/02_Shared/ScriptableObjects/Buildings/Props";

    /// <summary>
    ///     Where a room's own props live, one folder per room type, named for the room.
    /// </summary>
    /// <remarks>
    ///     THE AUTHORING LOCATION, AND THE ONLY SOURCE A PALETTE IS BUILT FROM. The name is the room type
    ///     exactly — <c>Props_Per_Room/Workshop</c>, not <c>Props_Per_Room/WorkBenches</c>. Drop a prefab (or
    ///     a prefab variant) in and it is measured on the next run.
    /// </remarks>
    private const string RoomPropRoot = "Assets/02_Shared/Prefabs/Props_Per_Room";

    /// <summary>
    ///     One entry per room type: the name `RoomVolume.roomName` uses (the palette is matched on it, so a
    ///     space or a different case means the room silently finds no palette), the room's prop folder, the
    ///     roles to require in preference order, and a representative footprint from the shipped buildings.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     ONE FOLDER PER ROOM, AND IT IS THE ONLY SOURCE. <c>Props_Per_Room/&lt;RoomType&gt;</c> holds the
    ///     props for that room and nothing else, so a Bathroom palette is built from bathroom items only.
    ///     There are no companion folders any more: a room that needs a second family of prop gets it dropped
    ///     into its own folder, which is a decision made once, in the Project window, rather than encoded as a
    ///     cross-room list in this table. A room whose folder is empty is SKIPPED and its palette left alone —
    ///     it is not silently dressed from another room's props.
    ///     </para>
    ///     <para>
    ///     THAT MEANS A NEW ROOM TYPE IS NOT DRESSABLE UNTIL SOMEONE STAGES PROPS FOR IT, and the run report
    ///     says so per room. The previous behaviour — falling back to a shared gallery — read as generous but
    ///     made the folder a suggestion: props appeared from folders the room did not own, and the only way to
    ///     tell where a given prop came from was to read its <c>sourceFolder</c> in the YAML.
    ///     </para>
    /// </remarks>
    private static readonly (string Type, string[] Folders, string[] Prefer, Vector2 Room, float MinTableRun)[]
        Rooms =
        {
            ("LivingRoom", new[] { "LivingRoom" },
                new[] { "Seating", "Table", "Casegood", "Storage" }, new Vector2(6.0f, 8.8f), 0f),
            ("Bedroom", new[] { "Bedroom" },
                new[] { "Sleeping", "Storage", "Casegood" }, new Vector2(5.9f, 8.8f), 0f),
            ("Kitchen", new[] { "Kitchen" }, new[] { "Counter", "Appliance", "Storage" },
                new Vector2(5.9f, 5.9f), 0f),
            ("Dining", new[] { "Dining" }, new[] { "Table", "Seating" }, new Vector2(5.8f, 5.9f),
                1.10f),
            ("Hallway", new[] { "Hallway" }, new[] { "Table", "Storage", "Casegood" },
                new Vector2(2.9f, 8.9f), 0f),

            // Bathroom was absent from this table until now, because its 12-prop palette was HAND-AUTHORED
            // against the old gallery and re-measuring it would have replaced every asset. It is listed here
            // because the source has genuinely moved: Props_Per_Room/Bathroom now holds 49 variants, and the
            // palette still points at the gallery's 50. The name-based carry-over is what makes including it
            // safe — the 12 chosen fixtures pair to their variants by name ("BathTub03" -> "BathTub03
            // Variant"), so the picks survive and only the assets behind them change.
            ("Bathroom", new[] { "Bathroom" },
                new[] { "Bathing", "Sanitary", "Washing" }, new Vector2(3.0f, 3.6f), 0f),

            // ── Appended room types ──────────────────────────────────────────────────────────────────
            ("Workshop", new[] { "Workshop" },
                new[] { "Counter", "Storage", "Casegood" }, new Vector2(5.9f, 5.9f), 0f),
            ("StorageUnit", new[] { "StorageUnit" },
                new[] { "Storage", "Casegood" }, new Vector2(6.0f, 7.0f), 0f),
            ("JailCell", new[] { "JailCell" },
                new[] { "Sleeping", "Sanitary", "Storage" }, new Vector2(3.0f, 3.2f), 0f),
            ("Pharmacy", new[] { "Pharmacy" },
                new[] { "Casegood", "Counter", "Storage" }, new Vector2(5.0f, 5.0f), 0f),
            ("Chapel", new[] { "Chapel" },
                new[] { "Seating", "Table" }, new Vector2(6.0f, 8.0f), 0f),
        };

    /// <summary>
    ///     Rooms whose seating is a GROUP around a table rather than one chair against a wall.
    /// </summary>
    /// <remarks>
    ///     Dining only, and it has to be per palette rather than inferred: a living room also has a Table and a
    ///     Seating role, so "the room has a table" would put four dining chairs around a coffee table.
    /// </remarks>
    private static readonly Dictionary<string, (string Seat, string Anchor)> SeatGroups = new()
    {
        { "Dining", ("Seating", "Table") },
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        foreach (var (type, folders, prefer, room, minTableRun) in Rooms)
            Append(sb, type, folders, prefer, room, minTableRun);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Turns one declared folder into an <c>Assets/</c>-rooted path.
    /// </summary>
    /// <remarks>
    ///     An absolute path is taken as written; a bare name is a folder under <see cref="RoomPropRoot" />.
    ///     There is no gallery fallback by design — see the <c>Rooms</c> remarks.
    /// </remarks>
    private static string ResolveFolder(string declared)
    {
        if (declared.StartsWith("Assets/", System.StringComparison.Ordinal))
            return declared;

        return RoomPropRoot + "/" + declared;
    }

    /// <summary>
    ///     A prefab name with its trailing " Variant" markers removed, for pairing across a source move.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE ONE STABLE IDENTIFIER WHEN THE SOURCE FOLDER CHANGES. Moving a room from the shared gallery to
    ///     its own folder swaps every prefab for a variant of it, and a variant is a DIFFERENT ASSET with a
    ///     different GUID — measured, <c>Bathroom/BathTub03</c> is <c>03b243eb…</c> and
    ///     <c>Props_Per_Room/Bathroom/BathTub03 Variant</c> is <c>803a350e…</c>. So nothing keyed on GUID
    ///     survives the move, and the enabled flags a person set would reset. The name is what survives.
    ///     </para>
    ///     <para>
    ///     Stripped repeatedly, because the pack nests the marker: <c>SM_Bench02 Variant Variant</c> and
    ///     <c>SM_Barrel01 Variant Variant</c> both occur, and stripping once would leave the two sides
    ///     unpaired — the same failure in a quieter form.
    ///     </para>
    /// </remarks>
    private static string BaseName(string prefabName)
    {
        if (string.IsNullOrEmpty(prefabName))
            return string.Empty;

        var name = prefabName.Trim();
        const string marker = " Variant";

        while (name.EndsWith(marker, System.StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.Length - marker.Length).TrimEnd();

        return name;
    }

    private static void Append(
        StringBuilder sb, string type, string[] folders, string[] prefer, Vector2 room, float minTableRun)
    {
        var assetPath = $"{PaletteFolder}/{type}_RoomPropPalette.asset";

        sb.AppendLine();
        sb.AppendLine($"=== {type}");

        // THE FOLDER IS CHECKED BEFORE ANY ASSET IS CREATED, and that order is the whole point. An earlier
        // version created the palette first and checked afterwards, which for a room with no props left an
        // EMPTY PALETTE BEHIND: not null, so every reader counts it as "yes, this room is dressable", while
        // its required roles still held the component type's defaults ("Bathing,Sanitary,Washing") that no
        // entry could satisfy. The survey then reported three rooms as furnished with 0 props and a
        // bathroom's role list. Nothing may be written until there is something to write.
        var declared0 = folders[0];
        var folderPath = ResolveFolder(declared0);

        if (!AssetDatabase.IsValidFolder(folderPath))
        {
            sb.AppendLine($"    NO PROP FOLDER {folderPath} — skipped; nothing is created and any existing " +
                          "palette is left alone. Add a folder here to start this room");
            return;
        }

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(assetPath);
        var created = palette == null;
        if (created)
        {
            palette = ScriptableObject.CreateInstance<RoomPropPalette>();
            AssetDatabase.CreateAsset(palette, assetPath);
        }

        palette.roomTypeName = type;
        palette.roomPropFolder = folderPath;

        var problems = new List<string>(8);

        // Editorial decisions travel across the gallery -> per-room move, matched BY PREFAB NAME.
        //
        // A switched source is entirely new assets with new GUIDs — measured, a bathroom palette built from
        // the gallery referenced 03b243eb... for BathTub03 while Props_Per_Room/Bathroom/BathTub03 Variant is
        // 803a350e... — so MeasureFolder's per-GUID carry-over finds nothing and every `enabled = false` the
        // author set would be silently reset on the first run from the new folder. The name is the one stable
        // thing across that move: "BathTub03" and "BathTub03 Variant" are the same fixture, and stripping the
        // suffix is what pairs them.
        var byName = new Dictionary<string, RoomPropPaletteEntry>(System.StringComparer.OrdinalIgnoreCase);
        if (palette.entries != null)
            foreach (var prior in palette.entries)
            {
                if (prior == null || string.IsNullOrEmpty(prior.prefabName))
                    continue;

                byName[BaseName(prior.prefabName)] = prior;
            }

        // Roles are NOT carried over, by GUID or by name. A role is a guess from the name, and a carried-over
        // guess can never be corrected: the improved rule runs, the restore overwrites it with the old value,
        // and every later run preserves the mistake. Measured — a wrong Counter role baked into the Chapel's
        // benches survived the very fix that corrected the rule. Enabled flags are different: those are a
        // human's decision, and no rule can re-derive them.
        var measured = RoomPropMeasure.MeasureFolder(folderPath, null, problems);

        var merged = new List<RoomPropPaletteEntry>(measured.Count);
        var kept = 0;

        foreach (var entry in measured)
        {
            entry.sourceFolder = string.Empty;

            if (byName.TryGetValue(BaseName(entry.prefabName), out var prior) && !prior.enabled)
            {
                entry.enabled = false;
                kept++;
            }

            merged.Add(entry);
        }

        sb.AppendLine($"    {folderPath,-64} {measured.Count,4} measured");
        if (kept > 0)
            sb.AppendLine($"    {kept} entr(ies) re-applied as disabled, matched by name to the previous palette");

        // NEVER OVERWRITE CURATED ENTRIES WITH AN EMPTY MEASUREMENT. This assignment is how 200 entries and
        // every role decision inside them can disappear in one run: it was reached with `merged` empty every
        // time the prop root stopped resolving, and it wrote the empty list over a good palette while
        // reporting success. The folders exist by this point, so an empty union means the props themselves
        // failed to measure — a reason to keep what is on disk and say so, not to erase it.
        if (merged.Count == 0)
        {
            sb.AppendLine($"    NOTHING MEASURED in {folderPath} — palette left untouched " +
                          $"({palette.entries?.Count ?? 0} entr(ies) kept)");
            foreach (var problem in problems)
                sb.AppendLine($"      ! {problem}");

            return;
        }

        palette.entries = merged;

        // A DINING PALETTE MUST NOT CHOOSE A COFFEE TABLE. The Tables folder mixes side and coffee tables
        // (0.61-1.0 m) with real dining tables (1.18-1.94 m), and the placer picks the SMALLEST piece that
        // fits, so without this a dining room is dressed around a 0.7 m coffee table and its chairs. Disabled
        // rather than deleted, so the decision is visible in the palette and reversible with one tick.
        // OUTDOOR PROPS DO NOT BELONG IN AN INDOOR ROOM. The measurer files whatever is in the folder, and some
        // folders mix the two — Tables_0 holds a skip, Benches holds park benches. Disabled rather than dropped,
        // so the entry stays visible with the decision recorded. See Assets/Plans/prop-classification.md, which
        // is the register of what each prop is for; this list is the machine-readable half of it.
        var disabled = 0;
        string[] outdoorTokens = { "Skip" };

        foreach (var e in palette.entries)
        {
            var outdoor = false;
            foreach (var token in outdoorTokens)
                if (e.prefabName.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    outdoor = true;

            if (outdoor && e.enabled)
            {
                e.enabled = false;
                disabled++;
            }
        }

        if (minTableRun > 0f)
        {
            foreach (var e in palette.entries)
            {
                if (e.role != RoomPropRole.Table || e.run >= minTableRun)
                    continue;

                e.enabled = false;
                disabled++;
            }
        }

        // What the measurement actually found decides the roles — see the class remarks.
        var present = new List<string>(8);
        foreach (var e in palette.entries)
        {
            if (!e.IsUsable)
                continue;

            var role = e.role.ToString();
            if (!present.Contains(role))
                present.Add(role);
        }

        var required = new List<string>(3);
        foreach (var role in prefer)
            if (present.Contains(role) && required.Count < 2)
                required.Add(role);

        var optional = new List<string>(8);
        foreach (var role in present)
            if (!required.Contains(role) && role != "Accessory")
                optional.Add(role);

        if (present.Contains("Accessory"))
            optional.Add("Accessory");

        palette.requiredRoles = string.Join(",", required);
        palette.optionalRoles = string.Join(",", optional);

        // A seat group REPLACES its role's normal seating, so the role leaves the required list: otherwise the
        // placer seats one chair against a wall AND fills a group around the table.
        //
        // BUT ONLY WHEN THE ANCHOR EXISTS. A seat group is "chairs around the piece at its centre", so with no
        // anchor module there is nothing to arrange around and the group places NOTHING — while the role it
        // replaced has already been struck off the required list, leaving the palette with no roles at all.
        // Measured on a folder holding eleven chairs and no table: required = (none), optional = (none), and
        // TryPack returned success having placed zero props at every size from 3x3 to 8x8 m. Keeping the seat
        // in `required` instead degrades to the honest result — chairs against a wall — rather than an empty
        // room that reports itself as packed.
        if (SeatGroups.TryGetValue(type, out var group) && present.Contains(group.Anchor))
        {
            palette.seatRole = group.Seat;
            palette.seatAnchorRole = group.Anchor;
            required.Remove(group.Seat);
            palette.requiredRoles = string.Join(",", required);
        }
        else
        {
            if (SeatGroups.TryGetValue(type, out var wanted))
                sb.AppendLine($"    seat group SKIPPED — no {wanted.Anchor} in the folder to arrange " +
                              $"{wanted.Seat} around; {wanted.Seat} stays a required role instead");

            palette.seatRole = string.Empty;
            palette.seatAnchorRole = string.Empty;
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssets();

        sb.AppendLine($"    {(created ? "created" : "updated")} {assetPath}");
        if (disabled > 0)
            sb.AppendLine($"    {disabled} small 'Table' entr(ies) disabled (under {minTableRun:F2} m)");

        sb.AppendLine($"    {palette.entries.Count} entr(ies), {present.Count} role(s): " +
                      $"{string.Join(", ", present)}");
        sb.AppendLine($"    required = {(required.Count == 0 ? "(none)" : string.Join(",", required))}   " +
                      $"optional = {(optional.Count == 0 ? "(none)" : string.Join(",", optional))}");

        if (palette.entries.Count == 0)
            sb.AppendLine("    NOTHING MEASURED — the room will stay bare");

        // A REQUIRED ROLE WITH NO USABLE PIECE IS AN UNDRESSABLE ROOM, and it is the likeliest outcome of a
        // folder that is populated but incomplete — some boxes but no rack, a lamp but no bench. Reported
        // rather than refused: the entries that ARE there are still worth having, and a room with a lamp and
        // no rack is a folder to finish rather than a run to abort. RoomPropPalette.Validate() says the same
        // thing when the palette is opened, so this only saves the trip.
        var unsatisfied = new List<string>(4);
        foreach (var role in required)
        {
            var satisfied = false;
            foreach (var e in palette.entries)
                if (e.enabled && e.IsUsable && e.role.ToString() == role)
                    satisfied = true;

            if (!satisfied)
                unsatisfied.Add(role);
        }

        if (unsatisfied.Count > 0)
            sb.AppendLine($"    !! required role(s) with no usable piece: {string.Join(", ", unsatisfied)}" +
                          " — add one to the folder, or the room cannot be packed");

        // AN ACCESSORY WITH NO MOUNT HEIGHT IS A FLOOR PROP, and the palette's own Validate() says so. For a
        // cushion that is wrong twice over: it is not a floor object, and it is not wall clutter either — a
        // non-zero mount height means WALL-MOUNTED here, so typing one would float it against a wall. A cushion
        // belongs ON a seat, so it is attached as a child of the Seating role and these entries are switched
        // off. Reversible with one tick.
        const float cushionHeight = 0.45f;
        string cushion = null;

        foreach (var e in palette.entries)
        {
            if (e.role != RoomPropRole.Accessory || e.mountHeight > 0f || !e.IsUsable ||
                e.prefabName.IndexOf("Cushion", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            e.enabled = false;
            cushion ??= e.prefabName;
        }

        if (cushion != null)
        {
            palette.children.RemoveAll(c => c != null && c.parentRole == "Seating");
            palette.children.Add(new RoomPropPaletteChild
            {
                parentRole = "Seating",
                prefabName = cushion,
                height = cushionHeight,
            });

            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssets();
            sb.AppendLine($"    '{cushion}' attached to ANY seat at {cushionHeight:F2} m, its floor entries off");
        }

        AppendPlacement(sb, palette, room);
    }

    /// <summary>Packs one room of the real size, so an unusable palette shows up now rather than in a build.</summary>
    private static void AppendPlacement(StringBuilder sb, RoomPropPalette palette, Vector2 room)
    {
        var modules = palette.BuildModules();
        var placements = new List<RoomPropPlacement>(16);

        var request = new RoomPlacementRequest
        {
            Interior = Rect.MinMaxRect(0f, 0f, room.x, room.y),
            FloorY = 0f,
            DoorBand = palette.doorBand,
            WindowBand = palette.windowBand,
            ModuleGap = palette.moduleGap,
            EndInset = palette.endInset,
            FreestandingGap = palette.freestandingGap,
            WallBackGap = palette.wallBackGap,
            MaxAccessories = palette.maxAccessories,
            Label = palette.roomTypeName,
            Seed = 12345,

            // The seat group must be SET on the request: the placer is told what to do and knows nothing about
            // palettes. Omitting these is why this check reported one prop for a dining room that should have a
            // table and its chairs.
            SeatRole = ParseRole(palette.seatRole),
            SeatAnchorRole = ParseRole(palette.seatAnchorRole),
            Doorways = { new RoomDoorway(new Vector2(room.x * 0.5f, 0f)) },
        };

        sb.Append($"    {room.x:F1} x {room.y:F1} m, door on -Z: ");

        if (!RoomPropPlacer.TryPack(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                placements, out var reason))
        {
            sb.AppendLine($"REFUSED — {reason}");
            return;
        }

        // SUCCESS WITH NOTHING PLACED IS A FAILURE, and it has to be reported as one. TryPack only returns
        // false when a REQUIRED role cannot be seated, so a room whose required list is empty returns true
        // having placed nothing — and the containment loop below then reports "nearest wall approach
        // 3.4e+38 m (?)", because `worst` is never assigned. That reads as a passing check with an odd number
        // rather than as a room that got no furniture, which is the one thing the line exists to catch.
        if (placements.Count == 0)
        {
            sb.AppendLine($"0 props PLACED — nothing to pack. required = " +
                          $"{(palette.RequiredRoles.Count == 0 ? "(none)" : palette.requiredRoles)}, " +
                          $"optional = {(palette.OptionalRoles.Count == 0 ? "(none)" : palette.optionalRoles)}");
            return;
        }

        // The same containment check the test suite makes, so a breach cannot hide behind a prop count.
        var worst = float.MaxValue;
        var worstName = "?";
        foreach (var p in placements)
        {
            var footprint = Footprint(p, modules);
            var gap = Mathf.Min(
                Mathf.Min(footprint.xMin, room.x - footprint.xMax),
                Mathf.Min(footprint.yMin, room.y - footprint.yMax));
            if (gap >= worst)
                continue;

            worst = gap;
            worstName = p.Prefab;
        }

        sb.AppendLine($"{placements.Count} prop(s), nearest wall approach {worst:F3} m ({worstName})" +
                      (worst < -0.001f ? "   <-- THROUGH A WALL" : string.Empty));
    }

    private static RoomPropRole ParseRole(string name) =>
        !string.IsNullOrEmpty(name) && System.Enum.TryParse<RoomPropRole>(name.Trim(), true, out var role)
            ? role
            : default;

    private static Rect Footprint(in RoomPropPlacement p, IReadOnlyList<RoomPropModule> modules)
    {
        var module = default(RoomPropModule);
        foreach (var m in modules)
            if (m.Prefab == p.Prefab)
                module = m;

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

        return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
    }
}
