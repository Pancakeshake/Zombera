// Exercises the RANDOMISED kitchen on every real residential prefab, because turning the gate on by default
// changes what every building's kitchen looks like — and so far the shaped path had only ever run on the 4x3.
//
// Each placement is checked against the invariants that no single measurement covers:
//   1. the room is not left empty, and stays inside the 40-prop kitchen budget
//   2. every required prop is present: a sink cabinet with its basin, an oven, a fridge, a hob and a hood
//   3. no floor-standing piece stands outside the room
//   4. no two floor-standing pieces share floor space beyond one socket joint
//   5. NO RUN CROSSES A DOORWAY — the guard that was asked for by name, measured per piece against the
//      doorway's own blocked span on the wall that piece backs onto
//   6. nothing the builder itself flagged (outside its arm, a dropped upper, a failed mate)
//
// Read-only apart from the container it replaces. Writes artifacts/kitchen-random-all.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.BuildingSystem;

public static class KitchenRandomAll
{
    private static readonly (string Name, string Path)[] Buildings =
    {
        ("4x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
                "Residential_1_Bedroom_4x3.prefab"),
        ("3x5", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/" +
                "Residential_1_Bedroom_3x5.prefab"),
        ("4x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
                "Residential_1_Bedroom_4x6_2.prefab"),
    };

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string OutFile = "artifacts/kitchen-random-all.txt";

    private static readonly int[] Seeds = { 0, 1, 2, 3 };

    /// <summary>Mating sockets interpenetrate 10 mm, so a joint-apart overlap is by design.</summary>
    private const float Joint = 0.012f;

    private static StringBuilder _sb;
    private static int _failures;
    private static int _placed;
    private static int _maxProps;

    public static string Run()
    {
        _sb = new StringBuilder(24576);
        _failures = 0;
        _placed = 0;
        _maxProps = 0;

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! palette not found";

        // THE FLAG IS FORCED ON FOR THIS RUN AND RESTORED FROM WHAT WAS FOUND, not from a hard-coded false.
        // Another probe that ends with `palette.randomiseLayout = false` poisons the CACHED ScriptableObject for
        // the rest of the editor session, so a later run reads false while the asset on disk still says 1 — and a
        // verification whose subject is the shaped path then silently measures the legacy one instead. Measured:
        // this run went from "12 placements, 0 failing" to "the 4x6 kitchen is empty" purely from that staleness.
        var authored = palette.randomiseLayout;
        palette.randomiseLayout = true;

        _sb.AppendLine("== RANDOMISED KITCHEN — EVERY REAL PREFAB ==");
        _sb.AppendLine($"palette.randomiseLayout: authored {authored}, forced true for this run");

        foreach (var (name, path) in Buildings)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null)
            {
                _sb.AppendLine($"\n=== {name}: STAGE FAILED ===");
                _failures++;
                continue;
            }

            RoomScan.RoomCandidate kitchen = null;
            foreach (var r in session.Rooms)
                if (r.RoomName != null && r.RoomName.StartsWith("Kitchen"))
                {
                    kitchen = r;
                    break;
                }

            _sb.AppendLine();
            if (kitchen == null)
            {
                _sb.AppendLine($"=== {name}: NO KITCHEN ROOM ({session.Rooms.Count} rooms) ===");
                _failures++;
                continue;
            }

            var request = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchen, palette, true, 0);
            var runs = RoomPropPlacer.BuildWallRuns(request.Interior);
            var blocked = BlockedSpans(request, runs);

            _sb.AppendLine($"=== {name} — kitchen {kitchen.Interior.width:F2} x " +
                           $"{kitchen.Interior.height:F2} m, doors {request.Doorways.Count}, " +
                           $"blockedWalls {request.BlockedWalls} ===");

            var shapes = RoomPropPlacer.PlanShapes(request, 0.4182f, palette.jointOverlap);
            var offered = new StringBuilder();
            foreach (var s in shapes)
                offered.Append($" [{s.Kind} {s.TotalRun:F2}m]");
            _sb.AppendLine($"   shapes offered:{offered}");

            // THE DOORWAY LAYOUT PER WALL, so a crossing can be told apart from a mis-assigned wall. Both frames are
            // printed because they differ on every prefab whose kitchen is not at the building origin, and the
            // planner works in the room-local one.
            _sb.AppendLine($"   request interior (room-local, the frame runs use) " +
                           $"x {request.Interior.xMin:F2}..{request.Interior.xMax:F2} " +
                           $"z {request.Interior.yMin:F2}..{request.Interior.yMax:F2}");
            _sb.AppendLine($"   room in the building (absolute) x {kitchen.Interior.xMin:F2}.." +
                           $"{kitchen.Interior.xMax:F2} z {kitchen.Interior.yMin:F2}.." +
                           $"{kitchen.Interior.yMax:F2}");
            for (var w = 0; w < runs.Count; w++)
            {
                var spans = new StringBuilder();
                foreach (var span in blocked[w])
                    spans.Append($" [{span.Lo:F2}..{span.Hi:F2}]");

                _sb.AppendLine($"   wall {w} runs along {(runs[w].RunsAlongX ? "X" : "Z")}, " +
                               $"plane {runs[w].WallCoord:F2}, run {runs[w].RunStart:F2}..{runs[w].RunEnd:F2}, " +
                               $"doorways{blocked[w].Count}:{spans}");
            }

            foreach (var seed in Seeds)
                Place(name, session, kitchen, palette, request, runs, blocked, seed);
        }

        _sb.AppendLine();
        _sb.AppendLine($"== {_placed} placement(s) checked, {_failures} failing check(s), " +
                      $"largest kitchen {_maxProps} prop(s) against a 40 budget ==");

        palette.randomiseLayout = authored;

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, _sb.ToString());
        return _sb.ToString();
    }

    private static void Place(string building, RoomPropPlacementTool.Session session,
        RoomScan.RoomCandidate kitchen, RoomPropPalette palette, RoomPlacementRequest request,
        List<WallRun> runs, List<List<(float Lo, float Hi)>> blocked, int seed)
    {
        var result = RoomPropPlacementTool.Place(session, kitchen, palette, true, seed);
        var label = $"{building} seed {seed}";
        var root = session.Root.transform;

        if (!result.Ok || result.Placed == 0)
        {
            Fail(label, $"the room came out EMPTY — {result.Reason}");
            return;
        }

        _placed++;
        if (result.Placed > _maxProps)
            _maxProps = result.Placed;

        var folder = RoomPropPlacementTool.FindRoomFolder(session, kitchen);
        if (folder == null || folder.childCount == 0)
        {
            Fail(label, "no container after placing");
            return;
        }

        // ── 1. THE BUDGET ─────────────────────────────────────────────────────────────────────────────────
        if (result.Placed > 40)
            Fail(label, $"{result.Placed} props exceeds the 40 budget");

        // ── 2. THE REQUIRED PROPS ─────────────────────────────────────────────────────────────────────────
        var names = new List<string>(folder.childCount);
        for (var i = 0; i < folder.childCount; i++)
            names.Add(folder.GetChild(i).name);

        var census = new StringBuilder();
        census.Append(Count(names, "Corner") > 0 ? " corner" : " NO-CORNER");
        census.Append(Count(names, "Sink") > 0 ? " sink" : " NO-SINK");
        census.Append(Count(names, "Oven") > 0 ? " oven" : " NO-OVEN");
        census.Append(Count(names, "Refrigerator") > 0 ? " fridge" : " NO-FRIDGE");
        census.Append(Count(names, "GasStove") > 0 ? " hob" : " NO-HOB");
        census.Append(Count(names, "Exhaust") > 0 ? " hood" : " NO-HOOD");

        var missing = census.ToString();
        var required = new[] { "NO-SINK", "NO-OVEN", "NO-FRIDGE", "NO-HOB", "NO-HOOD" };
        foreach (var want in required)
            if (missing.Contains(want))
                Fail(label, $"missing a required prop: {want}");

        // ── 3-6. THE GEOMETRY, ALL OF IT IN THE PLANNER'S OWN FRAME ───────────────────────────────────────
        //
        // EVERY COMPARISON BELOW IS ROOM-LOCAL, because that is the frame `runs`, `BlockedSpans` and
        // `request.Interior` live in. The first version of this probe mixed the two: it measured a piece's box in
        // WORLD coordinates and tested it against `WallRun.WallCoord`, which is ROOM-LOCAL. On the 4x3 that is
        // harmless — its kitchen starts at the building origin, so the two frames coincide — and on the 4x6, whose
        // kitchen is at x 4.50..10.40 z -1.40..4.50, it reported a cabinet on wall 3 as standing in a doorway on
        // wall 0. Six confident failures against a kitchen whose every joint measured 0.000 mm.
        var shift = new Vector3(kitchen.Interior.xMin, kitchen.FloorY, kitchen.Interior.yMin);
        var boxes = new List<(string Name, Bounds Box, bool OnFloor)>(64);
        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            var world = new Bounds();
            var any = false;
            foreach (var r in child.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { world = r.bounds; any = true; }
                else world.Encapsulate(r.bounds);
            }

            if (!any)
                continue;

            var box = ToRoomLocal(world, root, shift);

            // FLOOR-STANDING IS `min.y <= 0.05` IN ROOM-LOCAL, where zero IS the floor. Comparing against
            // `request.FloorY` instead double-counts the storey height once the boxes are room-local: it put the
            // basin, whose underside is 0.11 above the floor, into the floor-standing set, and the check then
            // reported "CabinetBase_A_Sink and Sink01 share floor space" on all twelve placements — a drop-in basin
            // occupying its own cutout, which is what a drop-in basin is.
            boxes.Add((child.name, box, box.min.y <= 0.05f));
        }

        var floor = new List<(string Name, Bounds Box)>(32);
        foreach (var entry in boxes)
        {
            if (entry.OnFloor)
                floor.Add((entry.Name, entry.Box));

            // OUTSIDE THE ROOM, with a 30 mm tolerance: a carcass is 0.60 deep and its back plane seats on the
            // wall face, so its far side legitimately reaches the interior's own coordinate.
            const float Slack = 0.03f;
            if (entry.Box.min.x < request.Interior.xMin - Slack ||
                entry.Box.max.x > request.Interior.xMax + Slack ||
                entry.Box.min.z < request.Interior.yMin - Slack ||
                entry.Box.max.z > request.Interior.yMax + Slack)
                Fail(label, $"'{entry.Name}' stands outside the room " +
                            $"(room-local x {entry.Box.min.x:F2}..{entry.Box.max.x:F2} " +
                            $"z {entry.Box.min.z:F2}..{entry.Box.max.z:F2} " +
                            $"vs x {request.Interior.xMin:F2}..{request.Interior.xMax:F2} " +
                            $"z {request.Interior.yMin:F2}..{request.Interior.yMax:F2})");
        }

        for (var a = 0; a < floor.Count; a++)
            for (var b = a + 1; b < floor.Count; b++)
            {
                var dx = Mathf.Min(floor[a].Box.max.x, floor[b].Box.max.x) -
                         Mathf.Max(floor[a].Box.min.x, floor[b].Box.min.x);
                var dz = Mathf.Min(floor[a].Box.max.z, floor[b].Box.max.z) -
                         Mathf.Max(floor[a].Box.min.z, floor[b].Box.min.z);
                if (dx > Joint && dz > Joint)
                    Fail(label, $"'{floor[a].Name}' and '{floor[b].Name}' share floor space " +
                                $"{dx * 1000f:F0} x {dz * 1000f:F0} mm");
            }

        var crossing = DoorCrossings(floor, blocked, runs);
        foreach (var problem in crossing)
            Fail(label, problem);

        // WHERE THE ARMS ACTUALLY ARE, taken from the builder's own report, so a crossing can be read against the
        // interval the run was supposed to occupy rather than against the wall as a whole — and its own complaints
        // are treated as failures rather than printed and ignored.
        foreach (var line in ShapedArms())
        {
            _sb.AppendLine($"      {label} {line}");

            if (line.Contains("OUTSIDE") || line.Contains("dropped upper") ||
                line.Contains("could not mate") || line.Contains("no shape could be built"))
                Fail(label, $"the builder flagged: {line}");
        }

        _sb.AppendLine($"   seed {seed,-2} placed={result.Placed,-3}{census}  {JointOf(result.Reason)}");
    }

    /// <summary>The shaped report's arm and verdict lines, if it wrote one.</summary>
    private static List<string> ShapedArms()
    {
        var kept = new List<string>(6);
        const string Path = "artifacts/kitchen-shaped.txt";
        if (!File.Exists(Path))
            return kept;

        foreach (var line in File.ReadAllText(Path).Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("── ARM") || t.Contains("arm wall ") || t.Contains("OUTSIDE") ||
                t.Contains("dropped upper") || t.Contains("straight arm wall"))
                kept.Add(t);
        }

        return kept;
    }

    /// <summary>A world-space box expressed in the planner's room-local frame.</summary>
    /// <remarks>
    ///     ALL EIGHT CORNERS ARE MAPPED, not just the two extremes: the building root carries a rotation and a
    ///     position, so subtracting an offset from a world min/max is only correct while that rotation is identity.
    ///     Mapping the corners is the same arithmetic `RoomScan.ToWorld` does in reverse and needs no such
    ///     assumption.
    /// </remarks>
    private static Bounds ToRoomLocal(Bounds world, Transform root, Vector3 shift)
    {
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        for (var corner = 0; corner < 8; corner++)
        {
            var point = new Vector3(
                (corner & 1) == 0 ? world.min.x : world.max.x,
                (corner & 2) == 0 ? world.min.y : world.max.y,
                (corner & 4) == 0 ? world.min.z : world.max.z);

            var local = root.InverseTransformPoint(point) - shift;
            min = Vector3.Min(min, local);
            max = Vector3.Max(max, local);
        }

        return new Bounds((min + max) * 0.5f, max - min);
    }

    /// <summary>The builder's own worst-joint figure, taken from its reason string.</summary>
    /// <remarks>
    ///     TAKEN FROM THE BUILDER, NOT RE-DERIVED HERE. The first version of this probe walked the container's
    ///     children comparing each one's Left socket to the next one's Back socket — two sockets that are not a
    ///     pair — and reported joints of 4913 mm on a run the builder had measured at 0.001 mm. A verification
    ///     harness that invents its own worse measurement is worse than none.
    /// </remarks>
    private static string JointOf(string reason)
    {
        var at = reason.IndexOf("worst joint", System.StringComparison.Ordinal);
        return at < 0 ? "(no joint figure)" : reason.Substring(at).TrimEnd();
    }

    /// <summary>The blocked along-wall span of every doorway, per wall, in the frame BuildWallRuns uses.</summary>
    private static List<List<(float Lo, float Hi)>> BlockedSpans(
        in RoomPlacementRequest request, List<WallRun> runs)
    {
        var blocked = new List<List<(float Lo, float Hi)>>(runs.Count);
        for (var w = 0; w < runs.Count; w++)
            blocked.Add(new List<(float, float)>(4));

        foreach (var doorway in request.Doorways)
            for (var w = 0; w < runs.Count; w++)
            {
                // A doorway belongs to a wall when it lies within a door's half-width of that wall's plane.
                if (Mathf.Abs(runs[w].OffAxis(doorway.Position) - runs[w].WallCoord) > request.DoorBand)
                    continue;

                var along = runs[w].AlongAxis(doorway.Position);
                blocked[w].Add((along - request.DoorBand, along + request.DoorBand));
            }

        return blocked;
    }

    /// <summary>
    ///     Every floor-standing piece whose run crosses a doorway on the wall it backs onto.
    /// </summary>
    /// <remarks>
    ///     THE GUARD ASKED FOR BY NAME — "guard against placing over doors / cutting off at doors and arch way".
    ///     It is checked here rather than trusted from the planner because the planner reasons about INTERVALS in
    ///     room-local coordinates while the piece is seated by sockets in world ones, and a sign error between the
    ///     two frames would leave every interval check passing and a cabinet standing in a door.
    /// </remarks>
    private static List<string> DoorCrossings(
        List<(string Name, Bounds Box)> floor, List<List<(float Lo, float Hi)>> blocked, List<WallRun> runs)
    {
        var found = new List<string>(4);

        foreach (var piece in floor)
            for (var w = 0; w < runs.Count; w++)
            {
                if (blocked[w].Count == 0)
                    continue;

                // Does this piece back onto wall w? Its wall-side face lies on that wall's plane, and its depth
                // runs away from it, so the box reaches the plane but not far past it.
                var plane = runs[w].WallCoord;
                var lo = runs[w].RunsAlongX ? piece.Box.min.z : piece.Box.min.x;
                var hi = runs[w].RunsAlongX ? piece.Box.max.z : piece.Box.max.x;
                if (plane < lo - 0.03f || plane > hi + 0.03f)
                    continue;

                var runLo = runs[w].RunsAlongX ? piece.Box.min.x : piece.Box.min.z;
                var runHi = runs[w].RunsAlongX ? piece.Box.max.x : piece.Box.max.z;

                foreach (var span in blocked[w])
                {
                    var overlap = Mathf.Min(runHi, span.Hi) - Mathf.Max(runLo, span.Lo);
                    if (overlap <= Joint)
                        continue;

                    found.Add($"'{piece.Name}' crosses a doorway on wall {w}: its run " +
                              $"{runLo:F3}..{runHi:F3} overlaps the door's {span.Lo:F3}..{span.Hi:F3} " +
                              $"by {overlap * 1000f:F0} mm");
                }
            }

        return found;
    }

    private static int Count(List<string> names, string fragment)
    {
        var n = 0;
        foreach (var name in names)
            if (name.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                n++;

        return n;
    }

    private static void Fail(string label, string message)
    {
        _failures++;
        _sb.AppendLine($"   !! {label}: {message}");
    }
}
