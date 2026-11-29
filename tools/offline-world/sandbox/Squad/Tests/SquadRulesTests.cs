// SquadRulesTests.cs — pure self checks for the offline squad mirror, in the shape of tests\SandboxTests.cs
// (a static RunAll() returning a failure count, one PASS/FAIL line per check, no test framework).
//
// The golden file is the offline half of drift row 14 (`squad-formation`): a fixed matrix of slots pinned
// to 1e-3 m. Regenerate it with `squad golden --out tools\offline-world\sandbox\Squad\Tests\formation-golden.json`
// after a deliberate rule change; never by editing the JSON.

using System;
using Zombera.Sim.Squad;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Vector3 = System.Numerics.Vector3;

namespace Zombera.Sandbox.Squad.Tests
{
    public static class SquadRulesTests
    {
        private const float Epsilon = 1e-4f;

        public static int RunAll()
        {
            var failures = 0;
            failures += Check("golden_formation_matrix", GoldenFormationMatrix);
            failures += Check("formation_hand_checked", FormationHandChecked);
            failures += Check("formation_shape_and_fallback", FormationShapeAndFallback);
            failures += Check("adaptive_slot_spacing", AdaptiveSlotSpacing);
            failures += Check("priority_order", PriorityOrder);
            failures += Check("retreat_threshold", RetreatThreshold);
            failures += Check("retreat_point", RetreatPoint);
            failures += Check("assist_selection", AssistSelection);
            failures += Check("greedy_assignment_unique_deterministic", GreedyAssignment);
            failures += Check("follow_slot_alternates_sides", FollowSlotAlternates);
            failures += Check("follow_smoothing_and_repulsion", FollowSmoothingAndRepulsion);
            failures += Check("stop_clears_intent", StopClearsIntent);
            failures += Check("deconfliction_separates", DeconflictionSeparates);
            failures += Check("spacing_and_min_separation", SpacingAndMinSeparation);
            failures += Check("tuning_defaults_cited", TuningDefaultsCited);

            Console.WriteLine(failures == 0
                ? "squad selftest: 15/15 passed"
                : "squad selftest: " + failures + " failed");
            return failures;
        }

        private static int Check(string name, Func<string> test)
        {
            try
            {
                var error = test();
                if (error == null)
                {
                    Console.WriteLine("PASS " + name);
                    return 0;
                }

                Console.WriteLine("FAIL " + name + ": " + error);
                return 1;
            }
            catch (Exception exception)
            {
                Console.WriteLine("FAIL " + name + ": " + exception.Message);
                return 1;
            }
        }

        // ─────────────────────────────── golden pin (drift row 14) ───────────────────────────────

        private static string GoldenFormationMatrix()
        {
            var path = FormationGolden.ResolvePath();
            if (!File.Exists(path)) return "golden missing: " + path + " (run: squad golden --out <path>)";

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            var entries = root.GetProperty("entries");
            var expectedEntries =
                FormationGolden.Formations.Length * FormationGolden.Counts.Length * FormationGolden.Spacings.Length;
            if (entries.GetArrayLength() != expectedEntries)
                return "golden has " + entries.GetArrayLength() + " entries, expected " + expectedEntries;

            var index = 0;
            foreach (var entry in entries.EnumerateArray())
            {
                var name = entry.GetProperty("formation").GetString();
                if (!FormationRules.TryParse(name, out var formation)) return "bad formation name " + name;

                var count = entry.GetProperty("count").GetInt32();
                var spacing = (float)entry.GetProperty("spacing").GetDouble();
                var depth = (float)entry.GetProperty("depthSpacing").GetDouble();

                var expected = new FormationSettings { SlotSpacing = spacing, DepthSpacing = depth };
                var actual = FormationRules.CalculateSlots(formation, Vector3.Zero, Vector3.UnitZ, count,
                    expected);
                var actualSlots = entry.GetProperty("slots");
                if (actual.Count != actualSlots.GetArrayLength())
                    return name + "/" + count + "/" + F(spacing) + ": expected " + actualSlots.GetArrayLength() +
                           " slots, got " + actual.Count;

                var slotIndex = 0;
                foreach (var point in actualSlots.EnumerateArray())
                {
                    var ex = (float)point[0].GetDouble();
                    var ey = (float)point[1].GetDouble();
                    var ez = (float)point[2].GetDouble();
                    var error = MathF.Max(MathF.Abs(actual[slotIndex].X - ex),
                        MathF.Max(MathF.Abs(actual[slotIndex].Y - ey), MathF.Abs(actual[slotIndex].Z - ez)));
                    if (error > FormationGolden.ToleranceMeters)
                        return name + "/" + count + "/" + F(spacing) + " slot " + slotIndex + " off by " +
                               F(error) + " m";
                    slotIndex++;
                }

                index++;
            }

            return index == expectedEntries ? null : "read " + index + " entries";
        }

        /// <summary>
        ///     Three cases worked by hand from the live formulas (FormationController.cs:147-231), not from
        ///     the generated golden. Report §"Hand-checked formation cases" carries the arithmetic.
        /// </summary>
        private static string FormationHandChecked()
        {
            var settings = new FormationSettings { SlotSpacing = 1.4f, DepthSpacing = 1.4f };

            var line = FormationRules.CalculateSlots(FormationType.Line, Vector3.Zero, Vector3.UnitZ, 5, settings);
            // n=5 > 4, so the adaptive step is 1.4 + (5-4)*0.08 = 1.48; t spans -0.5..0.5 over 4 gaps.
            var expectedLineX = new[] { -2.96f, -1.48f, 0f, 1.48f, 2.96f };
            for (var i = 0; i < expectedLineX.Length; i++)
            {
                if (!Near(line[i].X, expectedLineX[i]) || !Near(line[i].Y, 0f) || !Near(line[i].Z, 0f))
                    return "Line/5 slot " + i + " = " + line[i] + ", expected x=" + F(expectedLineX[i]);
            }

            var wedge = FormationRules.CalculateSlots(FormationType.Wedge, Vector3.Zero, Vector3.UnitZ, 3, settings);
            var expectedWedge = new[] { (0f, 0f), (-0.84f, -1.4f), (0.84f, -1.4f) };
            for (var i = 0; i < expectedWedge.Length; i++)
            {
                if (!Near(wedge[i].X, expectedWedge[i].Item1) || !Near(wedge[i].Z, expectedWedge[i].Item2))
                    return "Wedge/3 slot " + i + " = " + wedge[i] + ", expected (" + F(expectedWedge[i].Item1) +
                           ", " + F(expectedWedge[i].Item2) + ")";
            }

            var circle = FormationRules.CalculateSlots(
                FormationType.DefensiveCircle, Vector3.Zero, Vector3.UnitZ, 4, settings);
            var expectedCircle = new[] { (0f, 1.4f), (1.4f, 0f), (0f, -1.4f), (-1.4f, 0f) };
            for (var i = 0; i < expectedCircle.Length; i++)
            {
                if (!Near(circle[i].X, expectedCircle[i].Item1) || !Near(circle[i].Z, expectedCircle[i].Item2))
                    return "Circle/4 slot " + i + " = " + circle[i] + ", expected (" +
                           F(expectedCircle[i].Item1) + ", " + F(expectedCircle[i].Item2) + ")";
            }

            return null;
        }

        private static string FormationShapeAndFallback()
        {
            if (FormationRules.CalculateSlots(FormationType.Line, Vector3.Zero, Vector3.UnitZ, 0).Count != 0)
                return "count 0 must produce no slots";

            var zeroForward = FormationRules.CalculateSlots(
                FormationType.Wedge, Vector3.Zero, Vector3.Zero, 5, FormationSettings.Default);
            var plusZ = FormationRules.CalculateSlots(
                FormationType.Wedge, Vector3.Zero, Vector3.UnitZ, 5, FormationSettings.Default);
            for (var i = 0; i < plusZ.Count; i++)
                if (!Near(zeroForward[i].X, plusZ[i].X) || !Near(zeroForward[i].Z, plusZ[i].Z))
                    return "degenerate forward did not fall back to +Z at slot " + i;

            // Live maps Spread to BuildLine (FormationController.cs:123-125); the *grid* is DefaultMovement.
            var spread = FormationRules.CalculateSlots(
                FormationType.Spread, Vector3.Zero, Vector3.UnitZ, 4, new FormationSettings { SlotSpacing = 1.4f });
            var expectedSpreadX = new[] { -2.1f, -0.7f, 0.7f, 2.1f };
            for (var i = 0; i < expectedSpreadX.Length; i++)
                if (!Near(spread[i].X, expectedSpreadX[i]) || !Near(spread[i].Z, 0f))
                    return "Spread/4 slot " + i + " = " + spread[i] + " (must be a line)";

            var grid = FormationRules.CalculateSlots(
                FormationType.DefaultMovement, Vector3.Zero, Vector3.UnitZ, 4,
                new FormationSettings { SlotSpacing = 1.4f });
            var expectedGrid = new[] { (-0.7f, 0f), (0.7f, 0f), (-0.7f, -1.4f), (0.7f, -1.4f) };
            for (var i = 0; i < expectedGrid.Length; i++)
                if (!Near(grid[i].X, expectedGrid[i].Item1) || !Near(grid[i].Z, expectedGrid[i].Item2))
                    return "DefaultMovement/4 slot " + i + " = " + grid[i];

            var unknown = FormationRules.CalculateSlots(
                (FormationType)99, Vector3.Zero, Vector3.UnitZ, 4, FormationSettings.Default);
            if (unknown.Count != 4) return "unknown formation must fall back to the grid";
            return null;
        }

        private static string AdaptiveSlotSpacing()
        {
            if (!Near(FormationRules.AdaptiveSlotSpacing(4, 1.4f, 0.08f), 1.4f)) return "n=4 should not adapt";
            if (!Near(FormationRules.AdaptiveSlotSpacing(8, 1.4f, 0.08f), 1.72f)) return "n=8 should be 1.72";
            if (!Near(FormationRules.AdaptiveSlotSpacing(12, 1.4f, 0.08f), 2.04f)) return "n=12 should be 2.04";
            if (!Near(FormationRules.AdaptiveSlotSpacing(3, 0.2f, 0.08f), 0.5f)) return "floor must clamp to 0.5";
            if (!Near(FormationRules.AdaptiveSlotSpacing(8, 1.4f, -1f), 1.4f)) return "negative gain must clamp to 0";
            return null;
        }

        private static string PriorityOrder()
        {
            if (SquadOrderRules.Priority(SquadIntent.Retreat) <= SquadOrderRules.Priority(SquadIntent.Attack))
                return "retreat must outrank attack";
            if (SquadOrderRules.Priority(SquadIntent.Attack) <= SquadOrderRules.Priority(SquadIntent.Assist))
                return "attack must outrank assist";
            if (SquadOrderRules.Priority(SquadIntent.Assist) <= SquadOrderRules.Priority(SquadIntent.Stop))
                return "assist must outrank stop";
            if (SquadOrderRules.Priority(SquadIntent.None) != 0) return "none must rank 0";

            if (SquadOrderRules.Decide(true, 5, 2, true, 2.5f, true) != SquadIntent.Retreat)
                return "retreat must win when the ratio is met";
            if (SquadOrderRules.Decide(true, 1, 2, true, 2.5f, true) != SquadIntent.Attack)
                return "attack must win over assist";
            if (SquadOrderRules.Decide(true, 0, 2, true, 2.5f, true) != SquadIntent.Assist)
                return "assist must be chosen with no visible enemies";
            if (SquadOrderRules.Decide(true, 0, 2, true, 2.5f, false) != SquadIntent.Stop)
                return "stop is the fallback";
            if (SquadOrderRules.Decide(false, 5, 0, true, 2.5f, true) != SquadIntent.None)
                return "a unit that cannot act must do nothing";
            return null;
        }

        private static string RetreatThreshold()
        {
            if (!SquadOrderRules.ShouldRetreat(5, 2, true, 2.5f)) return "5/2 must retreat at 2.5";
            if (SquadOrderRules.ShouldRetreat(4, 2, true, 2.5f)) return "4/2 must not retreat";
            if (SquadOrderRules.ShouldRetreat(249, 100, true, 2.5f)) return "2.49 must not retreat";
            if (!SquadOrderRules.ShouldRetreat(250, 100, true, 2.5f)) return "2.50 must retreat";
            if (SquadOrderRules.ShouldRetreat(5, 2, false, 2.5f)) return "missing health must not retreat";
            if (SquadOrderRules.ShouldRetreat(0, 2, true, 2.5f)) return "no visible enemy must not retreat";
            if (SquadOrderRules.ShouldRetreat(100, 0, true, 2.5f)) return "no ally must not retreat";
            return null;
        }

        private static string RetreatPoint()
        {
            if (SquadOrderRules.TryRetreatPoint(Vector3.Zero, Array.Empty<Vector3>(), Vector3.UnitZ, 8f,
                    out _)) return "no threats must not produce a point";

            var self = new Vector3(8f, 0f, 0f);
            var threats = new List<Vector3> { new(10f, 0f, 0f), new(10f, 0f, 0f) };
            if (!SquadOrderRules.TryRetreatPoint(self, threats, Vector3.UnitZ, 8f, out var point))
                return "retreat point missing";
            if (!Near(Vector3.Distance(self, point), 8f)) return "point must be 8 m from the unit";
            if (!Near(point.X, 0f) || !Near(point.Z, 0f)) return "point must move directly away: " + point;

            // The unit stands on the centroid: live falls back to transform.forward, so the point is
            // exactly retreatDistance from the threat centroid.
            var coincident = new Vector3(10f, 0f, 0f);
            if (!SquadOrderRules.TryRetreatPoint(coincident, threats, Vector3.UnitZ, 8f, out var fallback))
                return "fallback retreat point missing";
            var centroid = new Vector3(10f, 0f, 0f);
            if (!Near(Vector3.Distance(centroid, fallback), 8f))
                return "fallback point must be 8 m from the centroid: " + fallback;
            if (!Near(fallback.Z, 8f)) return "fallback must use forward";
            return null;
        }

        private static string AssistSelection()
        {
            var self = Vector3.Zero;
            var candidates = new List<AssistCandidate>
            {
                new("a", new Vector3(10f, 0f, 0f), 20f, 100f, false),
                new("b", new Vector3(20f, 0f, 0f), 10f, 100f, false),
                new("c", new Vector3(5f, 0f, 0f), 35f, 100f, false),
                new("d", new Vector3(3f, 0f, 0f), 40f, 100f, false),
                new("e", new Vector3(1f, 0f, 0f), 1f, 100f, true),
                new("f", new Vector3(31f, 0f, 0f), 5f, 100f, false),
                new("g", new Vector3(30f, 0f, 0f), 30f, 100f, false)
            };

            var picked = SquadOrderRules.SelectAssistTarget(self, candidates, 0.4f, 30f);
            if (picked != 1) return "expected b (0.10 at 20 m), got index " + picked;

            var threshold = new List<AssistCandidate>
            {
                new("d", new Vector3(5f, 0f, 0f), 40f, 100f, false),
                new("g", new Vector3(30f, 0f, 0f), 30f, 100f, false)
            };
            if (SquadOrderRules.SelectAssistTarget(self, threshold, 0.4f, 30f) != 1)
                return "exactly 0.4 must be excluded; the 30 m ally should win";

            var tooFar = new List<AssistCandidate> { new("f", new Vector3(31f, 0f, 0f), 5f, 100f, false) };
            if (SquadOrderRules.SelectAssistTarget(self, tooFar, 0.4f, 30f) != -1)
                return "31 m must be outside the assist radius";

            var noMax = new List<AssistCandidate> { new("h", new Vector3(2f, 0f, 0f), 0f, 0f, false) };
            if (SquadOrderRules.SelectAssistTarget(self, noMax, 0.4f, 30f) != -1)
                return "max health 0 must yield ratio 1 and be skipped";
            return null;
        }

        private static string GreedyAssignment()
        {
            var members = new List<GroupMember>
            {
                new("m-c", new Vector3(0f, 0f, 0f), 0.35f),
                new("m-a", new Vector3(10f, 0f, 0f), 0.35f),
                new("m-b", new Vector3(5f, 0f, 0f), 0.35f),
                new("m-d", new Vector3(20f, 0f, 0f), 0.35f)
            };
            var slots = new List<Vector3>
            {
                new(0f, 0f, 0f), new(5f, 0f, 0f), new(10f, 0f, 0f), new(20f, 0f, 0f)
            };

            var first = GroupMoveRules.AssignGreedy(members, slots);
            var second = GroupMoveRules.AssignGreedy(members, slots);
            if (first.Count != 4) return "expected 4 assignments, got " + first.Count;

            var used = new HashSet<int>();
            for (var i = 0; i < first.Count; i++)
            {
                if (!used.Add(first[i].SlotIndex)) return "slot " + first[i].SlotIndex + " assigned twice";
                if (first[i].MemberId != second[i].MemberId || first[i].SlotIndex != second[i].SlotIndex)
                    return "assignment is not deterministic at " + i;
            }

            var byMember = new Dictionary<string, int>();
            foreach (var assignment in first) byMember[assignment.MemberId] = assignment.SlotIndex;
            if (byMember["m-a"] != 2 || byMember["m-b"] != 1 || byMember["m-c"] != 0 || byMember["m-d"] != 3)
                return "nearest-slot assignment changed";

            var duplicate = GroupMoveRules.AssignGreedy(
                new List<GroupMember> { new("x", Vector3.Zero), new("y", Vector3.Zero) },
                new List<Vector3> { Vector3.Zero, Vector3.Zero });
            if (duplicate.Count != 2 || duplicate[0].SlotIndex == duplicate[1].SlotIndex)
                return "two members must not share a slot index";
            return null;
        }

        private static string FollowSlotAlternates()
        {
            var settings = new FollowSettings { Style = FollowStyle.Loose };
            var plus = FollowRules.DesiredSlot(Vector3.Zero, Vector3.UnitZ, FollowRules.SideForIndex(0),
                FollowRules.LateralOffset(settings.Style), settings.FollowDistance);
            var minus = FollowRules.DesiredSlot(Vector3.Zero, Vector3.UnitZ, FollowRules.SideForIndex(1),
                FollowRules.LateralOffset(settings.Style), settings.FollowDistance);

            if (!Near(plus.X, 0.6f) || !Near(plus.Z, -2.5f)) return "first slot = " + plus;
            if (!Near(minus.X, -0.6f) || !Near(minus.Z, -2.5f)) return "second slot = " + minus;
            if (FollowRules.SideForIndex(0) != 1f || FollowRules.SideForIndex(1) != -1f ||
                FollowRules.SideForIndex(2) != 1f)
                return "sides must alternate by index";

            if (!Near(FollowRules.WidenedLateralOffset(0.6f, 2, 0.22f), 0.864f))
                return "lateral widen = " + FollowRules.WidenedLateralOffset(0.6f, 2, 0.22f);
            if (!Near(FollowRules.LateralOffset(FollowStyle.OrderedMarch), 0f)) return "ordered march must be 0";
            if (!Near(FollowRules.LateralOffset(FollowStyle.Free), 1.2f)) return "free must be 1.2";
            return null;
        }

        private static string FollowSmoothingAndRepulsion()
        {
            var repulsion = FollowRules.NeighborRepulsion(
                Vector3.Zero, new List<Vector3> { new(1f, 0f, 0f) }, 2.5f, 0.85f);
            if (!Near(repulsion.X, -0.51f) || !Near(repulsion.Z, 0f))
                return "repulsion = " + repulsion + ", expected (-0.51, 0, 0)";

            var smoothed = Vector3.Zero;
            var has = false;
            var first = FollowRules.ApplySlotMemory(ref smoothed, ref has, new Vector3(0f, 0f, -2.5f), 0.4f, 3.5f);
            if (!has || !Near(first.Z, -2.5f)) return "first slot must be adopted";
            var moved = FollowRules.ApplySlotMemory(ref smoothed, ref has, new Vector3(2f, 0f, -2.5f), 0.4f, 3.5f);
            if (!Near(moved.X, 0.8f)) return "blend should be 0.4 of a 2 m delta, got " + moved.X;

            has = false;
            smoothed = Vector3.Zero;
            var far = FollowRules.ApplySlotMemory(ref smoothed, ref has, new Vector3(9f, 0f, -2.5f), 0.4f, 3.5f);
            if (!Near(far.X, 9f)) return "a jump outside the memory radius must snap, got " + far.X;
            return null;
        }

        private static string StopClearsIntent()
        {
            var intent = new MoveIntent();
            intent.BeginMoveTo(new Vector3(5f, 0f, 5f), MoveArrivalProfile.GroupCommand);
            intent.DoorReissuePending = true;
            intent.DoorAutoOpenChecked = true;
            if (!intent.HasMoveTarget || !intent.IsMoving) return "BeginMoveTo did not set intent";

            intent.Stop();
            if (intent.HasMoveTarget) return "HasMoveTarget survived Stop";
            if (intent.IsMoving) return "IsMoving survived Stop";
            // Live Stop does not erase MoveTarget; only the intent flags. Mirroring that is deliberate.
            if (intent.MoveInput != System.Numerics.Vector2.Zero) return "MoveInput survived Stop";
            if (intent.DesiredMoveDirection != Vector3.Zero) return "DesiredMoveDirection survived Stop";
            if (intent.ActiveProfile != MoveArrivalProfile.Precise) return "profile must reset to Precise";
            if (intent.DoorReissuePending || intent.DoorAutoOpenChecked) return "door flags survived Stop";
            return null;
        }

        private static string DeconflictionSeparates()
        {
            var slots = new List<Vector3> { Vector3.Zero, Vector3.Zero, Vector3.Zero };
            GroupMoveRules.DeconflictSlots(slots, 1.2f, 8, 0.5f);
            GroupMoveRules.PushOutCollidingSlots(slots, Vector3.Zero, 1.2f, 8, 0.5f);
            GroupMoveRules.DeconflictSlots(slots, 1.2f, 8, 0.5f);
            var min = GroupMoveRules.ComputeMinPairwiseSeparation(slots);
            if (!(min > 0.5f)) return "three coincident slots stayed at " + F(min) + " m apart";

            var again = new List<Vector3> { Vector3.Zero, Vector3.Zero, Vector3.Zero };
            GroupMoveRules.DeconflictSlots(again, 1.2f, 8, 0.5f);
            GroupMoveRules.PushOutCollidingSlots(again, Vector3.Zero, 1.2f, 8, 0.5f);
            GroupMoveRules.DeconflictSlots(again, 1.2f, 8, 0.5f);
            for (var i = 0; i < slots.Count; i++)
                if (slots[i].X != again[i].X || slots[i].Z != again[i].Z)
                    return "deconfliction is not deterministic at slot " + i;
            return null;
        }

        private static string SpacingAndMinSeparation()
        {
            var settings = GroupMoveSettings.Default;
            if (!Near(GroupMoveRules.ComputeSlotSpacing(4, settings), 1.4f)) return "n=4 spacing";
            if (!Near(GroupMoveRules.ComputeSlotSpacing(8, settings), 1.72f)) return "n=8 spacing";
            if (!Near(GroupMoveRules.ComputeSlotSpacing(12, settings), 2.04f)) return "n=12 spacing";

            var members = new List<GroupMember>
            {
                new("a", Vector3.Zero, 0.35f), new("b", Vector3.Zero, 0.35f),
                new("c", Vector3.Zero, 0.35f), new("d", Vector3.Zero, 0.35f)
            };
            if (!Near(GroupMoveRules.ComputeMinSeparation(members, settings), 1.2f))
                return "0.35 m agents should hit the 1.2 m floor: " +
                       F(GroupMoveRules.ComputeMinSeparation(members, settings));

            var wide = new List<GroupMember>
            {
                new("a", Vector3.Zero, 1f), new("b", Vector3.Zero, 1f),
                new("c", Vector3.Zero, 1f), new("d", Vector3.Zero, 1f)
            };
            var expected = (0.35f + 4f) / 4f * 2.4f;
            if (!Near(GroupMoveRules.ComputeMinSeparation(wide, settings), expected))
                return "wide agents: " + F(GroupMoveRules.ComputeMinSeparation(wide, settings)) + " vs " +
                       F(expected);

            var solo = GroupMoveRules.ResolveGroupMove(
                new List<GroupMember> { new("solo", Vector3.Zero) }, new Vector3(3f, 0f, 4f), Vector3.UnitZ,
                null, settings);
            if (solo.Count != 1 || !Near(solo[0].Destination.X, 3f))
                return "a solo member goes straight to the destination";
            return null;
        }

        private static string TuningDefaultsCited()
        {
            if (!Near(SquadTuning.RetreatThreatRatio, 2.5f)) return "retreatThreatRatio";
            if (!Near(SquadTuning.RetreatDistance, 8f)) return "retreatDistance";
            if (!Near(SquadTuning.WoundedHpThreshold, 0.4f)) return "woundedHpThreshold";
            if (!Near(SquadTuning.AssistRadius, 30f)) return "assistRadius";
            if (!Near(SquadTuning.SlotSpacing, 1.4f)) return "slotSpacing";
            if (!Near(SquadTuning.FollowDistance, 2.5f)) return "followDistance";
            if (!Near(SquadTuning.FollowSlotSmoothing, 0.4f)) return "followSlotSmoothing";

            var seen = new Dictionary<string, TuningEntry>(StringComparer.Ordinal);
            foreach (var entry in SquadTuning.All)
            {
                if (!seen.TryAdd(entry.Name, entry)) return "duplicate tuning entry " + entry.Name;
                if (entry.Source.IndexOf(".cs:", StringComparison.Ordinal) < 0)
                    return entry.Name + " has no file:line citation";
                if (string.IsNullOrWhiteSpace(entry.Override))
                    return entry.Name + " has no override status";
            }

            if (seen.Count < 40) return "only " + seen.Count + " tuning entries";
            foreach (var pair in new[]
                     {
                         ("retreatThreatRatio", "2.5"), ("retreatDistance", "8"), ("woundedHpThreshold", "0.4"),
                         ("assistRadius", "30"), ("slotSpacing", "1.4"), ("adaptiveSpacingGain", "0.08")
                     })
            {
                if (!seen.TryGetValue(pair.Item1, out var entry)) return "missing tuning " + pair.Item1;
                if (entry.Value != pair.Item2) return pair.Item1 + " = " + entry.Value + ", expected " + pair.Item2;
            }

            if (!seen.TryGetValue("aiTickInterval", out var tick) ||
                !tick.Override.StartsWith("UNVERIFIED-OVERRIDE", StringComparison.Ordinal))
                return "aiTickInterval must be flagged UNVERIFIED-OVERRIDE";
            return null;
        }

        // ─────────────────────────────── helpers ───────────────────────────────

        private static bool Near(float a, float b) => MathF.Abs(a - b) <= Epsilon;

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
