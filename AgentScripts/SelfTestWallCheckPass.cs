using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Editor;

// Proves the new interior-wall check actually FIRES, by feeding it a deliberately broken plan.
//
// Generating buildings only shows it staying quiet, which is ambiguous: a pass that never runs and a
// pass that finds nothing look identical from the outside. So this builds a 2x2 grid split down the
// middle and then plants a wall where BOTH sides are the same room, which is the exact defect the
// pass exists to catch, and checks that it says so.
public static class SelfTestWallCheckPass
{
    private const float Cell = 3f;
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly List<string> Warnings = new();

    public static string Run()
    {
        var sb = new StringBuilder();
        var tool = typeof(ModularSingleLevelHouseGeneratorTool);

        var planType = tool.GetNestedType("GenerationPlan", BindingFlags.NonPublic);
        var floorPlanType = tool.GetNestedType("FloorRoomPlan", BindingFlags.NonPublic);
        var regionType = tool.GetNestedType("RoomRegion", BindingFlags.NonPublic);
        var wallType = tool.GetNestedType("WallSegment", BindingFlags.NonPublic);
        var plannedType = tool.GetNestedType("PlannedInteriorWallSegment", BindingFlags.NonPublic);
        var validate = tool.GetMethod("ValidateInteriorWalls", Private);
        if (planType == null || floorPlanType == null || regionType == null || wallType == null
            || plannedType == null || validate == null)
            return "reflection surface changed";

        var regionCtor = regionType.GetConstructor(new[]
        {
            typeof(int), typeof(int), typeof(int), typeof(int), typeof(string), typeof(RoomType)
        });
        var wallCtor = wallType.GetConstructor(new[] { typeof(Vector3), typeof(Quaternion) });
        var plannedCtor = plannedType.GetConstructor(new[]
        {
            wallType, typeof(int), typeof(int), typeof(int), typeof(bool)
        });
        if (regionCtor == null || wallCtor == null || plannedCtor == null)
            return "constructors not found";

        // A 2x2 footprint: room 0 owns ix 0, room 1 owns ix 1. The seam is x = Cell.
        var roomList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(regionType));
        roomList.Add(regionCtor.Invoke(new object[]
        {
            0, 0, 1, 2, "Left", RoomType.LivingRoom
        }));
        roomList.Add(regionCtor.Invoke(new object[]
        {
            1, 0, 2, 2, "Right", RoomType.Bedroom
        }));

        var roomAt = new int[2, 2];
        roomAt[0, 0] = 0; roomAt[0, 1] = 0;
        roomAt[1, 0] = 1; roomAt[1, 1] = 1;

        var floorPlan = Activator.CreateInstance(floorPlanType, nonPublic: true);
        floorPlanType.GetField("Rooms", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(floorPlan, roomList);
        floorPlanType.GetField("RoomAt", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(floorPlan, roomAt);

        var plannedList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(plannedType));

        // A 2x2 footprint: seams at seamIndex 0,1,2 and cells at cellIndex 0,1.
        //
        // GOOD: seam 1 between room 0 (ix 0) and room 1 (ix 1), at cell 0.
        plannedList.Add(Make(wallCtor, plannedCtor, 1, 0, 0, 1, 0));
        // GOOD: the same seam at cell 1.
        plannedList.Add(Make(wallCtor, plannedCtor, 1, 1, 0, 1, 1));
        // BAD: seam 0 is the footprint edge -> perimeter case.
        plannedList.Add(Make(wallCtor, plannedCtor, 0, 0, 0, 9, 2));
        // BAD: the seam between cell (0,0) and cell (0,1), which the grid gives the SAME room, so this
        // wall separates one room from itself. Declared 0-1, which is the one-room kind.
        var crossPos = new Vector3(Cell * 0.5f, 0.1f, Cell);
        var crossWall = wallCtor.Invoke(new object[] { crossPos, Quaternion.identity });
        plannedList.Add(plannedCtor.Invoke(new object[] { crossWall, 0, 1, 3, false }));
        // BAD: seam 1 again, where the grid has rooms 0 and 1, but declared 2-3. This is the exact shape
        // of the real defect found in Residential_1_Bedroom_3x3: a wall on a legitimate seam that its
        // room pair does not describe.
        plannedList.Add(Make(wallCtor, plannedCtor, 1, 0, 2, 3, 4));

        // Print what the pass will see, so a mis-built fixture is never mistaken for a pass bug.
        sb.Append("fixture walls (index, pos, eulerY, seamX, cellZ):\n");
        for (var i = 0; i < plannedList.Count; i++)
        {
            var seg = plannedList[i].GetType().GetField("Segment").GetValue(plannedList[i]);
            var pos = (Vector3)seg.GetType().GetField("Position").GetValue(seg);
            var rot = (Quaternion)seg.GetType().GetField("Rotation").GetValue(seg);
            sb.Append("  [").Append(i).Append("] pos=").Append(pos.ToString("F2"))
              .Append("  eulerY=").Append(rot.eulerAngles.y.ToString("F0"))
              .Append("  seamX=").Append(Mathf.RoundToInt(pos.x / Cell))
              .Append("  cellZ=").Append(Mathf.RoundToInt(pos.z / Cell)).Append('\n');
        }
        sb.Append('\n');

        floorPlanType.GetField("InteriorWalls", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.SetValue(floorPlan, plannedList);

        var plan = Activator.CreateInstance(planType, nonPublic: true);
        var plans = (IList)planType.GetField("FloorRoomPlans",
            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(plan);
        plans.Add(floorPlan);

        // Capture the pass's own warning.
        void Capture(string condition, string stackTrace, LogType type)
        {
            _ = stackTrace;
            if (condition == null) return;
            if (condition.IndexOf("Interior wall check", StringComparison.Ordinal) < 0) return;
            Warnings.Add(condition);
        }

        Application.logMessageReceived += Capture;
        try { validate.Invoke(null, new object[] { plan }); }
        finally { Application.logMessageReceived -= Capture; }

        sb.Append("warningsLogged=").Append(Warnings.Count).Append('\n');
        foreach (var w in Warnings) sb.Append(w).Append('\n');

        var text = string.Join("\n", Warnings);
        var sawPerimeter = text.IndexOf("[perimeter]", StringComparison.Ordinal) >= 0;
        var sawOneRoom = text.IndexOf("[one room]", StringComparison.Ordinal) >= 0;
        var sawPair = text.IndexOf("[pair]", StringComparison.Ordinal) >= 0;

        // Walls 0 and 1 are legitimate: they sit on a seam between two different rooms. Neither may be
        // reported. Wall 3 is the one planted mid-seam with the same room both sides.
        var goodWallsReported =
            text.IndexOf("IntWall_0_1_00", StringComparison.Ordinal) >= 0
            || text.IndexOf("IntWall_0_1_01", StringComparison.Ordinal) >= 0;

        sb.Append("\ndetectedPerimeter=").Append(sawPerimeter)
          .Append(" detectedOneRoom=").Append(sawOneRoom)
          .Append(" detectedPairMismatch=").Append(sawPair)
          .Append(" goodWallsFalselyReported=").Append(goodWallsReported).Append('\n');
        sb.Append(sawPerimeter && sawOneRoom && sawPair && !goodWallsReported
            ? "VERDICT: the pass detects all three defect kinds and leaves the two good walls alone.\n"
            : "VERDICT: the pass did not behave as intended — see the flags above.\n");

        Debug.Log("[SelfTestWallCheckPass] " + sb);
        return sb.ToString();
    }

    /// <summary>
    ///     Builds a wall from CELL INDICES rather than world coordinates. Expressing the fixture in the
    ///     same units the pass reasons in removed a run of arithmetic slips: a wall's seam index and the
    ///     cell it spans along that seam are what the check reads, so they should be what a test writes.
    /// </summary>
    private static object Make(ConstructorInfo wallCtor, ConstructorInfo plannedCtor,
        int seamIndex, int cellIndex, int roomA, int roomB, int index)
    {
        var pos = new Vector3(seamIndex * Cell, 0.1f, (cellIndex + 0.5f) * Cell);
        var wall = wallCtor.Invoke(new object[] { pos, Quaternion.Euler(0f, -90f, 0f) });
        return plannedCtor.Invoke(new object[] { wall, roomA, roomB, index, false });
    }
}
