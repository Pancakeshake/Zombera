// The four room-dressing checks, restored as five entries in ONE file so they share a single ephemeral compile.
// They were separate scripts before and were lost with the reverted work; one file is also what makes it cheap to
// run them together.
//
//   RoomChecks.BedroomSet      -> artifacts/bedroom-set.txt
//   RoomChecks.BedroomSpread   -> artifacts/bedroom-spread.txt
//   RoomChecks.BathroomSet     -> artifacts/bathroom-set.txt
//   RoomChecks.BathroomSpread  -> artifacts/bathroom-spread.txt
//   RoomChecks.HouseAudit      -> artifacts/house-room-audit.txt
//   RoomChecks.All             -> all five in sequence
//
// Read-only against the project: each stages a building prefab, runs the placer over a series of seeds, counts what
// landed, then stages the next. Every section ends with a Debug.Log naming the file it wrote and how big it is, so
// the Editor log alone proves a run finished — which matters because a run this size outlives the CLI's patience
// and the CLI reports a 400 while the work carries on.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RoomChecks
{
    private const string BedroomPalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string BathroomPalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string BuildingRoot =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/";

    private const int SetSeeds = 8;
    private const int SpreadSeeds = 12;

    /// <summary>Every shipped residential prefab, with whether it is supposed to carry a bathroom.</summary>
    private static readonly (string Tag, string File, bool Bathroom)[] Buildings =
    {
        ("4x3", "4x3/Residential_1_Bedroom_4x3.prefab", false),
        ("4x3_2", "4x3/Residential_1_Bedroom_4x3_2.prefab", true),
        ("4x6", "4x6/Residential_1_Bedroom_4x6.prefab", true),
        ("4x6_2", "4x6/Residential_1_Bedroom_4x6_2.prefab", true),
        ("3x5", "3x5/Residential_1_Bedroom_3x5.prefab", true),
        ("2F3x4", "3x4/Residential_2_Floor_House_3x4.prefab", false),
    };

    // ── Entries ──────────────────────────────────────────────────────────────────────────────────────────────

    public static string BedroomSet() => Run(BedroomSetBody, "bedroom-set.txt");

    public static string BedroomSpread() => Run(BedroomSpreadBody, "bedroom-spread.txt");

    public static string BathroomSet() => Run(() => BathroomBody(true), "bathroom-set.txt");

    public static string BathroomSpread() => Run(() => BathroomBody(false), "bathroom-spread.txt");

    public static string HouseAudit() => Run(HouseAuditBody, "house-room-audit.txt");

    public static string All()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine(BedroomSet());
        sb.AppendLine(BedroomSpread());
        sb.AppendLine(BathroomSet());
        sb.AppendLine(BathroomSpread());
        sb.AppendLine(HouseAudit());
        return sb.ToString();
    }

    /// <summary>Runs one section, puts the roofs back, and writes the artifact.</summary>
    private static string Run(System.Func<StringBuilder> body, string fileName)
    {
        var sb = body();

        // THE SCENE IS LEFT AS IT WAS FOUND. The checks take the roof and ceiling off to read a room from above,
        // exactly as the Build Prop Placement window's own toggle does; leaving them off would hand the next thing
        // to look at the editor a building with no lid.
        var shown = RoomPropPlacementTool.ShowRoofAndCeiling();
        Debug.Log($"[RoomChecks] restored {shown} roof/ceiling object(s).");

        return Flush(sb, fileName);
    }

    // ── Bedroom set ──────────────────────────────────────────────────────────────────────────────────────────

    private static StringBuilder BedroomSetBody()
    {
        var sb = new StringBuilder(16384);
        var palette = Palette(BedroomPalettePath);
        if (palette == null)
            return sb.AppendLine("!! no bedroom palette");

        sb.AppendLine("== MAIN BEDROOM SET ==");
        sb.AppendLine("want: large bed, 1-2 bedside, dresser, tallboy, wardrobe|armoire; none of it kids furniture");
        sb.AppendLine("houses: one-bedroom only, so the only bedroom is the main one");
        sb.AppendLine();

        var rooms = 0;
        var complete = 0;
        var missing = new int[5];
        var kidsPieces = 0;
        var overBudget = 0;

        foreach (var (tag, file, _) in Buildings)
        {
            var session = Stage(file);
            if (!IsOneBedroomHouse(session))
            {
                sb.AppendLine($"--- {tag}: SKIPPED, {RoomsNamed(session, "Bedroom").Count} bedroom(s)");
                continue;
            }

            var main = MainBedroom(session);
            if (main == null)
                continue;

            sb.AppendLine($"=== {tag} / {main.Label} {main.Interior.width:F2} x {main.Interior.height:F2} m ===");

            for (var seed = 0; seed < SetSeeds; seed++)
            {
                if (!RoomPropPlacementTool.Place(session, main, palette, true, seed).Ok)
                {
                    sb.AppendLine($"    seed {seed}: EMPTY");
                    continue;
                }

                var folder = RoomPropPlacementTool.FindRoomFolder(session, main);
                if (folder == null)
                    continue;

                rooms++;
                var counts = CountKinds(folder);
                var ok = true;

                // 0..4 only: index 5 is the kids tally, which is reported separately rather than "missing".
                for (var k = 0; k < missing.Length; k++)
                {
                    if (counts[k] > 0)
                        continue;
                    ok = false;
                    missing[k]++;
                }

                if (counts[5] > 0)
                {
                    ok = false;
                    kidsPieces += counts[5];
                }

                if (folder.childCount > 7)
                    overBudget++;
                if (ok)
                    complete++;

                sb.AppendLine($"    seed {seed}: {folder.childCount} props  bed={counts[0]} bedside={counts[1]} " +
                              $"dresser={counts[2]} tallboy={counts[3]} wardrobe={counts[4]} kids={counts[5]}" +
                              (ok ? "   OK" : "   <<< incomplete"));
            }

            sb.AppendLine();
        }

        sb.AppendLine($"main bedrooms checked        : {rooms}");
        sb.AppendLine($"  complete set               : {complete}");
        sb.AppendLine($"  missing a large bed        : {missing[0]}");
        sb.AppendLine($"  missing any bedside        : {missing[1]}");
        sb.AppendLine($"  missing a dresser          : {missing[2]}");
        sb.AppendLine($"  missing a tallboy          : {missing[3]}");
        sb.AppendLine($"  missing a wardrobe/armoire : {missing[4]}");
        sb.AppendLine($"kids pieces in a main room   : {kidsPieces}");
        sb.AppendLine($"over the 7 budget            : {overBudget}");
        return sb;
    }

    /// <summary>Counts a room folder's children by the kind each name carries.</summary>
    private static int[] CountKinds(Transform folder)
    {
        // 0 bed, 1 bedside, 2 dresser, 3 tallboy, 4 wardrobe|armoire, 5 kids
        var c = new int[6];
        for (var i = 0; i < folder.childCount; i++)
        {
            var n = folder.GetChild(i).name;
            if (Has(n, "Kids_")) c[5]++;
            if (Has(n, "Bed_Large")) c[0]++;
            if (Has(n, "Lowboy")) c[1]++;
            if (Has(n, "Dresser")) c[2]++;
            if (Has(n, "Tallboy")) c[3]++;
            if (Has(n, "Wardrobe") || Has(n, "Armoire")) c[4]++;
        }

        return c;
    }

    private static bool Has(string name, string prefix) =>
        name.StartsWith(prefix, System.StringComparison.Ordinal);

    // ── Bedroom spread ────────────────────────────────────────────────────────────────────────────────────────

    private static StringBuilder BedroomSpreadBody()
    {
        var sb = new StringBuilder(16384);
        var palette = Palette(BedroomPalettePath);
        if (palette == null)
            return sb.AppendLine("!! no bedroom palette");

        sb.AppendLine("== BEDROOM SPREAD ==");
        sb.AppendLine("want: all four walls used, the bed landing in MANY places across seeds, nothing in a doorway");
        sb.AppendLine("houses: one-bedroom only");
        sb.AppendLine();

        foreach (var (tag, file, _) in Buildings)
        {
            var session = Stage(file);
            if (!IsOneBedroomHouse(session))
            {
                sb.AppendLine($"--- {tag}: SKIPPED, {RoomsNamed(session, "Bedroom").Count} bedroom(s)");
                continue;
            }

            var main = MainBedroom(session);
            if (main == null)
                continue;

            var interior = LocalRect(main);
            sb.AppendLine($"=== {tag} / {main.Label} {interior.width:F2} x {interior.height:F2} m ===");
            sb.AppendLine("walls: 0=-Z  1=+X  2=+Z  3=-X");
            sb.AppendLine();

            var perWall = new int[4];
            var seats = new HashSet<string>();
            var outside = 0;
            var inDoorway = 0;
            var seeds = 0;

            for (var seed = 0; seed < SpreadSeeds; seed++)
            {
                if (!RoomPropPlacementTool.Place(session, main, palette, true, seed).Ok)
                {
                    sb.AppendLine($"seed {seed,2}: EMPTY");
                    continue;
                }

                var folder = RoomPropPlacementTool.FindRoomFolder(session, main);
                if (folder == null)
                    continue;

                seeds++;
                var request = RoomPropPlacementTool.BuildRequestForDiagnostics(main, palette, true, seed);
                var runs = RoomPropPlacer.BuildWallRuns(interior);
                var wallCount = new int[4];
                var bedText = "no large bed";

                for (var i = 0; i < folder.childCount; i++)
                {
                    var child = folder.GetChild(i);
                    var local = RoomLocal(interior, child.localPosition);
                    var wall = WallOfPoint(interior, local);

                    if (wall >= 0)
                    {
                        wallCount[wall]++;
                        perWall[wall]++;
                    }

                    if (!interior.Contains(local))
                        outside++;
                    if (NearDoor(request, folder, interior, child, local))
                        inDoorway++;

                    if (!Has(child.name, "Bed_Large"))
                        continue;

                    var at = runs[wall].AlongAxis(local);
                    bedText = $"bed wall {wall} @ {at:F2}";
                    seats.Add($"{wall}@{at:F2}");
                }

                sb.AppendLine($"seed {seed,2}: walls 0:{wallCount[0]} 1:{wallCount[1]} 2:{wallCount[2]} " +
                              $"3:{wallCount[3]}   {bedText}");
            }

            sb.AppendLine();
            sb.AppendLine($"props per wall across the run: 0={perWall[0]} 1={perWall[1]} 2={perWall[2]} " +
                          $"3={perWall[3]}");
            sb.AppendLine($"walls receiving nothing     : {CountEmpty(perWall)} of 4");
            sb.AppendLine($"distinct bed placements     : {seats.Count} of {seeds}");
            sb.AppendLine($"props outside the room      : {outside}");
            sb.AppendLine($"props inside a door band    : {inDoorway}");

            foreach (var seat in seats)
                sb.AppendLine($"    wall {seat}");

            sb.AppendLine();
        }

        return sb;
    }

    private static int CountEmpty(int[] perWall)
    {
        var empty = 0;
        for (var i = 0; i < perWall.Length; i++)
            if (perWall[i] == 0)
                empty++;
        return empty;
    }

    // ── Bathroom ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One entry's worth of bathroom checking, for the two bathroom questions.</summary>
    /// <param name="set">True for the ONE-OF-EACH set check, false for the spread check.</param>
    private static StringBuilder BathroomBody(bool set)
    {
        var sb = new StringBuilder(16384);
        var palette = Palette(BathroomPalettePath);
        if (palette == null)
            return sb.AppendLine("!! no bathroom palette");

        sb.AppendLine(set ? "== BATHROOM SET ==" : "== BATHROOM SPREAD ==");
        sb.AppendLine(set
            ? "want: exactly 1 toilet, 1 tissue by the toilet, 1-2 towel, 1 bath, 1 basin, 1 shower, 1 vanity"
            : "want: fixtures spread over the walls, nothing outside the room, nothing in a doorway");
        sb.AppendLine();

        var unresolved = UnresolvedNames(palette);
        sb.AppendLine($"palette entries that do NOT resolve to a prefab: {unresolved.Count}");
        foreach (var name in unresolved)
            sb.AppendLine($"    MISSING {name}");
        sb.AppendLine();

        var rooms = 0;
        var duplicate = 0;

        foreach (var (tag, file, hasBathroom) in Buildings)
        {
            if (!hasBathroom)
                continue;

            var session = Stage(file);
            if (session == null)
                continue;

            if (!IsOneBedroomHouse(session))
            {
                sb.AppendLine($"--- {tag}: SKIPPED, {RoomsNamed(session, "Bedroom").Count} bedroom(s)");
                continue;
            }

            foreach (var room in RoomsNamed(session, "Bathroom"))
            {
                var interior = LocalRect(room);
                sb.AppendLine($"=== {tag} / {room.Label} {interior.width:F2} x {interior.height:F2} m ===");

                for (var seed = 0; seed < SetSeeds; seed++)
                {
                    if (!RoomPropPlacementTool.Place(session, room, palette, true, seed).Ok)
                    {
                        sb.AppendLine($"    seed {seed}: EMPTY");
                        continue;
                    }

                    var folder = RoomPropPlacementTool.FindRoomFolder(session, room);
                    if (folder == null)
                        continue;

                    rooms++;
                    var kinds = CountBathroom(folder);
                    var over = 0;
                    for (var k = 0; k < kinds.Length; k++)
                        if (kinds[k] > 1 && k != 3) // towel holders are the only piece allowed more than one
                            over++;
                    if (over > 0)
                        duplicate++;

                    if (set)
                    {
                        sb.AppendLine($"    seed {seed}: {folder.childCount} props  toilet={kinds[0]} " +
                                      $"tissue={kinds[1]} towel={kinds[3]} bath={kinds[2]} basin={kinds[4]} " +
                                      $"shower={kinds[5]} vanity={kinds[6]}" +
                                      (MissingAny(kinds) || over > 0 ? "   <<< wrong set" : "   OK"));

                        // THE TOILET'S FLOOR BLOCK, MEASURED. The clearance is a rule in the placer, so the only
                        // honest way to report it is the distance it produced: the gap between every other
                        // floor-standing prop and the 1 m of floor ahead of the toilet. 0 means something is in it.
                        var block = ToiletBlock(folder, interior);
                        if (block.HasValue)
                        {
                            // TWO NUMBERS, BECAUSE THEY MEAN DIFFERENT THINGS. Distance to the BLOCK is the rule
                            // this measurement exists to check. Distance to the TOILET'S OWN RECT is a different
                            // failure: a prop standing inside the fixture is not a clearance problem, it is a clash
                            // the placer should have refused outright — and if that number is also ~0 then the
                            // clearance rule is not what is broken.
                            // A BREACH IS AN OVERLAP, NOT A SMALL GAP. `NearestToBlock` returns the distance OUTSIDE
                            // the rectangle, so a prop 0.03 m from the block's edge is 0.03 m COMPLIANT with it —
                            // flagging that as an intrusion is what made a working clearance look broken on 10 of
                            // 24 bathrooms. Zero means touching or overlapping, and touching is allowed: the placer
                            // rejects on shared AREA, not on contact.
                            var toFixture = NearestToBlock(folder, interior, OwnRect(folder, interior));
                            var toBlock = NearestToBlock(folder, interior, block.Value);

                            sb.AppendLine($"        toilet: nearest other prop {toBlock:F2} m clear of its 1 m front " +
                                          $"block, {toFixture:F2} m clear of the fixture" +
                                          (toBlock <= 0f ? "   <<< IN THE BLOCK" : string.Empty) +
                                          (toFixture <= 0f ? "   <<< INSIDE THE TOILET" : string.Empty));
                        }
                    }
                    else
                    {
                        var perWall = new int[4];
                        for (var i = 0; i < folder.childCount; i++)
                        {
                            var local = RoomLocal(interior, folder.GetChild(i).localPosition);
                            var wall = WallOfPoint(interior, local);
                            if (wall >= 0)
                                perWall[wall]++;
                        }

                        sb.AppendLine($"    seed {seed}: walls 0:{perWall[0]} 1:{perWall[1]} 2:{perWall[2]} " +
                                      $"3:{perWall[3]}   {folder.childCount} props");
                    }
                }

                sb.AppendLine();
            }
        }

        sb.AppendLine($"bathrooms checked      : {rooms}");
        sb.AppendLine($"  more than one of a kind: {duplicate}");
        return sb;
    }

    /// <summary>Counts a bathroom folder's children by kind. Index 3 is the towel rail, the repeatable one.</summary>
    /// <remarks>
    ///     THE VANITY IS MATCHED ON A SUBSTRING because its own name does not start with the word: the prefabs are
    ///     <c>BathroomVanity01 Variant</c>, so <c>StartsWith("Vanity")</c> reports ZERO vanities in a room that is
    ///     full of them. Measured: `vanity=0` on all 32 bathrooms while the placer was seating one on every seed.
    /// </remarks>
    private static int[] CountBathroom(Transform folder)
    {
        // 0 toilet, 1 tissue, 2 bath, 3 towel, 4 basin, 5 shower, 6 vanity
        var c = new int[7];
        for (var i = 0; i < folder.childCount; i++)
        {
            var n = folder.GetChild(i).name;
            if (Has(n, "Toilet")) c[0]++;
            if (Has(n, "Tissue")) c[1]++;
            if (Has(n, "BathTub")) c[2]++;
            if (Has(n, "Towel")) c[3]++;
            if (Has(n, "WashBasin")) c[4]++;
            if (Has(n, "Shower")) c[5]++;
            if (n.IndexOf("Vanity", System.StringComparison.Ordinal) >= 0) c[6]++;
        }

        return c;
    }

    private static bool MissingAny(int[] kinds)
    {
        for (var k = 0; k < kinds.Length; k++)
            if (kinds[k] == 0)
                return true;
        return false;
    }

    /// <summary>Palette entry names that no search folder can resolve — the "missing prop prefab" cause.</summary>
    private static List<string> UnresolvedNames(RoomPropPalette palette)
    {
        var missing = new List<string>(8);
        var modules = palette.BuildModules();

        for (var i = 0; i < modules.Count; i++)
        {
            if (RoomPropPlacementTool.ResolveProp(palette, modules[i].Prefab, modules[i].Guid) != null)
                continue;

            if (!missing.Contains(modules[i].Prefab))
                missing.Add(modules[i].Prefab);
        }

        return missing;
    }

    // ── House audit ───────────────────────────────────────────────────────────────────────────────────────────

    private static StringBuilder HouseAuditBody()
    {
        var sb = new StringBuilder(16384);
        var bedroom = Palette(BedroomPalettePath);
        var bathroom = Palette(BathroomPalettePath);

        sb.AppendLine("== HOUSE ROOM AUDIT ==");
        sb.AppendLine("want: every room dressed with something, and every bathroom with a bathroom");
        sb.AppendLine();

        var totalRooms = 0;
        var emptyRooms = 0;

        foreach (var (tag, file, hasBathroom) in Buildings)
        {
            var session = Stage(file);
            if (session == null)
                continue;

            sb.AppendLine($"=== {tag} / {file} ===");

            var rooms = new List<RoomScan.RoomCandidate>(session.Rooms);
            var bathroomRooms = 0;

            foreach (var room in rooms)
            {
                var palette = PaletteFor(room, bedroom, bathroom);

                if (room.RoomName != null &&
                    room.RoomName.StartsWith("Bathroom", System.StringComparison.OrdinalIgnoreCase))
                    bathroomRooms++;

                if (palette == null)
                {
                    sb.AppendLine($"    {room.Label,-28} {room.Interior.width:F2} x {room.Interior.height:F2} m" +
                                  "   (no palette)");
                    continue;
                }

                totalRooms++;
                var ok = RoomPropPlacementTool.Place(session, room, palette, true, 0).Ok;
                var folder = ok ? RoomPropPlacementTool.FindRoomFolder(session, room) : null;
                var placed = folder == null ? 0 : folder.childCount;
                if (placed == 0)
                    emptyRooms++;

                sb.AppendLine($"    {room.Label,-28} {room.Interior.width:F2} x {room.Interior.height:F2} m" +
                              $"   {placed,3} prop(s)   {palette.roomTypeName}" +
                              (placed == 0 ? "   <<< EMPTY" : string.Empty));
            }

            sb.AppendLine($"    bathrooms found: {bathroomRooms}" +
                          (hasBathroom && bathroomRooms == 0 ? "   <<< EXPECTED ONE" : string.Empty));
            sb.AppendLine();
        }

        sb.AppendLine($"rooms dressed : {totalRooms - emptyRooms} of {totalRooms}");
        sb.AppendLine($"empty rooms   : {emptyRooms}");
        return sb;
    }

    /// <summary>The palette a room should be dressed from, or null when the room type has none.</summary>
    private static RoomPropPalette PaletteFor(
        RoomScan.RoomCandidate room, RoomPropPalette bedroom, RoomPropPalette bathroom)
    {
        var name = room.RoomName;
        if (name == null)
            return null;

        if (name.StartsWith("Bedroom", System.StringComparison.OrdinalIgnoreCase))
            return bedroom;
        if (name.StartsWith("Bathroom", System.StringComparison.OrdinalIgnoreCase))
            return bathroom;

        // Every other room type draws from the room folder the palette names, which is how the tool's own
        // dropdown resolves a palette by RoomType name — see RoomPropPalette.roomTypeName.
        return FindPaletteFor(name);
    }

    private static RoomPropPalette FindPaletteFor(string roomName)
    {
        var guids = AssetDatabase.FindAssets("t:RoomPropPalette", new[]
        {
            "Assets/02_Shared/ScriptableObjects/Buildings/Props",
        });

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette != null &&
                string.Equals(palette.roomTypeName, roomName, System.StringComparison.OrdinalIgnoreCase))
                return palette;
        }

        return null;
    }

    // ── Shared ────────────────────────────────────────────────────────────────────────────────────────────────

    private static RoomPropPalette Palette(string path) =>
        AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);

    /// <summary>
    ///     Stages a building through the placement tool, with the roof and ceiling taken off.
    /// </summary>
    /// <remarks>
    ///     THE SAME TWO CALLS THE BUILD PROP PLACEMENT WINDOW MAKES — `Stage` then `HideRoofAndCeiling` — so what a
    ///     check measures is what the window shows. Hiding is done through the tool's own method rather than by
    ///     hiding objects here, because the tool owns the list it has to put back.
    /// </remarks>
    private static RoomPropPlacementTool.Session Stage(string file)
    {
        var session = RoomPropPlacementTool.Stage(BuildingRoot + file,
            RoomPropPlacementTool.DefaultCellSize, true, out _);

        if (session == null)
            return null;

        var hidden = RoomPropPlacementTool.HideRoofAndCeiling(session);
        Debug.Log($"[RoomChecks] staged {file}, hid {hidden} roof/ceiling object(s).");
        return session;
    }

    /// <summary>
    ///     True when a staged building holds exactly ONE bedroom, which is the case being checked first.
    /// </summary>
    /// <remarks>
    ///     COUNTED FROM THE STAGED SESSION rather than from a list of names, so a building added or re-modelled
    ///     cannot leave a check silently measuring a house it was not written for. The shipped set is 4x3, 4x3_2,
    ///     4x6 and 3x5; 4x6_2 has two bedrooms and the 3x4 two-floor house has thirteen.
    /// </remarks>
    private static bool IsOneBedroomHouse(RoomPropPlacementTool.Session session) =>
        RoomsNamed(session, "Bedroom").Count == 1;

    /// <summary>The largest bedroom in a staged building, which is the rule the tool itself uses.</summary>
    private static RoomScan.RoomCandidate MainBedroom(RoomPropPlacementTool.Session session)
    {
        RoomScan.RoomCandidate best = null;
        var bestArea = 0f;

        foreach (var room in RoomsNamed(session, "Bedroom"))
        {
            var area = room.Interior.width * room.Interior.height;
            if (best != null && area <= bestArea)
                continue;

            best = room;
            bestArea = area;
        }

        return best;
    }

    private static List<RoomScan.RoomCandidate> RoomsNamed(
        RoomPropPlacementTool.Session session, string prefix)
    {
        var found = new List<RoomScan.RoomCandidate>(8);
        if (session?.Rooms == null)
            return found;

        foreach (var room in session.Rooms)
            if (room.RoomName != null &&
                room.RoomName.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase))
                found.Add(room);

        return found;
    }

    /// <summary>The placer's own frame for a room: origin at its corner, which is what localPosition reads in.</summary>
    private static Rect LocalRect(RoomScan.RoomCandidate room) =>
        new(0f, 0f, room.Interior.width, room.Interior.height);

    /// <summary>
    ///     A placed prop's ROOM-LOCAL XZ, from its position inside the room's furniture folder.
    /// </summary>
    /// <remarks>
    ///     THE FOLDER SITS AT THE ROOM'S CENTRE, NOT ITS CORNER — <c>RoomPropPlacementTool.RoomCentre</c> says so
    ///     in as many words ("so every prop's local position reads as room-centred"). Reading <c>localPosition</c>
    ///     as corner-relative shifts every prop half a room toward the origin, which made 67 of 84 props look like
    ///     they were outside the room and attributed all of them to the two low-coordinate walls.
    /// </remarks>
    private static Vector2 RoomLocal(Rect interior, Vector3 folderLocal) =>
        new(folderLocal.x + interior.width * 0.5f, folderLocal.z + interior.height * 0.5f);

    /// <summary>
    ///     True when a prop's geometry reaches into a doorway's keep-clear zone.
    /// </summary>
    /// <remarks>
    ///     IT ASKS THE PLACER'S OWN GUARD, so the number cannot drift from the rule: <c>BlocksDoorway</c> is what
    ///     every phase tests through <c>ClashesWithAny</c>, and this reports how often it would have fired. A
    ///     re-implementation here would be a second opinion, and the two would eventually disagree.
    /// </remarks>
    private static bool NearDoor(in RoomPlacementRequest request, Transform folder, Rect interior,
        Transform child, Vector2 pivot) =>
        RoomPropPlacer.BlocksDoorway(
            PropRect(folder, interior, child, pivot), request.Doorways, request.DoorFrontClearance);

    /// <summary>A prop's floor rectangle in room-local XZ, from its renderer bounds.</summary>
    /// <remarks>
    ///     From the RENDERER BOUNDS rather than from the pivot, because a pivot is not the centre of a prop's
    ///     footprint on either axis — see <c>RoomPropModule</c>. A prop with no renderer reports a degenerate rect
    ///     at its pivot rather than a guessed extent.
    /// </remarks>
    private static Rect PropRect(Transform folder, Rect interior, Transform child, Vector2 pivot)
    {
        var renderer = child.GetComponentInChildren<Renderer>();
        if (renderer == null)
            return new Rect(pivot.x, pivot.y, 0f, 0f);

        var bounds = renderer.bounds;
        var a = RoomLocal(interior, folder.InverseTransformPoint(bounds.min));
        var b = RoomLocal(interior, folder.InverseTransformPoint(bounds.max));

        return Rect.MinMaxRect(
            Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y),
            Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    /// <summary>
    ///     The metre of floor ahead of the toilet that no ground prop may occupy, in room-local XZ.
    /// </summary>
    /// <remarks>
    ///     THE DIRECTION IS TAKEN FROM THE WALL, NOT FROM THE PROP'S ROTATION. A prop's yaw is its local +Z, which
    ///     for a front-at-minus-Z prop points AT the wall because the 180 that brought its front round is folded into
    ///     it — so reading the rotation put this block inside the plaster and measured nothing. The wall's own inward
    ///     normal is the direction a person stands in whatever the prop's flag says, and it cannot disagree with the
    ///     placer's rule because it is the same vector the placer seats against.
    /// </remarks>
    private static Rect? ToiletBlock(Transform folder, Rect interior)
    {
        var runs = RoomPropPlacer.BuildWallRuns(interior);

        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            if (!Has(child.name, "Toilet"))
                continue;

            var local = RoomLocal(interior, child.localPosition);
            var wall = WallOfPoint(interior, local);
            if (wall < 0)
                return null;

            var normal = runs[wall].InwardNormal;
            var rect = PropRect(folder, interior, child, local);

            var pushX = normal.x * 1.0f;
            var pushZ = normal.y * 1.0f;

            return Rect.MinMaxRect(
                Mathf.Min(rect.xMin, rect.xMin + pushX), Mathf.Min(rect.yMin, rect.yMin + pushZ),
                Mathf.Max(rect.xMax, rect.xMax + pushX), Mathf.Max(rect.yMax, rect.yMax + pushZ));
        }

        return null;
    }

    /// <summary>The placed toilet's own floor rectangle, in room-local XZ.</summary>
    private static Rect OwnRect(Transform folder, Rect interior)
    {
        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            if (!Has(child.name, "Toilet"))
                continue;

            return PropRect(folder, interior, child, RoomLocal(interior, child.localPosition));
        }

        return new Rect(0f, 0f, 0f, 0f);
    }

    /// <summary>The smallest gap between any other floor prop and a keep-clear rectangle. 0 when one is inside it.</summary>
    private static float NearestToBlock(Transform folder, Rect interior, Rect block)
    {
        var nearest = float.MaxValue;

        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            if (Has(child.name, "Toilet") || Has(child.name, "Tissue") || Has(child.name, "Towel"))
                continue;

            var rect = PropRect(folder, interior, child, RoomLocal(interior, child.localPosition));
            var dx = Mathf.Max(block.xMin - rect.xMax, rect.xMin - block.xMax, 0f);
            var dy = Mathf.Max(block.yMin - rect.yMax, rect.yMin - block.yMax, 0f);

            nearest = Mathf.Min(nearest, Mathf.Sqrt(dx * dx + dy * dy));
        }

        return nearest <= float.MaxValue ? nearest : 99f;
    }

    /// <summary>The wall a room-local point is nearest to, which is the wall it stands against.</summary>
    private static int WallOfPoint(Rect interior, Vector2 point)
    {
        var runs = RoomPropPlacer.BuildWallRuns(interior);
        var best = -1;
        var bestGap = float.MaxValue;

        for (var i = 0; i < runs.Count; i++)
        {
            var gap = Mathf.Abs(runs[i].OffAxis(point) - runs[i].WallCoord);
            if (gap >= bestGap)
                continue;

            bestGap = gap;
            best = runs[i].Id;
        }

        return best;
    }

    private static bool NearDoor(in RoomPlacementRequest request, Vector2 point)
    {
        for (var i = 0; i < request.Doorways.Count; i++)
        {
            var gap = Vector2.Distance(request.Doorways[i].Position, point);
            if (gap < request.DoorBand)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Writes a section to <c>artifacts/</c> and LOGS the absolute path and size.
    /// </summary>
    /// <remarks>
    ///     THE LOG IS THE POINT. A run this size outlives the CLI's five-second main-thread budget, so the CLI
    ///     reports a failure while the editor carries on; without a line saying the file was written there is no
    ///     way to tell a finished run from an abandoned one, and a missing artifact looks like a broken check.
    /// </remarks>
    private static string Flush(StringBuilder sb, string fileName)
    {
        var dir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
        Directory.CreateDirectory(dir);

        var path = Path.Combine(dir, fileName);
        File.WriteAllText(path, sb.ToString());
        Debug.Log($"[RoomChecks] wrote {path} ({sb.Length} chars, exists={File.Exists(path)})");
        return sb.ToString();
    }
}
