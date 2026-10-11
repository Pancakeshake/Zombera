using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Editor;

// Deterministic self-test of the interior-wall joint pass.
//
// Generation is not seed-reproducible (the template's room placement re-rolls), so a probe over a
// generated house cannot be relied on to exercise a T-junction or a crossing. This drives the
// resolver directly with synthetic wall sets through reflection — the nested model types are
// private, so everything below is object-typed on purpose.
public static class SelfTestInteriorWallJoints
{
    private const float Cell = 3f;
    private const float Thickness = 0.1f;
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;

    private static Type _tool;
    private static ConstructorInfo _wallCtor;
    private static ConstructorInfo _plannedCtor;
    private static MethodInfo _resolve;
    private static FieldInfo _planFloorPlans;
    private static FieldInfo _floorPlanWalls;

    private static int _passed, _failed;
    private static readonly StringBuilder Log = new();

    public static string Run()
    {
        _tool = typeof(Zombera.Editor.ModularSingleLevelHouseGeneratorTool);

        var wallType = _tool.GetNestedType("WallSegment", BindingFlags.NonPublic);
        var plannedType = _tool.GetNestedType("PlannedInteriorWallSegment", BindingFlags.NonPublic);
        var planType = _tool.GetNestedType("GenerationPlan", BindingFlags.NonPublic);
        var floorPlanType = _tool.GetNestedType("FloorRoomPlan", BindingFlags.NonPublic);
        if (wallType == null || plannedType == null || planType == null || floorPlanType == null)
            return "nested types not found";

        _wallCtor = wallType.GetConstructor(new[] { typeof(Vector3), typeof(Quaternion) });
        _plannedCtor = plannedType.GetConstructor(new[]
        {
            wallType, typeof(int), typeof(int), typeof(int), typeof(bool)
        });
        _resolve = _tool.GetMethod("ResolveInteriorWallJoints", Private);
        _planFloorPlans = planType.GetField("FloorRoomPlans", BindingFlags.NonPublic | BindingFlags.Instance);
        _floorPlanWalls = floorPlanType.GetField("InteriorWalls", BindingFlags.NonPublic | BindingFlags.Instance);

        if (_wallCtor == null || _plannedCtor == null || _resolve == null
            || _planFloorPlans == null || _floorPlanWalls == null)
            return "reflection surface changed: " + Describe();

        RunChecks();
        Log.Append('\n').Append("passed=").Append(_passed).Append(" failed=").Append(_failed).Append('\n');

        var report = Log.ToString();
        Report(report, _failed == 0);
        return report;
    }

    private static void RunChecks()
    {
        // A piece's pivot is its centre, so its span along the run is [Start, Start + Cell].
        // Every assertion below is on spans, never on pivots.

        // ── 1. T-junction: the stem's cap must be pulled INSIDE the through wall ──
        // The through wall's near face is at z=6 minus half its thickness. The cap belongs just inside
        // that face, not proud of it.
        var t = new List<object>
        {
            AlongXWall(0f, 6f, 1),   // through wall, span x [0,3] on line z=6
            AlongXWall(3f, 6f, 1),   // continues x [3,6]
            AlongZWall(3f, 4.5f, 1), // stem, line x=3, span z [4.5,7.5]
        };
        Solve(t);
        Expect("T-junction: through wall untouched",
            Near(StartX(t[0]), 0f) && Near(StartX(t[1]), 3f), All(t));
        Expect("T-junction: stem's abutting end pulled inside the neighbour, past z=4.45",
            StartZ(t[2]) <= 4.45f, All(t));
        Expect("T-junction: stem's free end untouched at z=7.5",
            Near(StartZ(t[2]) + Cell, 7.5f), All(t));

        // ── 2. Crossing: both arms terminate, so both extend ──
        var cross = new List<object>
        {
            AlongZWall(6f, 1.5f, 1), // line x=6, span z [1.5,4.5]
            AlongZWall(6f, 4.5f, 1), //          span z [4.5,7.5]
            AlongXWall(3f, 6f, 1),   // line z=6, span x [3,6]
            AlongXWall(6f, 6f, 1),   //          span x [6,9]
        };
        Solve(cross);
        Expect("crossing: far Z arm untouched at z=1.5", Near(StartZ(cross[0]), 1.5f), All(cross));
        Expect("crossing: Z arm reaches past z=6.05", StartZ(cross[1]) + Cell >= 6.05f, All(cross));
        Expect("crossing: X arm reaches past x=6.05", StartX(cross[3]) + Cell >= 6.05f, All(cross));
        Expect("crossing: far X arm untouched at x=3", Near(StartX(cross[2]), 3f), All(cross));

        // ── 3. A flanked end ──
        // The Z run starts flush against the X run's side, so the Z end sits inside the X run's span
        // rather than at its end. The joint rule leaves it alone: the X run's flank is already the
        // finished surface there. KNOWN LIMITATION: the corner block at (6, 0) is then filled by the X
        // run alone only out to x=6, so the sliver between x=6 and x=6.05 on the z<0 side stays open.
        var l = new List<object>
        {
            AlongXWall(3f, 0f, 1), // line z=0, span x [3,6]
            AlongZWall(6f, 0f, 1), // line x=6, span z [0,3]
        };
        Solve(l);
        Expect("flanked end: neither run moves", Near(StartX(l[0]), 3f) && Near(StartZ(l[1]), 0f), All(l));
        Expect("flanked end: the runs stay at right angles, touching",
            Near(StartX(l[0]) + Cell, 6f) && Near(StartZ(l[1]), 0f), All(l));

        // ── 9. Two runs meeting on one line from different sides: both ends are exposed, so both
        //        advance half a thickness and the join closes. ──
        var open = new List<object>
        {
            AlongXWall(3f, 6f, 1),  // line z=6, span x [3,6]
            AlongZWall(6f, 6f, 1),  // line x=6, span z [6,9]
        };
        Solve(open);
        Expect("opposed ends: X run closes its end", StartX(open[0]) + Cell >= 6.05f, All(open));
        Expect("opposed ends: Z run closes its end", StartZ(open[1]) + Cell >= 6.05f, All(open));

        // ── 10. The same corner mirrored into the other quadrant, so no axis or sign is special-cased.
        //        Both runs stop on the meeting line, so both ends are exposed and both close. ──
        var mirrored = new List<object>
        {
            AlongXWall(0f, 0f, 1), // line z=0, span x [0,3]
            AlongZWall(3f, 0f, 1), // line x=3, span z [0,3]
        };
        Solve(mirrored);
        Expect("mirrored: X run closes its end", StartX(mirrored[0]) + Cell >= 3.05f, All(mirrored));
        Expect("mirrored: Z run's low end closes", StartZ(mirrored[1]) <= -0.05f, All(mirrored));

        // ── 11. Offset runs must NOT be joined: the X run ends at (6,0) but the only perpendicular
        //        run is on the z=3 line, three metres away. ──
        var offset = new List<object>
        {
            AlongXWall(3f, 0f, 1),  // line z=0, span x [3,6]
            AlongZWall(6f, 3f, 1),  // line x=6, span z [3,6] — same x, different z
        };
        Solve(offset);
        Expect("offset runs: nothing moves", Near(StartX(offset[0]), 3f) && Near(StartZ(offset[1]), 3f),
            All(offset));

        // ── 4. Isolated wall: nothing perpendicular, nothing moves ──
        var alone = new List<object> { AlongXWall(0f, 0f, 1) };
        Solve(alone);
        Expect("isolated wall untouched",
            Near(StartX(alone[0]), 0f) && Near(Pos(alone[0]).z, 0f), All(alone));

        // ── 5. A doorway is a full cell of missing wall: no run may bridge it ──
        var door = new List<object>
        {
            AlongXWall(0f, 0f, 1), // span x [0,3]
            AlongXWall(6f, 0f, 1), // span x [6,9]; x [3,6] is the doorway
        };
        Solve(door);
        Expect("doorway: run does not bridge the gap",
            Near(StartX(door[0]), 0f) && Near(StartX(door[1]), 6f), All(door));

        // ── 6. Seam inside a run: only the run's outer end may move ──
        var seam = new List<object>
        {
            AlongXWall(0f, 6f, 1),   // span x [0,3]
            AlongXWall(3f, 6f, 1),   // span x [3,6]
            AlongZWall(3f, 4.5f, 1), // stem arriving at the seam
        };
        Solve(seam);
        Expect("seam inside a run: the seam itself does not move",
            Near(StartX(seam[0]), 0f) && Near(StartX(seam[1]), 3f), All(seam));

        // ── 7. Idempotence: a second pass must not march the walls further ──
        var twice = new List<object> { AlongXWall(3f, 6f, 1), AlongZWall(3f, 4.5f, 1) };
        Solve(twice);
        var onceStart = StartZ(twice[1]);
        Solve(twice);
        Expect("idempotent: a second pass does not move the stem again",
            Near(StartZ(twice[1]), onceStart), All(twice));

        // ── 8. Two collinear pieces of one run with no joints: untouched ──
        var run = new List<object> { AlongXWall(0f, 0f, 1), AlongXWall(3f, 0f, 1) };
        Solve(run);
        Expect("collinear run with no joints is untouched",
            Near(StartX(run[0]), 0f) && Near(StartX(run[1]), 3f), All(run));
    }

    // ── reflection helpers ───────────────────────────────────────────────────────

    private static Vector3 Pos(object planned)
    {
        var segment = planned.GetType().GetField("Segment").GetValue(planned);
        return (Vector3)segment.GetType().GetField("Position").GetValue(segment);
    }

    private static Quaternion Rot(object planned)
    {
        var segment = planned.GetType().GetField("Segment").GetValue(planned);
        return (Quaternion)segment.GetType().GetField("Rotation").GetValue(segment);
    }

    private static bool InsideAlongX(Vector3 centre, float px, float pz) =>
        px >= centre.x - Cell * 0.5f - 0.001f && px <= centre.x + Cell * 0.5f + 0.001f
        && pz >= centre.z - Thickness * 0.5f - 0.001f && pz <= centre.z + Thickness * 0.5f + 0.001f;

    private static bool InsideAlongZ(Vector3 centre, float px, float pz) =>
        pz >= centre.z - Cell * 0.5f - 0.001f && pz <= centre.z + Cell * 0.5f + 0.001f
        && px >= centre.x - Thickness * 0.5f - 0.001f && px <= centre.x + Thickness * 0.5f + 0.001f;

    private static object AlongXWall(float startX, float lineZ, int segmentIndex)
    {
        var wall = _wallCtor.Invoke(new object[]
        {
            new Vector3(startX + Cell * 0.5f, 0.1f, lineZ), Quaternion.identity
        });
        return _plannedCtor.Invoke(new object[] { wall, 0, 1, segmentIndex, false });
    }

    private static object AlongZWall(float lineX, float startZ, int segmentIndex)
    {
        var wall = _wallCtor.Invoke(new object[]
        {
            new Vector3(lineX, 0.1f, startZ + Cell * 0.5f), Quaternion.Euler(0f, -90f, 0f)
        });
        return _plannedCtor.Invoke(new object[] { wall, 0, 1, segmentIndex, false });
    }

    private static void Solve(List<object> walls)
    {
        var floorPlanType = _tool.GetNestedType("FloorRoomPlan", BindingFlags.NonPublic);
        var planType = _tool.GetNestedType("GenerationPlan", BindingFlags.NonPublic);

        var floorPlan = Activator.CreateInstance(floorPlanType, nonPublic: true);
        var typed = (System.Collections.IList)_floorPlanWalls.GetValue(floorPlan);
        foreach (var wall in walls)
            typed.Add(wall);

        var plan = Activator.CreateInstance(planType, nonPublic: true);
        var plans = (System.Collections.IList)_planFloorPlans.GetValue(plan);
        plans.Add(floorPlan);

        _resolve.Invoke(null, new object[] { plan });

        // Hand the caller exactly what the resolver left in the planner's own list. Reconstructing
        // the pass by hand would NOT be equivalent: the extension is relative to the current
        // geometry, so running it twice over one list reverts the first result.
        walls.Clear();
        for (var i = 0; i < typed.Count; i++)
            walls.Add(typed[i]);
    }

    // ── span helpers and reporting ────────────────────────────────────────────────
    private static float StartX(object planned) => Pos(planned).x - Cell * 0.5f;

    private static float StartZ(object planned) => Pos(planned).z - Cell * 0.5f;

    private static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.001f;

    /// <summary>Full span readout for both axes, so a failure shows the real geometry.</summary>
    private static string All(List<object> walls)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < walls.Count; i++)
        {
            var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, Rot(walls[i]).eulerAngles.y)) <= 45f;
            var line = alongX ? Pos(walls[i]).z : Pos(walls[i]).x;
            var start = alongX ? StartX(walls[i]) : StartZ(walls[i]);
            sb.Append('#').Append(i).Append(alongX ? " X|z=" : " Z|x=")
              .Append(line.ToString("F3"))
              .Append(alongX ? " x=[" : " z=[")
              .Append(start.ToString("F3")).Append("..")
              .Append((start + Cell).ToString("F3")).Append("]  ");
        }
        return sb.ToString();
    }

    private static void Expect(string what, bool ok, string detail = null)
    {
        if (ok)
        {
            _passed++;
            Log.Append("  PASS  ").Append(what).Append('\n');
            return;
        }

        _failed++;
        Log.Append("  FAIL  ").Append(what);
        if (!string.IsNullOrEmpty(detail)) Log.Append("   (").Append(detail).Append(')');
        Log.Append('\n');
    }

    private static string FieldTypes()    {
        var runType = _tool.GetNestedType("InteriorWallRun", BindingFlags.NonPublic);
        if (runType == null) return "(no run type)";

        var shift = _tool.GetMethod("ResolveEndShift", Private);
        var find = _tool.GetMethod("FindAbuttingRun", Private);
        return "find=" + (find == null ? "missing" : find.GetParameters().Length + " params")
               + " shift=" + (shift == null ? "missing" : shift.GetParameters().Length + " params")
               + " AxisType=" + runType.GetField("Axis").FieldType.Name
               + " LineType=" + runType.GetField("Line").FieldType.Name
               + " LoType=" + runType.GetField("Lo").FieldType.Name;
    }

    private static string Describe() =>
        "wallCtor=" + (_wallCtor != null) + " plannedCtor=" + (_plannedCtor != null)
        + " resolve=" + (_resolve != null) + " planPlans=" + (_planFloorPlans != null)
        + " floorWalls=" + (_floorPlanWalls != null);

    private static void Report(string report, bool ok)
    {
        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "selftest-interior-joints.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, report);

        if (ok) Debug.Log("[SelfTestInteriorWallJoints] all checks passed\n" + report);
        else Debug.LogError("[SelfTestInteriorWallJoints] failures:\n" + report);
    }
}
