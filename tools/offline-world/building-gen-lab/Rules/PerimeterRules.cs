using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Editor;

namespace Zombera.BuildingGenLab
{
    /// <summary>Perimeter ring and stacked-footprint rules.</summary>
    public static class PerimeterRules
    {
        public static IEnumerable<IPlanRule> All()
        {
            yield return new Rule("perimeter_ring_complete",
                "A level has exactly 2W+2D segments, each index once, at the geometry-truth position and yaw.",
                CheckRing);
            yield return new Rule("skyscraper_floor_within_lower",
                "Each level's rectangle (offset + size) sits inside the level below.", CheckWithinLower);
        }

        private static void CheckRing(PlanView plan, List<Violation> into)
        {
            var inset = ModularSingleLevelHouseGeneratorTool.LabWallInset;
            foreach (var level in plan.Levels)
            {
                var expected = 2 * level.Width + 2 * level.Depth;
                if (level.Perimeter.Count != expected)
                    Report.Add(plan, into, "perimeter_ring_complete", level.Level,
                        "ring has " + level.Perimeter.Count + " segments, expected " + expected +
                        " for " + level.Width + "x" + level.Depth);

                var byIndex = new Dictionary<int, PerimeterView>();
                foreach (var segment in level.Perimeter)
                {
                    var index = segment.SegmentIndex;
                    if (index < 0 || index >= expected)
                    {
                        Report.Add(plan, into, "perimeter_ring_complete", level.Level,
                            "segment index " + index + " is outside 0.." + (expected - 1));
                        continue;
                    }

                    if (byIndex.ContainsKey(index))
                    {
                        Report.Add(plan, into, "perimeter_ring_complete", level.Level,
                            "segment index " + index + " appears more than once",
                            new[] { PlanGeometry.SegmentCell(index, level.Width, level.Depth) });
                        continue;
                    }

                    byIndex[index] = segment;
                }

                for (var i = 0; i < expected; i++)
                {
                    if (!byIndex.TryGetValue(i, out var segment))
                    {
                        Report.Add(plan, into, "perimeter_ring_complete", level.Level,
                            "segment index " + i + " is missing (gap)",
                            new[] { PlanGeometry.SegmentCell(i, level.Width, level.Depth) });
                        continue;
                    }

                    CheckSegment(plan, into, level, segment, i, inset);
                }
            }
        }

        private static void CheckSegment(PlanView plan, List<Violation> into, LevelView level,
            PerimeterView segment, int index, float inset)
        {
            var cell = PlanGeometry.SegmentCell(index, level.Width, level.Depth);
            var (expectedX, expectedZ) = PlanGeometry.SegmentPosition(index, level.Width, level.Depth, inset);
            var actualX = segment.X - level.OffsetX;
            var actualZ = segment.Z - level.OffsetZ;
            if (Math.Abs(actualX - expectedX) > PlanGeometry.PositionTolerance ||
                Math.Abs(actualZ - expectedZ) > PlanGeometry.PositionTolerance)
            {
                Report.Add(plan, into, "perimeter_ring_complete", level.Level,
                    "segment " + index + " at (" + F(actualX) + "," + F(actualZ) + ") expected (" +
                    F(expectedX) + "," + F(expectedZ) + ")", new[] { cell });
            }

            var expectedYaw = PlanGeometry.SegmentYaw(index, level.Width, level.Depth);
            var actualYaw = PlanGeometry.Yaw(segment.RotY);
            if (actualYaw != expectedYaw)
                Report.Add(plan, into, "perimeter_ring_complete", level.Level,
                    "segment " + index + " yaw " + actualYaw + " expected " + expectedYaw, new[] { cell });
        }

        private static void CheckWithinLower(PlanView plan, List<Violation> into)
        {
            for (var i = 1; i < plan.Levels.Count; i++)
            {
                var lower = plan.Levels[i - 1];
                var upper = plan.Levels[i];

                var lowerMinX = lower.OffsetX - PlanGeometry.HalfCell;
                var lowerMaxX = lower.OffsetX + (lower.Width - 1) * (float)PlanGeometry.CellSize +
                                PlanGeometry.HalfCell;
                var lowerMinZ = lower.OffsetZ - PlanGeometry.HalfCell;
                var lowerMaxZ = lower.OffsetZ + (lower.Depth - 1) * (float)PlanGeometry.CellSize +
                                PlanGeometry.HalfCell;

                var upperMinX = upper.OffsetX - PlanGeometry.HalfCell;
                var upperMaxX = upper.OffsetX + (upper.Width - 1) * (float)PlanGeometry.CellSize +
                                PlanGeometry.HalfCell;
                var upperMinZ = upper.OffsetZ - PlanGeometry.HalfCell;
                var upperMaxZ = upper.OffsetZ + (upper.Depth - 1) * (float)PlanGeometry.CellSize +
                                PlanGeometry.HalfCell;

                if (upperMinX >= lowerMinX - PlanGeometry.PositionTolerance &&
                    upperMaxX <= lowerMaxX + PlanGeometry.PositionTolerance &&
                    upperMinZ >= lowerMinZ - PlanGeometry.PositionTolerance &&
                    upperMaxZ <= lowerMaxZ + PlanGeometry.PositionTolerance)
                    continue;

                Report.Add(plan, into, "skyscraper_floor_within_lower", upper.Level,
                    "level " + upper.Level + " rectangle x[" + F(upperMinX) + "," + F(upperMaxX) + "] z[" +
                    F(upperMinZ) + "," + F(upperMaxZ) + "] is not inside level " + lower.Level + " x[" +
                    F(lowerMinX) + "," + F(lowerMaxX) + "] z[" + F(lowerMinZ) + "," + F(lowerMaxZ) + "]");
            }
        }

        private static string F(float value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
