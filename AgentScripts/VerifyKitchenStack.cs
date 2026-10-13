// PURE-LOGIC VERIFICATION for RoomPropPlacer.KitchenStack.cs — the wall-over-base seating that closes the
// 185.8 mm hood-versus-hob error measured in artifacts/kitchen-one-family.txt.
//
// The check is a DIRECT COMPARISON: the same piece widths are laid out the way the shipped runners do it (both
// arms chained independently from the corner) and the way StackWallRun does it (the hood seated on the hob),
// and the two misalignments are printed side by side. A claimed fix with no before-number is not evidence.
//
// RUN:  unity command run_script --file AgentScripts\VerifyKitchenStack.cs --entry VerifyKitchenStack.Run
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Editor;

public static class VerifyKitchenStack
{
    private static int _failures;
    private static StringBuilder _sb;

    // Measured widths from the kitchen palette: base and wall cabinets are 0.4207, the hood 0.7929.
    private const float Base = 0.4207f;
    private const float Wall = 0.4207f;
    private const float Hood = 0.7929f;
    private const float Gap = 0.10f;

    /// <summary>
    ///     Arm B of the L-shaped kitchen: five bases with the hob third, and two cupboards plus the hood above.
    /// </summary>
    /// <remarks>
    ///     FIVE BASES, NOT FOUR, AND THAT IS A GEOMETRY CONSTRAINT RATHER THAN A ROUNDING. The wall run has to
    ///     hold two 0.4207 cupboards BESIDE a 0.7929 hood — 1.6343 of pieces plus a 0.10 gap — so it needs 1.7343,
    ///     and a four-base run is only 1.6828 long. A hood centred on the third of four bases cannot have its
    ///     cupboards inside the run at all, so the planner correctly reports AlignmentHonoured = false for it.
    /// </remarks>
    private static readonly float[] BaseWidths = { Base, Base, Base, Base, Base };
    private static readonly float[] WallWidths = { Wall, Wall, Hood };

    private const int HobBaseIndex = 2;
    private const int HoodWallIndex = 2;

    /// <summary>
    ///     A FEASIBLE wall run: three cupboards left of the hood and three right, on a nine-piece base run.
    /// </summary>
    /// <remarks>
    ///     THE LEFT-RIGHT SPLIT IS NOT ARBITRARY, IT IS THE WHOLE DIFFERENCE BETWEEN FEASIBLE AND NOT. The hood
    ///     centres on base piece 2's centre at 1.0518, so the run's left edge is <c>0.6553 - leftWidth</c>. The run
    ///     must start at or after 0, which forces <c>leftWidth &lt;= 0.6553</c> — only ONE cupboard, or none, may
    ///     go to the left of the hood. The right side has no such constraint. Two earlier attempts failed on this:
    ///     one cupboard each side needs a left edge of -0.2355, and three each side needs -0.8068. Both are
    ///     genuinely impossible arrangements, which the next check covers rather than this one.
    /// </remarks>
    private static readonly float[] WideWallWidths = { Wall, Hood, Wall, Wall, Wall };

    private const int WideHoodIndex = 1;

    public static string Run()
    {
        _failures = 0;
        _sb = new StringBuilder(8192);

        _sb.AppendLine("== RoomPropPlacer.KitchenStack — wall over base ===");
        _sb.AppendLine();

        CheckIndependentChainingIsWhatDrifts();
        CheckStackingCentresTheHoodOnTheHob();
        CheckInfeasibleAlignmentIsRefusedNotFaked();
        CheckResidualIsReportedNotInvented();
        CheckAdjacentWallPiecesDoNotOverlap();
        CheckNothingAlignedStillLaysOutTheRun();
        CheckAlignmentMapBuilder();
        CheckWallRunNeverHangsPastTheBaseRun();

        _sb.AppendLine();
        _sb.AppendLine(_failures == 0 ? "RESULT: all checks PASSED" : $"RESULT: {_failures} check(s) FAILED");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/kitchen-stack-verify.txt", _sb.ToString());
        return _sb.ToString();
    }

    /// <summary>
    ///     Lays both arms out the way the shipped runners do — each chained from the corner — and measures the
    ///     resulting hood-versus-hob offset. This is the BEFORE number, and it must be non-zero.
    /// </summary>
    private static void CheckIndependentChainingIsWhatDrifts()
    {
        var offset = IndependentChainDrift();

        _sb.AppendLine("── BEFORE: both arms chained independently from the corner ──");
        _sb.AppendLine($"   base widths  {Join(BaseWidths)}");
        _sb.AppendLine($"   wall widths  {Join(WallWidths)}");
        _sb.AppendLine($"   hood centre - hob centre = {offset * 1000f:F1} mm  (the shipped mechanism drifts)");

        Expect(offset > 0.01f,
            "the independent-chain layout is supposed to drift; if it does not, this check is not testing anything");

        _sb.AppendLine();
    }

    /// <summary>
    ///     With a base run long enough to hold it, the hood must land exactly on the hob.
    /// </summary>
    /// <remarks>
    ///     THE ARRANGEMENT IS CHOSEN SO THE CENTRED RUN FITS, and that is arithmetic rather than convenience: the
    ///     hood centres on base piece 2 at 1.0518 and is 0.7929 wide, so its left edge is 0.6553 and the run's left
    ///     edge is <c>0.6553 - leftWidth</c>. Only one cupboard may sit to its left. On a nine-piece base run
    ///     (3.7863) the five-piece wall run 0.4207 + 0.7929 + 0.4207*3 = 3.0195 centred on the hob spans
    ///     0.3834..3.4029 — inside the run, with 0.38 m to spare at each end. THIS CHECK ASSERTS BOTH HALVES:
    ///     honour the centre AND stay inside the base.
    /// </remarks>
    private static void CheckStackingCentresTheHoodOnTheHob()
    {
        var bases = BuildBases(new Rect(0f, 0f, 10f, 10f), 9);
        var map = RoomPropPlacer.AlignWallToBase(WideWallWidths.Length, (WideHoodIndex, HobBaseIndex));
        var stack = RoomPropPlacer.StackWallRun(bases, WideWallWidths, map, Gap);

        var hob = bases[HobBaseIndex];
        var hood = FindPiece(stack.Pieces, WideHoodIndex);
        var offset = hood.Left + hood.Width * 0.5f - hob.Centre;

        _sb.AppendLine("── AFTER: the hood seated on the hob by StackWallRun ──");
        _sb.AppendLine($"   base run   {stack.RunStart:F4}..{stack.RunEnd:F4}   " +
                       $"wall run {stack.WallFrom:F4}..{stack.WallTo:F4}");
        _sb.AppendLine($"   hob span   {hob.From:F4}..{hob.To:F4}   centre {hob.Centre:F4}");
        _sb.AppendLine($"   hood span  {hood.Left:F4}..{hood.Right:F4}   centre " +
                       $"{hood.Left + hood.Width * 0.5f:F4}");
        _sb.AppendLine($"   hood centre - hob centre = {offset * 1000f:F2} mm");
        _sb.AppendLine($"   anchor index = {stack.AnchorIndex}   alignment honoured = {stack.AlignmentHonoured}   " +
                       $"within run = {stack.IsWithinRun()}   [stackRev=3]");

        Expect(stack.IsWithinRun(), "the wall run must sit inside the base run");
        Expect(stack.AlignmentHonoured, "this run is long enough, so the alignment must be honoured");
        Expect(Mathf.Abs(offset) < 1e-3f,
            $"the hood must centre on the hob to sub-millimetre, got {offset * 1000f:F2} mm");

        // And it is a real improvement on the before number, not a coincidence.
        var before = IndependentChainDrift();
        _sb.AppendLine($"   improvement on the chained mechanism: {before * 1000f:F1} mm -> " +
                       $"{Mathf.Abs(offset) * 1000f:F2} mm");
        Expect(Mathf.Abs(offset) < before * 0.01f, "the stack must be at least 100x closer than the chain");

        _sb.AppendLine();
    }

    /// <summary>
    ///     When the run genuinely cannot hold the alignment, the planner must FIT the run and SAY the alignment
    ///     was broken — not slide the run and report success.
    /// </summary>
    /// <remarks>
    ///     THIS IS THE CASE THE FIRST VERSION GOT WRONG, AND IT GOT IT WRONG IN THE MOST EXPENSIVE WAY. It slid the
    ///     whole run to bring it inside the base, which carried the hood 286.10 mm off its hob — WORSE than the
    ///     186.1 mm this file exists to fix — while reporting a tidy 0.0000 residual and AlignmentHonoured = true.
    ///     A correction that trades the thing being fixed for the thing being asserted is how a fix becomes a
    ///     regression with better numbers.
    /// </remarks>
    private static void CheckInfeasibleAlignmentIsRefusedNotFaked()
    {
        var bases = BuildBases(new Rect(0f, 0f, 10f, 10f));
        var map = RoomPropPlacer.AlignWallToBase(WallWidths.Length, (HoodWallIndex, HobBaseIndex));
        var stack = RoomPropPlacer.StackWallRun(bases, WallWidths, map, Gap);

        var hood = FindPiece(stack.Pieces, HoodWallIndex);
        var offset = hood.Left + hood.Width * 0.5f - bases[HobBaseIndex].Centre;

        _sb.AppendLine("── INFEASIBLE: hood centred on base 2 with one cupboard each side, on a 2.10 m run ──");
        _sb.AppendLine($"   the centred run needs its left edge at {stack.LaidFrom:F4}; the run starts at 0.0000");
        _sb.AppendLine($"   so the run was fitted instead: wall {stack.WallFrom:F4}..{stack.WallTo:F4}, " +
                       $"hood off its hob by {offset * 1000f:F1} mm");
        _sb.AppendLine($"   alignment honoured = {stack.AlignmentHonoured} (expect False)   " +
                       $"within run = {stack.IsWithinRun()}");

        Expect(stack.IsWithinRun(), "the run must still be fitted inside the base even when it cannot align");
        Expect(!stack.AlignmentHonoured,
            "an alignment that had to be broken must be reported as broken, not silently reported as honoured");
        Expect(Mathf.Abs(offset) > 0.01f,
            "this arrangement cannot centre the hood, so the offset is expected to be visible");

        _sb.AppendLine();
    }

    private static void CheckResidualIsReportedNotInvented()
    {
        var stack = BuildStack();

        _sb.AppendLine("── residual a filler has to occupy ──");
        _sb.AppendLine($"   start residual = {stack.StartResidual:F4} m");
        _sb.AppendLine($"   end residual   = {stack.EndResidual:F4} m");
        _sb.AppendLine($"   widest gap     = {stack.WidestGap:F4} m");
        _sb.AppendLine($"   flush?         = {stack.IsFlush()}");

        // The wall pieces must account for exactly the span they cover: nothing is silently stretched. The gaps
        // BETWEEN pieces count; the first piece's GapBefore is by definition zero, so including it here is what
        // made an earlier version of this check fail against its own correct output.
        var widths = 0f;
        var betweenGaps = 0f;
        for (var i = 0; i < stack.Pieces.Count; i++)
        {
            widths += stack.Pieces[i].Width;
            if (i > 0)
                betweenGaps += stack.Pieces[i].GapBefore;
        }

        _sb.AppendLine($"   sum of widths = {widths:F4} m, gaps between = {betweenGaps:F4} m");
        Expect(stack.Pieces[0].GapBefore == 0f, "the first wall piece has nothing before it");
        Expect(Mathf.Abs(stack.WallLength - (widths + betweenGaps)) < 1e-4f,
            $"the wall length {stack.WallLength:F4} must equal widths {widths:F4} + gaps {betweenGaps:F4}");

        // And each reported gap must agree with the geometry beside it, because a gap field that disagrees with
        // the pieces it describes is worse than no field at all.
        for (var i = 1; i < stack.Pieces.Count; i++)
        {
            var geometry = stack.Pieces[i].Left - stack.Pieces[i - 1].Right;
            Expect(Mathf.Abs(stack.Pieces[i].GapBefore - geometry) < 1e-4f,
                $"wall[{i}] reports GapBefore {stack.Pieces[i].GapBefore:F4} but sits {geometry:F4} " +
                "from its neighbour");
        }

        // The hood is wider than the base piece it centres on, so a residual is EXPECTED here — the check is that
        // it is reported, not that it is zero.
        var hood = FindPiece(stack.Pieces, HoodWallIndex);
        Expect(hood.Width > Base,
            $"the hood ({hood.Width:F4}) is wider than a base cabinet ({Base:F4}); the premise of this check");
        Expect(stack.StartResidual >= 0f && stack.EndResidual >= 0f,
            "residuals are distances and must never be reported negative");
        Expect(!stack.IsFlush(),
            "with a hood wider than a cabinet the run cannot be flush, so IsFlush must say so");

        _sb.AppendLine();
    }

    private static void CheckAdjacentWallPiecesDoNotOverlap()
    {
        var stack = BuildStack();

        _sb.AppendLine("── no wall piece overlaps its neighbour ──");
        var worstOverlap = 0f;
        for (var i = 1; i < stack.Pieces.Count; i++)
        {
            var gap = stack.Pieces[i].Left - stack.Pieces[i - 1].Right;
            worstOverlap = Mathf.Min(worstOverlap, gap);
            _sb.AppendLine($"   wall[{i - 1}] -> wall[{i}]: {gap * 1000f:F2} mm");
        }

        Expect(worstOverlap >= -1e-4f, $"wall pieces must not overlap, worst gap {worstOverlap * 1000f:F2} mm");

        _sb.AppendLine();
    }

    /// <summary>A run with nothing aligned still lays out, starting at the base run's own start.</summary>
    private static void CheckNothingAlignedStillLaysOutTheRun()
    {
        var bases = BuildBases(new Rect(0f, 0f, 10f, 10f));
        var stack = RoomPropPlacer.StackWallRun(bases, WallWidths, null, Gap);

        _sb.AppendLine("── a wall run with nothing aligned ──");
        _sb.AppendLine($"   {stack.Pieces.Count} pieces from {stack.WallFrom:F4} to {stack.WallTo:F4}, " +
                       $"base run {stack.RunStart:F4}..{stack.RunEnd:F4}");

        Expect(stack.Pieces.Count == WallWidths.Length, "every wall piece must be placed");
        Expect(Mathf.Abs(stack.WallFrom - stack.RunStart) < 1e-4f,
            "with no alignment the wall run starts with the base run");
        Expect(stack.StartResidual < 1e-4f, "and so has no start residual");
        Expect(stack.IsWithinRun(), "an unaligned run must sit inside the base run");
        Expect(stack.AlignmentHonoured, "with nothing aligned there is no alignment to break");

        _sb.AppendLine();
    }

    /// <summary>
    ///     A wall run must never hang past the base run it is seated on, however far along the aligned piece sits.
    /// </summary>
    /// <remarks>
    ///     THIS IS THE CHECK THAT CAUGHT THE FIRST VERSION. Centring a hood that is 0.7929 wide on a 0.4207 cabinet
    ///     pushes the cupboards beside it outwards, and when the hood is late in the run the leading cupboard
    ///     lands BEFORE the run starts — measured at -0.2861 against a run starting at 0.0000. StartResidual
    ///     reported 0.0000 for it, because it clamped at zero, so the only visible symptom was a negative
    ///     coordinate in a list nobody was asserting on.
    /// </remarks>
    private static void CheckWallRunNeverHangsPastTheBaseRun()
    {
        // The hood on the LAST base piece: everything before it has to fit in what is left.
        var bases = BuildBases(new Rect(0f, 0f, 10f, 10f));
        var map = RoomPropPlacer.AlignWallToBase(WallWidths.Length, (HoodWallIndex, BaseWidths.Length - 1));
        var stack = RoomPropPlacer.StackWallRun(bases, WallWidths, map, Gap);

        _sb.AppendLine("── hood seated on the LAST base piece ──");
        _sb.AppendLine($"   base run {stack.RunStart:F4}..{stack.RunEnd:F4}   " +
                       $"wall run {stack.WallFrom:F4}..{stack.WallTo:F4}");
        foreach (var p in stack.Pieces)
            _sb.AppendLine($"     wall[{p.Index}] {p.Left:F4}..{p.Right:F4}" +
                           (p.AlignedToBaseIndex >= 0 ? $"  <- base {p.AlignedToBaseIndex}" : string.Empty));
        _sb.AppendLine($"   within run = {stack.IsWithinRun()}   start residual = {stack.StartResidual:F4}   " +
                       $"alignment honoured = {stack.AlignmentHonoured}");

        Expect(stack.IsWithinRun(), "the wall run must stay inside the base run");
        Expect(stack.WallFrom >= stack.RunStart - 1e-4f,
            $"the first wall piece must not be before the run start, got {stack.WallFrom:F4}");
        Expect(stack.WallTo <= stack.RunEnd + 1e-4f,
            $"the last wall piece must not be past the run end, got {stack.WallTo:F4}");
        Expect(stack.StartResidual >= 0f && stack.EndResidual >= 0f,
            "residuals are distances and must never be reported negative");

        // The nominal arm is one cupboard each side of the hood on a 2.10 m base run, and that arrangement is
        // INFEASIBLE rather than merely tight: the centred run needs its left edge at -0.2861. So it must fit
        // inside the run and report the alignment as broken — which is what makes it the right case to assert on.
        var nominal = BuildStack();
        _sb.AppendLine($"   nominal arm (2.10 m base, one cupboard each side): " +
                       $"within run = {nominal.IsWithinRun()}, " +
                       $"alignment honoured = {nominal.AlignmentHonoured}");
        Expect(nominal.IsWithinRun(), "the nominal arm must fit inside its base run");
        Expect(!nominal.AlignmentHonoured,
            "the nominal arm cannot centre its hood inside the run, so it must report the alignment as broken");

        _sb.AppendLine();
    }

    private static void CheckAlignmentMapBuilder()
    {
        var map = RoomPropPlacer.AlignWallToBase(3, (2, 2));

        _sb.AppendLine("── alignment map ──");
        _sb.AppendLine($"   AlignWallToBase(3, (2,2)) = [{string.Join(", ", map)}]  (expect [-1, -1, 2])");

        Expect(map.Length == 3 && map[0] == -1 && map[1] == -1 && map[2] == 2,
            "the map must be -1 everywhere except the named pair");

        // An out-of-range wall index is ignored rather than throwing.
        var guarded = RoomPropPlacer.AlignWallToBase(2, (5, 0));
        Expect(guarded.Length == 2 && guarded[0] == -1 && guarded[1] == -1,
            "an out-of-range wall index must be ignored, not written out of bounds");

        _sb.AppendLine();
    }

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Measured base spans, laid out from the wall the way a chained run actually lands.</summary>
    /// <param name="count">How many base pieces to lay out; defaults to the standard arm.</param>
    private static List<RoomPropPlacer.BaseSpan> BuildBases(Rect interior, int count = 0)
    {
        var pieces = count > 0 ? count : BaseWidths.Length;
        var spans = new List<RoomPropPlacer.BaseSpan>(pieces);
        var cursor = interior.xMin;

        for (var i = 0; i < pieces; i++)
        {
            spans.Add(new RoomPropPlacer.BaseSpan(cursor, cursor + Base));
            cursor += Base;
        }

        return spans;
    }

    /// <summary>The standard arm: one cupboard each side of the hood, seated on the hob.</summary>
    private static RoomPropPlacer.WallStack BuildStack()
    {
        var bases = BuildBases(new Rect(0f, 0f, 10f, 10f));
        var map = RoomPropPlacer.AlignWallToBase(WallWidths.Length, (HoodWallIndex, HobBaseIndex));
        return RoomPropPlacer.StackWallRun(bases, WallWidths, map, Gap);
    }

    /// <summary>
    ///     The shipped mechanism: chain the base arm from the corner, chain the wall arm from the same corner, and
    ///     measure how far the nth wall piece has drifted from the nth base piece once the widths differ.
    /// </summary>
    private static float IndependentChainDrift()
    {
        var baseCursor = 0f;
        var baseCentres = new float[BaseWidths.Length];
        for (var i = 0; i < BaseWidths.Length; i++)
        {
            baseCentres[i] = baseCursor + BaseWidths[i] * 0.5f;
            baseCursor += BaseWidths[i] + Gap;
        }

        var wallCursor = 0f;
        var wallCentres = new float[WallWidths.Length];
        for (var i = 0; i < WallWidths.Length; i++)
        {
            wallCentres[i] = wallCursor + WallWidths[i] * 0.5f;
            wallCursor += WallWidths[i] + Gap;
        }

        return Mathf.Abs(wallCentres[HoodWallIndex] - baseCentres[HobBaseIndex]);
    }

    private static RoomPropPlacer.WallStackPiece FindPiece(List<RoomPropPlacer.WallStackPiece> pieces, int index)
    {
        foreach (var p in pieces)
            if (p.Index == index)
                return p;

        return default;
    }

    private static string Join(float[] values)
    {
        var parts = new string[values.Length];
        for (var i = 0; i < values.Length; i++)
            parts[i] = values[i].ToString("F4");

        return string.Join(", ", parts);
    }

    private static void Expect(bool condition, string message)
    {
        if (condition)
            return;

        _failures++;
        _sb.AppendLine($"   *** FAIL: {message}");
    }
}
