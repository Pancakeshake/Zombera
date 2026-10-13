using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     THE placement harness. ADOPTS whatever building is staged in Prop Studio, places its bathroom, and
///     measures every placed prop against the room's own geometry.
/// </summary>
/// <remarks>
///     <para>
///     WHY ONE HARNESS. Placement bugs here have repeatedly been sign and axis conventions, and each was
///     diagnosed with a different ad-hoc script — so a fix verified against one table kept failing against
///     the next. Every number a fix depends on is in this one output, computed the same way every run.
///     </para>
///     <para>
///     MEASURE AGAINST ALL FOUR WALLS, NEVER THE NEAREST ONE. An earlier version reported only the wall
///     whose gap was smallest in absolute value, and that hid a real breach: a tub 0.39 m through the +X
///     wall was reported as "-Z, wallClr 0.050" simply because 0.05 &lt; 0.39 — and 0.050 is
///     <c>endInset</c>, so it read as an exact pass. A prop can only be checked against the wall it was
///     SEATED on, which is the wall its yaw turns its back to; that wall is printed as <c>wall(yaw)</c> and
///     its clearance again as <c>backClr</c>. All four are printed so a breach cannot be averaged away.
///     </para>
///     <para>
///     THE YAWS AND PIVOTS ARE IN THE PLACER'S OWN ROOM-LOCAL FRAME — origin at the room's min corner, +x
///     and +z along the room's own axes. That is NOT the room folder's frame and NOT world, and all three
///     differ: the folder is CENTRED, so a folder-local pivot is offset by half the room and comparing one
///     against the request's <c>0..width</c> rect reads as correct while being a room out.
///     </para>
///     <para>
///     THE REFERENCE FOR ORIENTATION IS <c>BathroomLayout_B</c>, hand-authored and instanced in the 3x5
///     building's <c>Bathroom_L0</c> (RoomVolume x -1.5..1.5, z 10.5..13.5) at identity rotation. Four of
///     its props are backed on the -Z wall and all four sit at YAW 0, with their back edges on the wall
///     face to within 4 mm (toilet 10.499, rail 10.497, tissue 10.496, vanity 10.502 against a face at
///     10.500). So a prop backed on the -Z wall — whose inward normal is +Z — is yaw 0, and a prop's depth
///     is its local Z.
///     </para>
/// </remarks>
public static class PlacementHarness
{
    /// <summary>
    ///     The building every number in this file was CALIBRATED on — not the building it measures.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS USED TO BE A REQUIREMENT, AND THE REQUIREMENT OUTLIVED ITS ASSET. The harness insisted the
    ///     staged building be byte-for-byte this prefab and refused otherwise, which was right while the 5x5
    ///     existed: measuring a different building under this file's headings would attribute a 4x6's
    ///     clearances to a room the tables were never tuned for. Then the building-size reorganisation
    ///     removed <c>Residential/5x5</c> altogether and the harness refused on EVERY building there was —
    ///     a diagnostic that cannot run reports nothing, which is worse than one that reports the wrong room.
    ///     </para>
    ///     <para>
    ///     So it is now a LABEL rather than a gate: the staged building is adopted and named, and this one
    ///     names what the thresholds and the expected numbers came from. Keep it pointing at the reference
    ///     the comments quote, and read the CALIBRATED line as "these thresholds were set on that room",
    ///     not "this run measured that room".
    ///     </para>
    /// </remarks>
    private const string CalibratedOn =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x5/" +
        "Residential_1_Bedroom_5x5.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    /// <summary>Clearances are read to the millimetre; past this a gap is a real breach.</summary>
    private const float Tolerance = 0.0025f;

    /// <summary>How far a measured world span may differ from the module's declared span and still match.</summary>
    private const float SpanTolerance = 0.05f;

    private static readonly string[] Walls = { "-X", "+X", "-Z", "+Z" };

    /// <summary>The room's world footprint plus its floor plane, as an axis-aligned box.</summary>
    private readonly struct RoomBox
    {
        internal readonly float MinX, MaxX, MinZ, MaxZ, FloorY;

        internal RoomBox(float minX, float maxX, float minZ, float maxZ, float floorY)
        {
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
            FloorY = floorY;
        }
    }

    /// <summary>One placed prop, measured once so both tables describe the same object.</summary>
    private readonly struct Prop
    {
        internal readonly string Name;
        internal readonly Bounds Bounds;
        internal readonly float Yaw;
        internal readonly Vector3 RoomLocal;

        internal Prop(string name, Bounds bounds, float yaw, Vector3 roomLocal)
        {
            Name = name;
            Bounds = bounds;
            Yaw = yaw;
            RoomLocal = roomLocal;
        }
    }

    public static string Run()
    {
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        if (palette == null)
            return "no palette at " + Palette;

        var session = Acquire(RoomPropPlacementTool.DefaultCellSize, out var how);
        if (session?.Root == null)
            return how;

        var room = FindRoom(session, palette.roomTypeName);
        if (room == null)
            return how + "\nno " + palette.roomTypeName + " in the staged building";

        // The request the TOOL would build, so the printed targets are the placer's real inputs rather
        // than a copy of the defaults that can drift away from the palette.
        var request = RoomPropPlacementTool.BuildRequestForDiagnostics(room, palette, true);
        var result = RoomPropPlacementTool.Place(session, room, palette, true);
        var root = session.Root.transform;

        var sb = new StringBuilder(4096);
        var box = MeasureRoom(room, root);

        sb.AppendLine(how);
        sb.AppendLine($"ROOM      {room.Label}  cells={room.CellsX}x{room.CellsZ}  " +
                      $"doorways={room.Doorways.Count} windows={room.Windows.Count}");
        AppendInsets(sb, room);
        sb.AppendLine($"PLACED    {result.Placed}  ({result.Reason})");
        sb.AppendLine($"SEED      {request.Seed}   (0 = every room of this size places identically)");
        sb.AppendLine($"PLANES    floor y={box.FloorY:F3}   x=[{box.MinX:F3}..{box.MaxX:F3}]   " +
                      $"z=[{box.MinZ:F3}..{box.MaxZ:F3}]");
        sb.AppendLine($"TARGETS   wallBack={request.WallBackGap:F3}  " +
                      $"freestanding={request.FreestandingGap:F3}  " +
                      $"endInset={request.EndInset:F3}  moduleGap={request.ModuleGap:F3}");
        sb.AppendLine();

        var container = RoomPropPlacementTool.FindRoomFolder(session, room);
        var props = container == null ? new List<Prop>(0) : CollectProps(container, root, room);

        AppendFloor(sb, box, container);
        if (container == null)
            return sb.ToString() + "no room folder";

        var modules = palette.BuildModules();

        AppendSeating(sb, props, modules, box);
        AppendOverlaps(sb, props, box);
        AppendAxes(sb, props, modules, box);
        AppendModules(sb, modules);
        AppendVariety(sb, session, room, palette);

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>
    ///     Places the SAME room under several seeds, so "two rooms of this size differ" is checkable from
    ///     this output rather than asserted from the code.
    /// </summary>
    /// <remarks>
    ///     This is the check that was missing: the placer's randomisation was implemented and verified in
    ///     isolation while nothing in the generator path set the seed, so it never ran and every room of a
    ///     given size came out byte-identical. A single row here repeating across seeds is that failure.
    /// </remarks>
    private static void AppendVariety(
        StringBuilder sb, RoomPropPlacementTool.Session session, RoomScan.RoomCandidate room,
        RoomPropPalette palette)
    {
        const int Seeds = 8;

        sb.AppendLine("VARIETY - one room placed under 8 seeds. Every row is measured, because a seed is only");
        sb.AppendLine("          allowed to choose among arrangements that are already correct — see FAULTS.");
        sb.AppendLine("          Door avoidance is OFF: the rule wanted is the door FRAME and LEAF kept clear, not");
        sb.AppendLine("          the whole wall, so every seed must clear the doorway on its own merits.");
        sb.AppendLine("seed  placed  layout (prefab @ the wall its back is to)");

        var distinct = new HashSet<string>();
        var breaches = new Dictionary<string, int>();
        var bad = 0;

        for (var seed = 0; seed < Seeds; seed++)
        {
            var result = RoomPropPlacementTool.Place(session, room, palette, false, seed);
            var layout = DescribeLayout(result.Placements, palette.BuildModules());
            distinct.Add(layout);

            var box = MeasureRoom(room, session.Root.transform);
            var faults = DescribeFaults(sb, session, room, box, breaches);
            if (faults.Length > 0)
                bad++;

            sb.AppendLine($"{seed,4}  {result.Placed,6}  {layout}{faults}");
        }

        // Leave the room dressed by the seed the tables above describe, so a screenshot taken after this
        // run matches the seating table rather than the last row of the sweep.
        RoomPropPlacementTool.Place(session, room, palette, false, 0);

        sb.AppendLine($"{distinct.Count} distinct layout(s) from {Seeds} seeds" +
                      (distinct.Count > 1 ? string.Empty : "   <-- NO VARIETY"));

        if (bad > 0)
        {
            sb.AppendLine($"{bad} of {Seeds} seeds placed a room with a fault, by piece:");
            var names = new List<string>(breaches.Keys);
            names.Sort(System.StringComparer.Ordinal);
            foreach (var name in names)
                sb.AppendLine($"    {name,-24} {breaches[name]} seed(s)");
        }

        sb.AppendLine();
    }

    /// <summary>
    ///     Measures the props in the room folder right now and reports any that are inside a solid.
    /// </summary>
    /// <remarks>
    ///     THE CHECK THAT MAKES RANDOMISATION SAFE. A seed is only allowed to choose among arrangements that
    ///     were already correct, so a seed that produces a breach is a bug in the CHOICE, not a bad roll — and
    ///     without this the harness reported every seed as a fine layout while one of them had a shower tray
    ///     0.126 m through a wall. Reuses the seating table's own footprint arithmetic.
    /// </remarks>
    /// <summary>
    ///     How far a prop overlaps the keep-clear span of one doorway, in metres of run; 0 when it is clear.
    /// </summary>
    /// <remarks>
    ///     THE DOORWAY IS IDENTIFIED WITH ITS OWN WALL FIRST. A doorway is a point in the room's plan, so a
    ///     distance test in plan would flag a towel rail on the opposite wall at the same height — and a wall
    ///     is what a door is a hole in. The prop's own contact wall is used, which is the wall its geometry is
    ///     against, so a prop standing in the middle of the room is not attributed to a door either.
    /// </remarks>
    private static float DoorOverlap(RoomScan.RoomCandidate room, in Prop p, Vector2 doorway)
    {
        var b = p.Bounds;
        var origin = room.LocalOrigin;

        // The prop's contact wall, and the doorway's, both in room-local terms.
        var propMinX = b.min.x - origin.x;
        var propMaxX = b.max.x - origin.x;
        var propMinZ = b.min.z - origin.z;
        var propMaxZ = b.max.z - origin.z;
        var width = room.Interior.width;
        var depth = room.Interior.height;

        var gaps = new[] { propMinX, width - propMaxX, propMinZ, depth - propMaxZ };
        var propWall = 0;
        for (var i = 1; i < gaps.Length; i++)
            if (gaps[i] < gaps[propWall])
                propWall = i;

        var doorGaps = new[] { doorway.x, width - doorway.x, doorway.y, depth - doorway.y };
        var doorWall = 0;
        for (var i = 1; i < doorGaps.Length; i++)
            if (doorGaps[i] < doorGaps[doorWall])
                doorWall = i;

        if (propWall != doorWall)
            return 0f;

        // Same wall: compare along the run. In THIS table's order — "-X", "+X", "-Z", "+Z" — the walls that
        // run along X are the two ±Z ones. Getting that backwards compares a prop's X span against a door in a
        // Z wall and reports an overlap for a prop at the far end of the room.
        var runsAlongX = propWall >= 2;
        var propFrom = runsAlongX ? propMinX : propMinZ;
        var propTo = runsAlongX ? propMaxX : propMaxZ;
        var doorAt = runsAlongX ? doorway.x : doorway.y;
        var doorFrom = doorAt - DoorHalfWidth;
        var doorTo = doorAt + DoorHalfWidth;

        // A PROP SEATED AT THE BAND EDGE IS CLEAR, not on the door: the placer puts it exactly DoorBand from
        // the doorway, so the overlap is zero to within float dust, and reporting that as a fault makes a
        // correct room look broken. Measured: the vanity at 0.000 m on two seeds — the boundary, not a breach.
        return Mathf.Min(propTo, doorTo) - Mathf.Max(propFrom, doorFrom) - Tolerance;
    }

    /// <summary>
    ///     Half the span kept clear around a recorded doorway, in metres of run — the door frame and leaf, NOT
    ///     the whole wall.
    /// </summary>
    private const float DoorHalfWidth = 0.7f;

    private static string DescribeFaults(
        StringBuilder sb, RoomPropPlacementTool.Session session, RoomScan.RoomCandidate room,
        in RoomBox box, Dictionary<string, int> breaches)
    {
        var container = RoomPropPlacementTool.FindRoomFolder(session, room);
        if (container == null)
            return string.Empty;

        var report = new StringBuilder(64);
        var props = CollectProps(container, session.Root.transform, room);

        foreach (var p in props)
        {
            var clearance = new float[Walls.Length];
            for (var i = 0; i < Walls.Length; i++)
                clearance[i] = WallClearance(p.Bounds, box, i);

            // A PROP "ON A DOOR" IS ON THE DOOR'S OWN WALL, at the door's own position along it. A prop on the
            // opposite wall at the same height is not on the door, which is why the check is per wall and not
            // a distance to the doorway in plan.
            for (var d = 0; d < room.Doorways.Count; d++)
            {
                var overlap = DoorOverlap(room, p, room.Doorways[d].Position);
                if (overlap <= 0f)
                    continue;

                if (report.Length == 0)
                    report.Append("   FAULTS:");

                report.Append($" {p.Name} {overlap:F3} m ON A DOORWAY;");
                breaches.TryGetValue(p.Name + " on a doorway", out var onDoor);
                breaches[p.Name + " on a doorway"] = onDoor + 1;
            }

            for (var i = 0; i < clearance.Length; i++)
            {
                if (clearance[i] >= -Tolerance)
                    continue;

                if (report.Length == 0)
                    report.Append("   FAULTS:");

                report.Append($" {p.Name} {clearance[i]:F3} through {Walls[i]};");
                breaches.TryGetValue(p.Name, out var n);
                breaches[p.Name] = n + 1;
            }

            if (p.Bounds.min.y - box.FloorY < -Tolerance)
            {
                if (report.Length == 0)
                    report.Append("   FAULTS:");

                report.Append($" {p.Name} sunken;");
                breaches.TryGetValue(p.Name, out var n);
                breaches[p.Name] = n + 1;
            }
        }

        return report.ToString();
    }

    private static string DescribeLayout(
        List<RoomPropPlacement> placements, IReadOnlyList<RoomPropModule> modules)
    {
        var sb = new StringBuilder(128);
        foreach (var p in placements)
        {
            if (sb.Length > 0)
                sb.Append(" | ");

            sb.Append(p.Prefab).Append('@').Append(WallFromYaw(p.Yaw, IsFrontNegativeZ(modules, p.Prefab)));
        }

        return sb.ToString();
    }

    private static RoomScan.RoomCandidate FindRoom(
        RoomPropPlacementTool.Session session, string roomName)
    {
        foreach (var candidate in session.Rooms)
            if (string.Equals(candidate.RoomName, roomName, System.StringComparison.OrdinalIgnoreCase))
                return candidate;

        return null;
    }

    /// <summary>
    ///     Runs the harness, staging the reference building first when the studio holds nothing.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE HARNESS CANNOT ALWAYS ADOPT, AND AN EMPTY STUDIO IS NOT AN ERROR. The studio is a workbench:
    ///     a diagnostic that stages and then discards — <c>DiagPlacedProps</c> ends in
    ///     <c>RoomPropPlacementTool.Discard()</c> — leaves it empty, and so does closing Unity with the
    ///     staged copy unsaved. Measured: this harness was written, the studio was then emptied by exactly
    ///     that pattern, and the run refused with nothing to measure.
    ///     </para>
    ///     <para>
    ///     SCRIPT-ONLY ENTRY POINTS EXIST BECAUSE THE CLI CANNOT BIND AN OVERLOAD WITH AN OPTIONAL PARAMETER
    ///     BEFORE AN <c>out</c>. <see cref="Run"/> adopts and never stages; this stages only when there is
    ///     nothing to adopt. Neither ever replaces a building that is already staged, because that copy may
    ///     be the user's own hand-dressed work — the mistake that destroyed one.
    ///     </para>
    /// </remarks>
    public static string RunStagingIfEmpty()
    {
        if (PropStudioScene.IsOpen && FindStagedRoot() == null)
        {
            var path = PreferredBuildingPath();
            if (path == null)
                return "REFUSED: nothing is staged and no building prefab could be found to stage";

            var session = RoomPropPlacementTool.Stage(
                path, RoomPropPlacementTool.DefaultCellSize, false, out var message);
            if (session?.Root == null)
                return "REFUSED: staging " + path + " failed - " + message;
        }

        return Run();
    }

    /// <summary>
    ///     The building this repo actually has for the harness to measure, preferring the calibrated one.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE CALIBRATED REFERENCE IS ALLOWED TO BE GONE. <c>Residential/5x5</c> was deleted by the
    ///     building-size reorganisation while this file kept naming it, so a harness that requires it cannot
    ///     run at all — which is how a diagnostic goes quiet and a subsystem goes unmeasured. It is preferred
    ///     when present and skipped when not; the ADOPTED line names whichever building was measured, so a
    ///     substituted one is visible rather than silent.
    ///     </para>
    ///     <para>
    ///     A RESIDENTIAL BUILDING IS PREFERRED OVER ANY BUILDING, and that ordering is load-bearing rather
    ///     than cosmetic. MEASURED: with a plain alphabetical fallback the harness picked
    ///     <c>CityCore/CityCore_SkyScraper_6x4</c> and staged it — 350 rooms, a run that blew past the CLI's
    ///     30 s ceiling and was still going. This harness places ONE bathroom and measures it against a room
    ///     the tables were tuned on, so a building whose scale is nothing like that room is the wrong
    ///     default even when it is a valid prefab. The residential set is the small hand-authored one.
    ///     </para>
    /// </remarks>
    private static string PreferredBuildingPath()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(CalibratedOn) != null)
            return CalibratedOn;

        const string Root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
        var residential = FirstPrefabUnder(Root + "/Residential");
        return residential ?? FirstPrefabUnder(Root);
    }

    /// <summary>The first prefab under a folder, sorted so the choice is stable across runs.</summary>
    private static string FirstPrefabUnder(string folder)
    {
        if (!AssetDatabase.IsValidFolder(folder))
            return null;

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
        var paths = new List<string>(guids.Length);

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", System.StringComparison.Ordinal))
                paths.Add(path);
        }

        if (paths.Count == 0)
            return null;

        paths.Sort(System.StringComparer.Ordinal);
        return paths[0];
    }

    /// <summary>The staged building root, or null when the studio holds none.</summary>
    private static GameObject FindStagedRoot()
    {
        var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
        for (var i = 0; i < roots.Length; i++)
            if (roots[i] != null && roots[i].name.EndsWith("_Stage", System.StringComparison.Ordinal))
                return roots[i];

        return null;
    }

    /// <summary>
    ///     The building already staged in Prop Studio, ADOPTED rather than re-staged.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS HARNESS USED TO STAGE, WITH <c>clearPrevious: true</c>, and that is destructive: staging
    ///     clears every <c>*_Stage</c> root in the scene, so running the harness deleted the building that
    ///     was already there — including one the user had dressed by hand. Adopting measures the same room
    ///     and touches nothing.
    ///     </para>
    ///     <para>
    ///     IT ADOPTS ANY BUILDING, and reports which one in each line it prints. It used to REFUSE unless the
    ///     staged building was <see cref="CalibratedOn" />, and that check was right about the risk — a 4x6
    ///     measured under tables tuned on a 3x6 bathroom misattributes its clearances — but it identified the
    ///     reference by asset path, and the reorganisation deleted that asset. The rule it was enforcing is
    ///     not "refuse", it is "never measure silently": a building that cannot be named is refused, one that
    ///     can is measured and named. The refusal is kept for the two cases where nothing can be named at
    ///     all — the studio is not the active scene, or it holds no staged root.
    ///     </para>
    /// </remarks>
    private static RoomPropPlacementTool.Session Acquire(float cellSize, out string how)
    {
        how = "REFUSED: Prop Studio is not the active scene, so there is nothing staged to measure";
        if (!PropStudioScene.IsOpen)
            return null;

        var staged = FindStagedRoot();
        if (staged == null)
        {
            how = "NOTHING TO MEASURE: Prop Studio holds no staged building ('*_Stage'), so no table " +
                  "below describes anything. Run PlacementHarness.RunStagingIfEmpty to stage the " +
                  "calibrated building first, or stage one from the tool window.";
            return null;
        }

        how = DescribeStaged(staged);
        return RoomPropPlacementTool.Adopt(staged, cellSize);
    }

    /// <summary>
    ///     Names the building being measured, and says whether it is the reference the tables were set on.
    /// </summary>
    /// <remarks>
    ///     THE PATH IS THE POINT. The stage root is a scene instance, so its name is whatever the stage
    ///     operation called it and two buildings can carry the same footprint; the source asset path is what
    ///     says which prefab this actually is. Printing it is what makes adopting an arbitrary building safe
    ///     to read: every clearance below belongs to the building named right here.
    /// </remarks>
    private static string DescribeStaged(GameObject staged)
    {
        var source = PrefabUtility.GetCorrespondingObjectFromSource(staged);
        var path = source == null ? null : AssetDatabase.GetAssetPath(source);
        var name = string.IsNullOrEmpty(path)
            ? staged.name
            : System.IO.Path.GetFileNameWithoutExtension(path);

        var calibrated = string.Equals(path, CalibratedOn, System.StringComparison.Ordinal)
            ? "  CALIBRATED: yes (this is the reference the thresholds and comments quote)"
            : "  CALIBRATED: no — thresholds were set on " +
              System.IO.Path.GetFileNameWithoutExtension(CalibratedOn) + ", so read every number as a " +
              "measurement of THIS room rather than a pass/fail against that one";

        return $"ADOPTED   '{staged.name}' ({name}) in place; nothing was instantiated or discarded." +
               calibrated;
    }

    /// <summary>
    ///     The volume's rectangle against the one that was measured, so the wall reading is visible.
    /// </summary>
    /// <remarks>
    ///     THIS IS THE NUMBER THAT EXPLAINS A BURIED PROP. The bounds are a floor plan and the plaster can
    ///     stand a decimetre inside them, which is invisible in the scene — nothing draws the rectangle.
    ///     Every clearance in the tables below is measured from the MEASURED rectangle, so a row reading
    ///     <c>ok</c> now means the prop is against the wall rather than against a bound outside it.
    /// </remarks>
    private static void AppendInsets(StringBuilder sb, RoomScan.RoomCandidate room)
    {
        if (room.Volume == null)
            return;

        var min = room.Volume.boundsMin;
        var max = room.Volume.boundsMax;
        var insets = room.WallInsets ?? new float[RoomWallProbe.WallCount];

        sb.AppendLine($"INTERIOR  volume x=[{min.x:F3}..{max.x:F3}] z=[{min.z:F3}..{max.z:F3}]  ->  " +
                      $"measured x=[{room.Interior.xMin:F3}..{room.Interior.xMax:F3}] " +
                      $"z=[{room.Interior.yMin:F3}..{room.Interior.yMax:F3}]");
        sb.AppendLine($"WALLS     inset(-Z {insets[0]:F3}, +X {insets[1]:F3}, +Z {insets[2]:F3}, " +
                      $"-X {insets[3]:F3}) = how far the plaster stands inside each bound");
    }

    /// <summary>
    ///     The room's world footprint, from ALL FOUR corners rather than from the origin plus a size — the
    ///     origin-plus-size form is only right while the building root is unrotated.
    /// </summary>
    private static RoomBox MeasureRoom(RoomScan.RoomCandidate room, Transform root)
    {
        var w = room.Interior.width;
        var h = room.Interior.height;

        var a = room.ToWorld(root, Vector3.zero);
        var b = room.ToWorld(root, new Vector3(w, 0f, 0f));
        var c = room.ToWorld(root, new Vector3(0f, 0f, h));
        var d = room.ToWorld(root, new Vector3(w, 0f, h));

        return new RoomBox(
            Mathf.Min(Mathf.Min(a.x, b.x), Mathf.Min(c.x, d.x)),
            Mathf.Max(Mathf.Max(a.x, b.x), Mathf.Max(c.x, d.x)),
            Mathf.Min(Mathf.Min(a.z, b.z), Mathf.Min(c.z, d.z)),
            Mathf.Max(Mathf.Max(a.z, b.z), Mathf.Max(c.z, d.z)),
            room.FloorY);
    }

    /// <summary>
    ///     The objects the placer actually placed, which are the room folder's own children.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A PLACED OBJECT IS A DECISION, AND A DESCENDANT OF ONE IS NOT. The placer chooses a wall, a run and
    ///     a yaw for each module and instantiates it; everything below that is the prefab's own build, at
    ///     offsets its author chose and no rule of this subsystem can change. Measuring those as if they were
    ///     fixtures produces rows that no fix can act on.
    ///     </para>
    ///     <para>
    ///     THE OBJECT THAT MADE CHILDREN TEMPTING IS A TOP-LEVEL PROP ANYWAY. What motivated descending was
    ///     the wash basin, which measured 0.076 m inside the plaster on 3 of 8 seeds — and the basin is its
    ///     own placed object with its own entry in the catalog, NOT a child of the vanity. Measured from the
    ///     prefabs: <c>WashBasin05</c> is a separate asset whose root holds the model and the faucet, and
    ///     <c>BathroomVanity05</c> contains no basin at all. So it is enumerated here, seated, aimed at its
    ///     own wall and checked like any other fixture, with no descent needed.
    ///     </para>
    ///     <para>
    ///     A CHILD IS ALSO NOT ALWAYS A SEPARATE SHAPE. <c>Toilet02_model</c> sits directly under
    ///     <c>Toilet02</c> carrying the same meshes at the same offsets, so a walk that reported both listed
    ///     one shape twice and the OVERLAP table then reported the toilet clashing with itself. MEASURED with
    ///     that walk: 13 rows for a 5-prop room and 21 "clashes" that were all a prop against its own body.
    ///     </para>
    /// </remarks>
    private static List<Prop> CollectProps(
        Transform container, Transform root, RoomScan.RoomCandidate room)
    {
        var props = new List<Prop>(8);
        var origin = room.LocalOrigin;

        foreach (Transform child in container)
        {
            // The renderer union of the whole subtree, so a fixture whose meshes live under a model node is
            // measured by its real extents rather than by an empty parent transform.
            var bounds = BoundsOf(child);
            if (bounds == null)
                continue;

            props.Add(new Prop(
                child.name, bounds.Value, LocalYaw(child, root),
                root.InverseTransformPoint(child.position) - origin));
        }

        return props;
    }

    /// <summary>Union of a whole subtree's renderer bounds, or null when it holds no renderer.</summary>
    private static Bounds? BoundsOf(Transform t)
    {
        var renderers = t.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return null;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds;
    }

    /// <summary>
    ///     Yaw relative to the BUILDING, because the placer emits its yaws in the room-local frame and that
    ///     frame shares the building root's rotation.
    /// </summary>
    private static float LocalYaw(Transform t, Transform root) =>
        (Quaternion.Inverse(root.rotation) * t.rotation).eulerAngles.y;

    /// <summary>
    ///     The surface the props physically stand on, by raycasting down through the room.
    /// </summary>
    /// <remarks>
    ///     THIS IS THE ONLY WAY TO SETTLE WHETHER <c>FloorY</c> IS THE VISIBLE FLOOR. A prop's seating is
    ///     measured against the room volume's authored plane, so if the floor MESH's top surface sits above
    ///     that plane then every prop in every building is sunk into the visible floor by the difference —
    ///     and no amount of reading the placer's arithmetic can show it, because the placer is behaving
    ///     correctly against the value it is given. Hits on the room's own props are excluded, so a prop
    ///     standing in a sample column cannot be mistaken for floor geometry above the plane.
    /// </remarks>
    private static void AppendFloor(StringBuilder sb, in RoomBox box, Transform propsRoot)
    {
        const float Skim = 0.001f;

        var columns = 0;
        var withSurface = 0;
        var topAtOrBelow = float.MinValue;
        var topAbove = float.MinValue;
        var centreHits = new List<string>(4);

        // A 3x3 grid inset from the walls, so a sample lands on floor rather than on wall geometry.
        foreach (var u in new[] { 0.25f, 0.5f, 0.75f })
        foreach (var v in new[] { 0.25f, 0.5f, 0.75f })
        {
            columns++;

            var x = Mathf.Lerp(box.MinX, box.MaxX, u);
            var z = Mathf.Lerp(box.MinZ, box.MaxZ, v);
            var column = Physics.RaycastAll(
                new Vector3(x, box.FloorY + 2f, z), Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore);

            var found = false;
            foreach (var hit in column)
            {
                if (propsRoot != null && hit.collider.transform.IsChildOf(propsRoot))
                    continue;

                found = true;
                if (hit.point.y > box.FloorY + Skim)
                    topAbove = Mathf.Max(topAbove, hit.point.y);
                else
                    topAtOrBelow = Mathf.Max(topAtOrBelow, hit.point.y);

                // NAME WHAT EACH SURFACE IS, in one column, so "which one is the floor?" is answerable from
                // the output instead of by guessing from two Y values.
                if (u == 0.5f && v == 0.5f && centreHits.Count < 6)
                    centreHits.Add($"y={hit.point.y:F3} {hit.collider.transform.name}");
            }

            if (found)
                withSurface++;
        }

        if (withSurface == 0)
        {
            sb.AppendLine($"FLOOR     no collider under the room ({columns} column(s) cast, all missed) — " +
                          "the props cannot be checked against a real surface");
            sb.AppendLine();
            return;
        }

        sb.AppendLine($"FLOOR     surface at/below FloorY: " +
                      $"{(topAtOrBelow == float.MinValue ? "none" : $"y={topAtOrBelow:F3}")}   " +
                      $"({withSurface}/{columns} columns)");

        sb.AppendLine(topAbove == float.MinValue
            ? $"          nothing above FloorY={box.FloorY:F3}, so props bottom on the visible floor"
            : $"          MESH ABOVE FloorY: y={topAbove:F3}, i.e. {topAbove - box.FloorY:F3} above the " +
              "authored plane — every prop is sunk into the visible floor by that much");

        foreach (var hit in centreHits)
            sb.AppendLine($"          centre column hit {hit}");

        sb.AppendLine();
    }

    /// <summary>
    ///     Each placed prop against the room's four walls, with the aim the placer chose for it.
    /// </summary>
    /// <remarks>
    ///     THE AIM IS A PROPERTY OF THE PLACED OBJECT, and every row here is one. An earlier version walked
    ///     into each fixture's children and judged them too, which invented an expectation for pieces that
    ///     were instantiated with their parent and reported <c>CHECK aim -Z vs contact +Z</c> for a correctly
    ///     seated basin — a verdict that reads as a facing bug and is not one. What is checked is what the
    ///     placer decided: floor clearance, all four wall clearances, and the wall it aimed at.
    /// </remarks>
    private static void AppendSeating(
        StringBuilder sb, List<Prop> props, IReadOnlyList<RoomPropModule> modules, in RoomBox box)
    {
        sb.AppendLine("SEATING - floorClr should be 0.000 and backClr +wallBack; NEGATIVE = inside a solid.");
        sb.AppendLine("          aim is the wall the placer chose; contact is where the geometry actually is.");
        sb.AppendLine("prop                 yaw   aim  contact   roomLocal (x,      y,      z)   " +
                      "floorClr   backClr      -X      +X      -Z      +Z   verdict");

        foreach (var p in props)
        {
            var floorClr = p.Bounds.min.y - box.FloorY;
            var clearance = new float[Walls.Length];
            for (var i = 0; i < Walls.Length; i++)
                clearance[i] = WallClearance(p.Bounds, box, i);

            var aim = FindModule(modules, p.Name).IsValid
                ? WallFromYaw(p.Yaw, IsFrontNegativeZ(modules, p.Name))
                : null;

            var contact = Walls[ContactWall(clearance)];
            var backClr = aim == null ? 0f : clearance[WallIndex(aim)];

            sb.AppendLine($"{p.Name,-20} {p.Yaw,4:F0}  {aim ?? "-",4}  {contact,7}   " +
                          $"({p.RoomLocal.x,6:F3},{p.RoomLocal.y,6:F3},{p.RoomLocal.z,7:F3})   " +
                          $"{floorClr,8:F3}  {backClr,8:F3}  " +
                          $"{clearance[0],7:F3} {clearance[1],7:F3} {clearance[2],7:F3} {clearance[3],7:F3}   " +
                          $"{SeatingVerdict(floorClr, clearance, aim, contact)}");
        }

        sb.AppendLine();
    }

    /// <summary>
    ///     The thinnest dimension, in metres, at which two intersecting boxes are called an authored SEAM
    ///     rather than a clash.
    /// </summary>
    /// <remarks>
    ///     RENDERER BOUNDS ARE NOT THE MESH. Every bounds here is the union of a prop's renderer bounds, so
    ///     two pieces that are visually flush — a basin seated on a vanity top — have boxes that overlap by a
    ///     hair, and the exact figure is whatever slack the renderer bounds carry rather than anything
    ///     authored. 10 mm is above that slack and far below any clash worth reporting: the real one this
    ///     table caught was 0.614 x 0.337 m of shared FLOOR.
    /// </remarks>
    private const float SeamThickness = 0.010f;

    /// <summary>
    ///     Every pair of placed props whose measured boxes intersect, split into real clashes and seams.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE CHECK NOTHING ELSE HERE MAKES. Floor clearance, wall clearance and axis assignment can all
    ///     read clean while two fixtures sit inside each other, because each is correctly seated on its OWN
    ///     wall — only prop-against-prop sees it. Measured on the 5x5 the first time this ran: a toilet on -X
    ///     and a vanity on -Z shared 0.61 x 0.34 m of floor, and every other column said `ok`.
    ///     Height is tested as well, so a towel rail mounted above a bath is not reported as a clash.
    ///     </para>
    ///     <para>
    ///     AN AUTHORED SEAM IS REPORTED SEPARATELY, NOT SWALLOWED. A basin seats ON its vanity: measured on
    ///     the staged 4x6, <c>WashBasin05</c> bottoms at 0.885 against a vanity top at 0.895 and the two share
    ///     0.521 x 0.500 x 0.005 m. That is 5 mm through one axis and half a square metre through the others,
    ///     which is a seat, not two fixtures fighting for the same floor. Counting it as a clash is how a
    ///     reader learns to skip this table — and this table is the only thing standing between a seed and
    ///     two props sharing a corner. So a pair whose SMALLEST overlap is under
    ///     <see cref="SeamThickness" /> is listed as a seam and does not fail the room; anything else does.
    ///     </para>
    /// </remarks>
    private static void AppendOverlaps(StringBuilder sb, List<Prop> props, in RoomBox box)
    {
        sb.AppendLine("OVERLAP - two fixtures in one place is a defect; a few millimetres is how one piece");
        sb.AppendLine("          is seated on another.");
        var clashes = 0;
        var seams = 0;

        for (var i = 0; i < props.Count; i++)
        for (var j = i + 1; j < props.Count; j++)
        {
            var a = props[i].Bounds;
            var b = props[j].Bounds;

            var w = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
            var d = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
            var h = Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y);

            // The thinnest axis decides. A seat is zero or near-zero through exactly one of the three,
            // because that is the axis the two pieces meet on.
            if (w <= 0f || d <= 0f || h <= 0f)
                continue;

            var thinnest = Mathf.Min(w, Mathf.Min(d, h));

            if (thinnest < SeamThickness)
            {
                seams++;
                sb.AppendLine($"  seam  {props[i].Name} / {props[j].Name} " +
                              $"{w:F3} x {d:F3} x {h:F3} m (thinnest {thinnest:F3})");
                continue;
            }

            clashes++;
            sb.AppendLine($"  CLASH {props[i].Name} and {props[j].Name} share " +
                          $"{w:F3} x {d:F3} x {h:F3} m");
        }

        if (clashes == 0 && seams == 0)
            sb.AppendLine("  none");
        else if (clashes == 0)
            sb.AppendLine($"  NO CLASH between fixtures; {seams} seated seam(s)");
        else
            sb.AppendLine($"  {clashes} CLASHING pair(s) -- two fixtures are inside each other");

        sb.AppendLine();
    }

    private static void AppendAxes(
        StringBuilder sb, List<Prop> props, IReadOnlyList<RoomPropModule> modules, in RoomBox box)
    {
        sb.AppendLine("AXIS ASSIGNMENT - the RUN must land on the CONTACT wall's own axis, the DEPTH across it.");
        sb.AppendLine("prop                 runSpan  depSpan   worldX   worldZ  contact  runOn  verdict");

        foreach (var p in props)
        {
            var module = FindModule(modules, p.Name);
            if (!module.IsValid)
            {
                sb.AppendLine($"{p.Name,-20}   no module in the palette matches this name");
                continue;
            }

            var clearance = new float[Walls.Length];
            for (var i = 0; i < Walls.Length; i++)
                clearance[i] = WallClearance(p.Bounds, box, i);

            var contact = Walls[ContactWall(clearance)];
            var runSpan = module.MaxAlongRun - module.MinAlongRun;
            var depthSpan = module.MaxDepth - module.MinDepth;
            var runsAlongX = WallRunsAlongX(contact);
            var runWorld = runsAlongX ? p.Bounds.size.x : p.Bounds.size.z;
            var depthWorld = runsAlongX ? p.Bounds.size.z : p.Bounds.size.x;

            var fits = Mathf.Abs(runWorld - runSpan) <= SpanTolerance &&
                       Mathf.Abs(depthWorld - depthSpan) <= SpanTolerance;

            sb.AppendLine($"{p.Name,-20} {runSpan,7:F3} {depthSpan,8:F3} " +
                          $"{p.Bounds.size.x,8:F3} {p.Bounds.size.z,8:F3}  {contact,7}  " +
                          $"{(runsAlongX ? "X" : "Z"),5}  " +
                          $"{(fits ? "ok" : "SIDEWAYS - the run is across the wall, not along it")}");
        }

        sb.AppendLine();
    }

    private static void AppendModules(StringBuilder sb, IReadOnlyList<RoomPropModule> modules)
    {
        sb.AppendLine("MODULE EXTENTS (local Z is depth, local X is run, in the prefab's own frame):");
        foreach (var m in modules)
            sb.AppendLine($"  {m.Prefab,-20} run=[{m.MinAlongRun,6:F3}..{m.MaxAlongRun,6:F3}] " +
                          $"depth=[{m.MinDepth,6:F3}..{m.MaxDepth,6:F3}] " +
                          $"wallBacked={m.WallBacked} mount={m.MountHeight:F2}");
    }

    private static RoomPropModule FindModule(IReadOnlyList<RoomPropModule> modules, string propName)
    {
        foreach (var m in modules)
            if (propName.StartsWith(m.Prefab, System.StringComparison.OrdinalIgnoreCase))
                return m;

        return default;
    }

    /// <summary>True when a prop's own front is authored on local -Z, so its yaw reads 180 out.</summary>
    private static bool IsFrontNegativeZ(IReadOnlyList<RoomPropModule> modules, string propName)
    {
        var module = FindModule(modules, propName);
        return module.IsValid && module.FrontIsNegativeZ;
    }

    /// <summary>
    ///     The wall a prop turns its back to, derived from its yaw AND its front datum.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Yaw 0 faces +Z, so a prop whose DEPTH runs along local +Z has an inward normal of
    ///     <c>(sin yaw, cos yaw)</c>. A prop authored with its front on local -Z is the other way round — the
    ///     vanity's drawer and the towel rail's plate are both at negative local Z — and the placer adds 180
    ///     to its yaw, so its inward normal is the negation.
    ///     </para>
    ///     <para>
    ///     IGNORING THE FLAG MADE THIS TABLE LIE. Measured, a vanity correctly seated on the -Z wall with its
    ///     drawers into the room was reported as <c>CHECK aim +Z vs contact -Z</c>, which reads as a facing bug
    ///     and is not one; the same applied to the towel rail. A verdict that cannot be trusted is worse than
    ///     no verdict, because the next real mis-facing hides behind it.
    ///     </para>
    /// </remarks>
    private static string WallFromYaw(float yaw, bool frontIsNegativeZ)
    {
        var rad = (frontIsNegativeZ ? yaw + 180f : yaw) * Mathf.Deg2Rad;
        var nx = Mathf.Sin(rad);
        var nz = Mathf.Cos(rad);

        if (Mathf.Abs(nx) >= Mathf.Abs(nz))
            return nx > 0f ? "-X" : "+X";

        return nz > 0f ? "-Z" : "+Z";
    }

    private static bool WallRunsAlongX(string wall) => wall == "-Z" || wall == "+Z";

    private static int WallIndex(string wall)
    {
        for (var i = 0; i < Walls.Length; i++)
            if (Walls[i] == wall)
                return i;

        return 0;
    }

    /// <summary>How far the prop's nearest geometry is from a wall's face; negative means through it.</summary>
    private static float WallClearance(Bounds b, in RoomBox box, int wallIndex)
    {
        switch (wallIndex)
        {
            case 0: return b.min.x - box.MinX;
            case 1: return box.MaxX - b.max.x;
            case 2: return b.min.z - box.MinZ;
            default: return box.MaxZ - b.max.z;
        }
    }

    /// <summary>
    ///     The wall the prop is physically against: the smallest SIGNED clearance. Taking the smallest
    ///     ABSOLUTE clearance instead is what reported a tub 0.39 m through the +X wall as sitting against
    ///     -Z, whose 0.05 gap was merely smaller in magnitude.
    /// </summary>
    private static int ContactWall(float[] clearance)
    {
        var best = 0;
        for (var i = 1; i < clearance.Length; i++)
            if (clearance[i] < clearance[best])
                best = i;

        return best;
    }

    /// <summary>Verdict for one placed prop: a breach first, then a mis-aim, then whether it aims as asked.</summary>
    private static string SeatingVerdict(float floorClr, float[] clearance, string aim, string contact)
    {
        for (var i = 0; i < clearance.Length; i++)
            if (clearance[i] < -Tolerance)
                return "THROUGH " + Walls[i];

        if (floorClr < -Tolerance)
            return "SUNKEN";

        if (aim == null)
            return "no module in the palette, so no aim to check";

        return aim == contact ? "ok" : $"CHECK aim {aim} vs contact {contact}";
    }
}
