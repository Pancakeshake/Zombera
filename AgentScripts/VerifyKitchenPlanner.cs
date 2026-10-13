// PURE-LOGIC VERIFICATION for RoomPropPlacer.Kitchen.cs — the corner finder, the wall-solidity predicate and the
// island gate. No scene, no prefabs, no play mode: every assertion here is arithmetic on a Rect, which is the
// whole reason the planner was written as geometry rather than as a builder.
//
// RUN:  unity command run_script --file AgentScripts\VerifyKitchenPlanner.cs --entry VerifyKitchenPlanner.Run
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Editor;

public static class VerifyKitchenPlanner
{
    private static int _failures;
    private static StringBuilder _sb;

    // A 2x2-cell room: the footprint the shipped Kitchen_2x2 layout targets.
    private static readonly Rect Room6x6 = new(0f, 0f, 6f, 6f);

    public static string Run()
    {
        _failures = 0;
        _sb = new StringBuilder(8192);

        _sb.AppendLine("== RoomPropPlacer.Kitchen — pure-logic verification ==");
        _sb.AppendLine();

        CheckEmptyRoomFindsAllFourCorners();
        CheckCornerBackWallAlternates();
        CheckNotchFacesIntoRoomAtEveryCorner();
        CheckArchwayInsideSpanRejectsCorner();
        CheckArchwayClearOfSpanKeepsCorner();
        CheckDoorAcrossWholeWallLeavesNoRun();
        CheckNarrowRoomIsRefused();
        CheckFillRunPacksFromFarEndAndReportsRemainder();

        CheckIslandGateRefuses1x2();
        CheckIslandGateAllows2x2();
        CheckIslandGateIsAboutClearSpanNotCellCount();

        _sb.AppendLine();
        _sb.AppendLine(_failures == 0
            ? "RESULT: all checks PASSED"
            : $"RESULT: {_failures} check(s) FAILED");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/kitchen-planner-verify.txt", _sb.ToString());
        return _sb.ToString();
    }

    // ── corners ──────────────────────────────────────────────────────────────────────────────────────────

    private static void CheckEmptyRoomFindsAllFourCorners()
    {
        var request = NewRequest(Room6x6);
        var corners = RoomPropPlacer.FindFittedCorners(request);

        _sb.AppendLine("── a bare 6x6 room ──");
        _sb.AppendLine($"   corners found = {corners.Count}  (expect 4)");
        foreach (var c in corners)
        {
            _sb.AppendLine($"   back on wall {c.BackWallId} ({c.BackOn}), other wall {c.OtherWallId}, " +
                           $"corner {c.CornerPoint}, arms {c.BackArmLength:F3} / {c.OtherArmLength:F3}");
        }

        Expect(corners.Count == 4, $"a bare 6x6 room should offer all four corners, got {corners.Count}");

        // A 6 m wall less the 0.780526 m corner unit is 5.219 m of arm, on both arms of every corner.
        foreach (var c in corners)
        {
            Expect(Mathf.Abs(c.BackArmLength - (6f - RoomPropPlacer.DefaultCornerSpan)) < 1e-3f,
                $"back arm should be {6f - RoomPropPlacer.DefaultCornerSpan:F3}, got {c.BackArmLength:F3}");
            Expect(Mathf.Abs(c.OtherArmLength - (6f - RoomPropPlacer.DefaultCornerSpan)) < 1e-3f,
                $"other arm should be {6f - RoomPropPlacer.DefaultCornerSpan:F3}, got {c.OtherArmLength:F3}");
        }

        _sb.AppendLine();
    }

    /// <summary>
    ///     The back-wall assignment must match the measured one in <c>artifacts/cupboard-turn-test.txt</c>.
    /// </summary>
    /// <remarks>
    ///     THE REFERENCE IS A MEASUREMENT, NOT A DERIVATION. That run placed a corner unit in each of the four
    ///     room corners and reported, per corner, which wall the back went on and the rotation: corner 0 back on
    ///     the Z wall at 180 degrees, corner 1 on the X wall at 90, corner 2 on the Z wall at 0, corner 3 on the
    ///     X wall at 270 — all four seated to 0.0005 mm with the notch at 1.000000. This check pins the planner
    ///     to those same four answers, because the two "wrong" corners are seated flush on both walls and so are
    ///     invisible to every clearance test.
    /// </remarks>
    private static void CheckCornerBackWallAlternates()
    {
        var corners = RoomPropPlacer.FindFittedCorners(NewRequest(Room6x6));

        _sb.AppendLine("── back-wall assignment per corner (reference: cupboard-turn-test.txt) ──");
        var byCorner = new List<(Vector2 Point, int BackWallId)>();
        foreach (var c in corners)
        {
            byCorner.Add((c.CornerPoint, c.BackWallId));
            _sb.AppendLine($"   corner ({c.CornerPoint.x:F0},{c.CornerPoint.y:F0}) -> back on wall {c.BackWallId}");
        }

        // The measured answers, as wall ids: -Z is 0, +X is 1, +Z is 2, -X is 3.
        ExpectBackWall(byCorner, new Vector2(0f, 0f), 0, "-Z wall");
        ExpectBackWall(byCorner, new Vector2(6f, 0f), 1, "+X wall");
        ExpectBackWall(byCorner, new Vector2(6f, 6f), 2, "+Z wall");
        ExpectBackWall(byCorner, new Vector2(0f, 6f), 3, "-X wall");

        // And the measured rotations, which follow from the back-wall choice.
        var runs = RoomPropPlacer.BuildWallRuns(Room6x6);
        foreach (var c in corners)
        {
            var back = runs[c.BackWallId].InwardNormal;
            var other = runs[c.OtherWallId].InwardNormal;
            RoomPropPlacer.CornerUnitRotation(back, other, out var rotation, out _);
            _sb.AppendLine($"   corner ({c.CornerPoint.x:F0},{c.CornerPoint.y:F0}) rotation yaw = " +
                           $"{rotation.eulerAngles.y:F2}");
        }

        _sb.AppendLine();
    }

    private static void ExpectBackWall(List<(Vector2 Point, int BackWallId)> corners, Vector2 at, int wallId,
        string wallName)
    {
        foreach (var (point, backWallId) in corners)
        {
            if ((point - at).sqrMagnitude > 1e-6f)
                continue;

            Expect(backWallId == wallId,
                $"corner ({at.x:F0},{at.y:F0}) must put the back on the {wallName} (id {wallId}), got {backWallId}");
            return;
        }

        Expect(false, $"corner ({at.x:F0},{at.y:F0}) was not planned at all");
    }

    private static void CheckNotchFacesIntoRoomAtEveryCorner()
    {
        var runs = RoomPropPlacer.BuildWallRuns(Room6x6);
        var corners = RoomPropPlacer.FindFittedCorners(NewRequest(Room6x6));

        _sb.AppendLine("── notch direction (a negative dot would mean the unit faces the plaster) ──");
        foreach (var c in corners)
        {
            var back = runs[c.BackWallId].InwardNormal;
            var other = runs[c.OtherWallId].InwardNormal;

            RoomPropPlacer.CornerUnitRotation(back, other, out var rotation, out _);
            var notch = rotation * new Vector3(-1f, 0f, -1f).normalized;
            var intoRoom = new Vector3(back.x + other.x, 0f, back.y + other.y).normalized;
            var dot = Vector3.Dot(notch, intoRoom);

            _sb.AppendLine($"   wall {c.BackWallId}/{c.OtherWallId} notch {notch} dot={dot:F4}");
            Expect(dot > 0.5f, $"notch must face into the room (dot={dot:F4})");
            Expect(RoomPropPlacer.NotchFacesIntoRoom(rotation, back, other), "NotchFacesIntoRoom disagreed");
        }

        _sb.AppendLine();
    }

    // ── wall solidity ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    ///     A doorway must remove every corner whose span its keep-clear band reaches — and the band reaches a
    ///     corner on BOTH walls that meet there, because it is a radius rather than a strip.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE BAND IS MEASURED FROM THE DOOR'S CENTRE ALONG EACH WALL IN TURN. A door 0.30 m from the (0,0)
    ///     corner along the -Z wall is also 0.30 m from it measured along the -X wall, because the corner is the
    ///     same point on both — so it removes (0,0) twice over. And because the corner unit's face on the side
    ///     wall reaches all the way into the corner, a door standing within 0.70 m of a room corner takes the
    ///     side-wall corner with it even when it is metres away along the other wall.
    ///     </para>
    ///     <para>
    ///     FOUR PROBES WERE WRITTEN BEFORE THAT WAS WORKED OUT — at 2.00 m (too far, refused nothing), 1.00 m and
    ///     0.30 m (refused everything for one reason or another), and 1.40 m on a 3 m wall (refused both lower
    ///     corners via the side walls). The geometry below is the one that actually separates the cases: a 3 m
    ///     wall with the door at 1.50 m, whose band [0.80, 2.20] lands in the 0.78..2.22 gap BETWEEN the two
    ///     corner spans, and a 10 m room so the door is far from both side walls.
    ///     </para>
    /// </remarks>
    private static void CheckArchwayInsideSpanRejectsCorner()
    {
        // Door in the gap: band 0.80..2.20 against corner spans 0.00..0.78 and 2.22..3.00 — no overlap.
        var clear = NewRequest(new Rect(0f, 0f, 3f, 10f));
        clear.Doorways.Add(new RoomDoorway(new Vector2(1.50f, 0f)));
        var clearCorners = RoomPropPlacer.FindFittedCorners(clear);

        _sb.AppendLine("── 3 m wall, doorway at 1.50 m (band 0.80..2.20 sits in the gap between the spans) ──");
        _sb.AppendLine($"   corners found = {clearCorners.Count}  (expect 4)");
        foreach (var c in clearCorners)
            _sb.AppendLine($"   corner ({c.CornerPoint.x:F0},{c.CornerPoint.y:F0}) back wall {c.BackWallId} " +
                           $"arms {c.BackArmLength:F3}/{c.OtherArmLength:F3}");

        Expect(clearCorners.Count == 4,
            $"a doorway between the two corner spans must refuse nothing, got {clearCorners.Count}");
        Expect(ContainsCorner(clearCorners, new Vector2(0f, 0f)),
            "the (0,0) corner is clear of the band and must survive");

        // Door inside both spans: band 0.30..1.70 overlaps 0.00..0.78 AND 2.22..3.00.
        var blocked = NewRequest(new Rect(0f, 0f, 3f, 10f));
        blocked.Doorways.Add(new RoomDoorway(new Vector2(1.00f, 0f)));
        var blockedCorners = RoomPropPlacer.FindFittedCorners(blocked);

        _sb.AppendLine("   same wall, doorway moved to 1.00 m (band 0.30..1.70 overlaps both spans) ──");
        _sb.AppendLine($"   corners found = {blockedCorners.Count}  (expect 2 — only the far wall's corners)");
        foreach (var c in blockedCorners)
            _sb.AppendLine($"   kept corner ({c.CornerPoint.x:F0},{c.CornerPoint.y:F0}) back wall {c.BackWallId}");

        Expect(blockedCorners.Count == 2,
            $"a doorway overlapping both corner spans must refuse both, got {blockedCorners.Count}");
        Expect(!ContainsCorner(blockedCorners, new Vector2(0f, 0f)),
            "the (0,0) corner is inside the archway's band and must not be planned");
        Expect(!ContainsCorner(blockedCorners, new Vector2(3f, 0f)),
            "the far corner on the same wall is inside the band too and must not be planned");

        _sb.AppendLine();
    }

    /// <summary>
    ///     An opening that clears the corner unit's span must NOT remove the corner — the predicate is about the
    ///     span, not about the wall containing a door somewhere.
    /// </summary>
    private static void CheckArchwayClearOfSpanKeepsCorner()
    {
        // 1.60 m along the -Z wall: past the 0.78 m corner span and past the 0.7 m door band's near edge.
        var request = NewRequest(Room6x6);
        request.Doorways.Add(new RoomDoorway(new Vector2(1.60f, 0f)));
        var corners = RoomPropPlacer.FindFittedCorners(request);

        _sb.AppendLine("── archway 1.60 m from the (0,0) corner (clears the 0.78 m span) ──");
        _sb.AppendLine($"   corners found = {corners.Count}  (expect 4)");

        Expect(corners.Count == 4,
            $"a doorway clear of the corner span must leave the corner usable, got {corners.Count}");

        var kept = FindCorner(corners, new Vector2(0f, 0f));
        if (kept.HasValue)
        {
            // The arm is unchanged: a run does not get longer because a door is somewhere else on the wall.
            _sb.AppendLine($"   (0,0) back arm = {kept.Value.BackArmLength:F3}  (expect " +
                           $"{6f - RoomPropPlacer.DefaultCornerSpan:F3})");
            Expect(Mathf.Abs(kept.Value.BackArmLength - (6f - RoomPropPlacer.DefaultCornerSpan)) < 1e-3f,
                "an unrelated doorway must not change the arm length");
        }
        else
        {
            Expect(false, "the (0,0) corner should have survived a doorway clear of its span");
        }

        _sb.AppendLine();
    }

    private static void CheckDoorAcrossWholeWallLeavesNoRun()
    {
        var runs = RoomPropPlacer.BuildWallRuns(Room6x6);
        var doorways = new List<RoomDoorway> { new(new Vector2(3f, 0f)) };

        // 0.7 m band around a door at the wall's middle does not span a 6 m wall...
        var partially = RoomPropPlacer.IsWallFullyOpen(runs[0], doorways, 0.7f);
        // ...but a band wide enough to swallow the wall does.
        var wholly = RoomPropPlacer.IsWallFullyOpen(runs[0], doorways, 3.5f);

        _sb.AppendLine("── a doorway vs a whole wall ──");
        _sb.AppendLine($"   band 0.7 m -> fully open = {partially} (expect False)");
        _sb.AppendLine($"   band 3.5 m -> fully open = {wholly} (expect True)");

        Expect(!partially, "a centred 0.7 m band must not read as the whole wall");
        Expect(wholly, "a band wider than the wall must read as fully open");

        _sb.AppendLine();
    }

    /// <summary>
    ///     A room too narrow to give the corner unit room for an arm must report the arms honestly rather than
    ///     clamping them to the minimum.
    /// </summary>
    /// <remarks>
    ///     A 1.5 x 6 m room is narrower than the corner unit's own 0.78 m span is long, leaving 0.719 m on each
    ///     short wall — still above the 0.55 m floor, so the corner is OFFERED and reports 0.719 m. That is the
    ///     honest answer: one straight cabinet fits and nothing else. The refusal case is a 1.2 m room, where the
    ///     arm falls to 0.419 m and there is genuinely nothing to stand there.
    /// </remarks>
    private static void CheckNarrowRoomIsRefused()
    {
        var tooNarrow = RoomPropPlacer.FindFittedCorners(NewRequest(new Rect(0f, 0f, 1.2f, 6f)));
        var justFits = RoomPropPlacer.FindFittedCorners(NewRequest(new Rect(0f, 0f, 1.5f, 6f)));

        _sb.AppendLine("── narrow rooms ──");
        _sb.AppendLine($"   1.2 x 6 m -> {tooNarrow.Count} corners (expect 0; arm would be " +
                       $"{1.2f - RoomPropPlacer.DefaultCornerSpan:F3} m, under the " +
                       $"{RoomPropPlacer.DefaultMinArmLength:F2} m floor)");
        _sb.AppendLine($"   1.5 x 6 m -> {justFits.Count} corners (expect 4; arm " +
                       $"{1.5f - RoomPropPlacer.DefaultCornerSpan:F3} m clears the floor)");

        Expect(tooNarrow.Count == 0, "a room with no usable arm must offer no corner");
        Expect(justFits.Count == 4, "a room with a 0.72 m arm should still offer its corners");

        foreach (var c in justFits)
        {
            // One arm is on the 1.5 m wall (0.719 m) and the other on the 6 m wall (5.219 m) — a corner is
            // always the junction of a short wall and a long one in a rectangular room.
            var shortArm = Mathf.Min(c.BackArmLength, c.OtherArmLength);
            var longArm = Mathf.Max(c.BackArmLength, c.OtherArmLength);

            Expect(Mathf.Abs(shortArm - (1.5f - RoomPropPlacer.DefaultCornerSpan)) < 1e-3f,
                $"the short arm must report 0.719 m, got {shortArm:F3}");
            Expect(Mathf.Abs(longArm - (6f - RoomPropPlacer.DefaultCornerSpan)) < 1e-3f,
                $"the long arm must report 5.219 m, got {longArm:F3}");
        }

        _sb.AppendLine();
    }

    // ── run filling ──────────────────────────────────────────────────────────────────────────────────────

    private static void CheckFillRunPacksFromFarEndAndReportsRemainder()
    {
        var runs = RoomPropPlacer.BuildWallRuns(Room6x6);
        var run = runs[0];

        // The corner unit takes 0.780526 from the start, so the run is 0.780526 .. 6.0 — 5.219 m.
        var from = RoomPropPlacer.DefaultCornerSpan;
        const float to = 6f;
        const float moduleGap = 0.10f;

        // Twelve 0.4207 m cabinets: 12 * 0.4207 + 11 * 0.10 = 6.149, which does not fit; 11 does.
        static float Width(int _) => 0.4207f;
        var filled = RoomPropPlacer.FillRun(run, from, to, 12, moduleGap, Width);

        _sb.AppendLine("── filling a 5.219 m run with 0.4207 m cabinets at a 0.10 m gap ──");
        _sb.AppendLine($"   run {filled.From:F4}..{filled.To:F4} ({filled.RunLength:F4} m)");
        _sb.AppendLine($"   modules {filled.ModuleCount}, remainder {filled.Remainder:F4} m");

        Expect(filled.ModuleCount > 0, "a 5.2 m run must take at least one cabinet");

        var occupied = filled.ModuleCount * 0.4207f + Mathf.Max(0, filled.ModuleCount - 1) * moduleGap;
        Expect(filled.RunLength - occupied - filled.Remainder > -1e-4f &&
               filled.RunLength - occupied - filled.Remainder < 1e-4f,
            "modules + gaps + remainder must account for the whole run exactly");

        Expect(filled.Remainder >= 0f && filled.Remainder < 0.4207f + moduleGap,
            $"the remainder must be smaller than one more module could fill, got {filled.Remainder:F4}");

        _sb.AppendLine();
    }

    // ── island gate ──────────────────────────────────────────────────────────────────────────────────────

    private static void CheckIslandGateRefuses1x2()
    {
        // The 1x2 footprint this project generates is 3 x 6 m. A 0.60 run + 1.00 aisle + 0.60 island +
        // 1.00 aisle is 3.20 m across, which a 3 m room does not have.
        var short3x6 = new Rect(0f, 0f, 3f, 6f);
        var allowed = RoomPropPlacer.CanTakeIsland(short3x6, 0.60f, 0.60f);

        _sb.AppendLine("── island gate: 1x2 footprint (3 x 6 m) ──");
        _sb.AppendLine($"   allowed = {allowed}  (expect False; needs 3.20 m across, room has 3.00)");

        Expect(!allowed, "a 3 x 6 m 1x2 room must NOT be given an island");

        _sb.AppendLine();
    }

    private static void CheckIslandGateAllows2x2()
    {
        var room6x6 = new Rect(0f, 0f, 6f, 6f);
        var allowed = RoomPropPlacer.CanTakeIsland(room6x6, 0.60f, 0.60f);

        _sb.AppendLine("── island gate: 2x2 footprint (6 x 6 m) ──");
        _sb.AppendLine($"   allowed = {allowed}  (expect True)");

        Expect(allowed, "a 6 x 6 m room must be allowed an island");

        _sb.AppendLine();
    }

    /// <summary>
    ///     The gate must key on CLEAR SPAN, not on how many cells the room is — and its boundary must be the one
    ///     its own constants imply, which is what an earlier version of this check got wrong.
    /// </summary>
    /// <remarks>
    ///     A TEST AND A FUNCTION DISAGREEING ABOUT ARITHMETIC IS NOT A BUG IN EITHER, it is a check that was
    ///     written from a guess. The first version asserted that 2.60 m across passes, having halved
    ///     <c>DefaultMinAisle</c> in its head: the threshold is run 0.60 + aisle 1.00 + island 0.60 + aisle 1.00 =
    ///     3.20 m, and the function was right. The boundary below is computed FROM those constants so the two
    ///     cannot drift again.
    /// </remarks>
    private static void CheckIslandGateIsAboutClearSpanNotCellCount()
    {
        const float runDepth = 0.60f;
        const float islandDepth = 0.60f;
        var threshold = runDepth + RoomPropPlacer.DefaultMinAisle + islandDepth + RoomPropPlacer.DefaultMinAisle;

        var over = RoomPropPlacer.CanTakeIsland(new Rect(0f, 0f, threshold + 0.01f, 8f), runDepth, islandDepth);
        var under = RoomPropPlacer.CanTakeIsland(new Rect(0f, 0f, threshold - 0.01f, 8f), runDepth, islandDepth);

        _sb.AppendLine($"── island gate boundary (run {runDepth:F2} + aisle {RoomPropPlacer.DefaultMinAisle:F2} + " +
                       $"island {islandDepth:F2} + aisle {RoomPropPlacer.DefaultMinAisle:F2} = {threshold:F2}) ──");
        _sb.AppendLine($"   {threshold + 0.01f:F2} m across -> {over} (expect True)");
        _sb.AppendLine($"   {threshold - 0.01f:F2} m across -> {under} (expect False)");

        Expect(over, $"{threshold + 0.01f:F2} m across should pass the gate");
        Expect(!under, $"{threshold - 0.01f:F2} m across should fail the gate");

        // And a long thin room is refused on its SHORT side however long it is: 20 m of length does not buy back
        // the 1.4 m of clear span it is missing.
        var longThin = RoomPropPlacer.CanTakeIsland(new Rect(0f, 0f, 2.2f, 20f), runDepth, islandDepth);
        _sb.AppendLine($"   2.20 x 20.00 m -> {longThin} (expect False)");
        Expect(!longThin, "a 20 m long but 2.2 m wide room must still be refused an island");

        _sb.AppendLine();
    }

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────

    private static RoomPlacementRequest NewRequest(Rect interior) => new()
    {
        Interior = interior,
        Label = "test kitchen",
    };

    private static bool ContainsCorner(List<RoomPropPlacer.PlannedCorner> corners, Vector2 point)
    {
        foreach (var c in corners)
            if ((c.CornerPoint - point).sqrMagnitude < 1e-6f)
                return true;

        return false;
    }

    private static RoomPropPlacer.PlannedCorner? FindCorner(
        List<RoomPropPlacer.PlannedCorner> corners, Vector2 point)
    {
        foreach (var c in corners)
            if ((c.CornerPoint - point).sqrMagnitude < 1e-6f)
                return c;

        return null;
    }

    private static void Expect(bool condition, string message)
    {
        if (condition)
            return;

        _failures++;
        _sb.AppendLine($"   *** FAIL: {message}");
    }
}
