using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Exterior door/window and interior doorway rules.</summary>
    public static class DoorWindowRules
    {
        public static IEnumerable<IPlanRule> All()
        {
            yield return new Rule("door_window_exclusive",
                "No segment is both a door and a window, and doors exist only on level 0.", CheckExclusive);
            yield return new Rule("front_door_room_allowed",
                "The room inside each ground door has BlockFrontDoor false.", CheckRoomAllowed);
            yield return new Rule("front_door_not_stair_cell",
                "A ground door never opens onto a stair cell or that stair's entrance cell.", CheckNotStair);
            yield return new Rule("commercial_door_on_storefront",
                "Commercial snap doors sit on the front row, except a corner storefront pins the corner segment.",
                CheckCommercialDoors);
            yield return new Rule("commercial_no_side_windows",
                "Commercial snap buildings carry no window on a side segment (index >= 2*levelWidth).",
                CheckCommercialWindows);
            yield return new Rule("doorway_not_blocked_by_stair",
                "No interior doorway touches a stair cell, its entrance cell or a skip-landing cell unless it is that stair's opening.",
                CheckDoorwayStair);
            yield return new Rule("template_exterior_door_range",
                "Exterior door count is inside the template's [MinExteriorDoors, MaxExteriorDoors] when set.",
                CheckTemplateRange);
        }

        private static void CheckExclusive(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            foreach (var segment in level.Perimeter)
            {
                if (segment.IsDoor && segment.IsWindow)
                    Report.Add(plan, into, "door_window_exclusive", level.Level,
                        "segment " + segment.SegmentIndex + " is both door and window",
                        new[] { PlanGeometry.SegmentCell(segment.SegmentIndex, level.Width, level.Depth) });
                if (segment.IsDoor && level.Level != 0)
                    Report.Add(plan, into, "door_window_exclusive", level.Level,
                        "segment " + segment.SegmentIndex + " is a door on non-ground level " + level.Level,
                        new[] { PlanGeometry.SegmentCell(segment.SegmentIndex, level.Width, level.Depth) });
            }
        }

        private static void CheckRoomAllowed(PlanView plan, List<Violation> into)
        {
            var level = PlanQuery.Level(plan, 0);
            if (level == null || plan.GroundDoorCountRequested <= 0)
                return;

            foreach (var segment in plan.GroundDoorIndices)
            {
                if (segment < 0 || segment >= 2 * level.Width + 2 * level.Depth)
                {
                    Report.Add(plan, into, "front_door_room_allowed", 0,
                        "door segment " + segment + " is outside the " + level.Width + "x" + level.Depth + " ring");
                    continue;
                }

                var cell = PlanGeometry.SegmentCell(segment, level.Width, level.Depth);
                var room = PlanQuery.RoomAt(level, cell.ix, cell.iz);
                if (room < 0)
                {
                    Report.Add(plan, into, "front_door_room_allowed", 0,
                        "door segment " + segment + " opens onto unowned cell (" + cell.ix + "," + cell.iz + ")",
                        new[] { cell });
                    continue;
                }

                var type = PlanQuery.RoomType(level, room);
                if (!plan.RoomConfigs.TryGetValue(type, out var config))
                {
                    Report.Add(plan, into, "front_door_room_allowed", 0,
                        "door opens into room " + room + " type " + type + " which has no config", new[] { cell });
                    continue;
                }

                if (!config.BlockFrontDoor)
                    continue;
                Report.Add(plan, into, "front_door_room_allowed", 0,
                    "door segment " + segment + " opens into room " + room + " (" + type +
                    ") whose BlockFrontDoor is true", new[] { cell });
            }
        }

        private static void CheckNotStair(PlanView plan, List<Violation> into)
        {
            var level = PlanQuery.Level(plan, 0);
            if (level == null || plan.GroundDoorCountRequested <= 0)
                return;

            var stairCells = PlanQuery.StairCells(plan, 0);
            var entrances = new HashSet<(int ix, int iz)>();
            foreach (var stair in plan.Stairs)
                if (stair.LowerLevel == 0)
                    entrances.Add(PlanGeometry.StairEntranceCell(stair));

            foreach (var segment in plan.GroundDoorIndices)
            {
                if (segment < 0 || segment >= 2 * level.Width + 2 * level.Depth)
                    continue;
                var cell = PlanGeometry.SegmentCell(segment, level.Width, level.Depth);
                if (stairCells.Contains(cell))
                    Report.Add(plan, into, "front_door_not_stair_cell", 0,
                        "door segment " + segment + " opens onto stair cell (" + cell.ix + "," + cell.iz + ")",
                        new[] { cell });
                else if (entrances.Contains(cell))
                    Report.Add(plan, into, "front_door_not_stair_cell", 0,
                        "door segment " + segment + " opens onto a stair entrance cell (" + cell.ix + "," +
                        cell.iz + ")", new[] { cell });
            }
        }

        private static void CheckCommercialDoors(PlanView plan, List<Violation> into)
        {
            if (!plan.IsCommercialSnap)
                return;
            var level = PlanQuery.Level(plan, 0);
            if (level == null)
                return;

            var storefrontWidth = plan.Width > 0 ? plan.Width : level.Width;
            foreach (var segment in plan.GroundDoorIndices)
            {
                var expected = plan.CornerStorefront
                    ? (plan.CornerSideIsLeft ? 0 : storefrontWidth - 1)
                    : -1;
                if (plan.CornerStorefront)
                {
                    if (segment != expected)
                        Report.Add(plan, into, "commercial_door_on_storefront", 0,
                            "corner storefront door is segment " + segment + ", expected " + expected +
                            (plan.CornerSideIsLeft ? " (left corner)" : " (right corner)"));
                }
                else if (segment < 0 || segment >= storefrontWidth)
                {
                    Report.Add(plan, into, "commercial_door_on_storefront", 0,
                        "commercial door segment " + segment + " is outside the front row 0.." +
                        (storefrontWidth - 1));
                }
            }
        }

        private static void CheckCommercialWindows(PlanView plan, List<Violation> into)
        {
            if (!plan.IsCommercialSnap)
                return;
            foreach (var level in plan.Levels)
            {
                var limit = 2 * level.Width;
                foreach (var segment in level.Perimeter)
                {
                    if (!segment.IsWindow || segment.SegmentIndex < limit)
                        continue;
                    Report.Add(plan, into, "commercial_no_side_windows", level.Level,
                        "window on segment " + segment.SegmentIndex + " >= 2*Width=" + limit,
                        new[] { PlanGeometry.SegmentCell(segment.SegmentIndex, level.Width, level.Depth) });
                }
            }
        }

        private static void CheckDoorwayStair(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;

                var touching = PlanQuery.StairCells(plan, level.Level);
                foreach (var stair in plan.Stairs)
                    if (stair.LowerLevel == level.Level)
                        touching.Add(PlanGeometry.StairEntranceCell(stair));
                foreach (var skip in plan.SkipUpperLanding)
                    if (skip.Level == level.Level)
                        touching.Add((skip.Ix, skip.Iz));
                if (touching.Count == 0)
                    continue;

                var openings = PlanQuery.StairOpenings(plan, level.Level);
                foreach (var wall in level.InteriorWalls)
                {
                    if (!wall.IsDoorway)
                        continue;
                    if (!PlanGeometry.TryEdge(wall, level.Width, level.Depth, out var edge))
                        continue;
                    if (openings.Contains(edge))
                        continue;
                    if (!touching.Contains((edge.Ax, edge.Az)) && !touching.Contains((edge.Bx, edge.Bz)))
                        continue;
                    Report.AddEdge(plan, into, "doorway_not_blocked_by_stair", level.Level,
                        "doorway touches a stair/entrance/skip cell but is not that stair's opening", edge,
                        new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                }
            }
        }

        private static void CheckTemplateRange(PlanView plan, List<Violation> into)
        {
            if (plan.MinExteriorDoors < 0 && plan.MaxExteriorDoors < 0)
                return;

            var doors = 0;
            foreach (var level in plan.Levels)
            foreach (var segment in level.Perimeter)
                if (segment.IsDoor)
                    doors++;

            if (plan.MinExteriorDoors >= 0 && doors < plan.MinExteriorDoors)
                Report.Add(plan, into, "template_exterior_door_range", -1,
                    "exterior doors=" + doors + " < MinExteriorDoors=" + plan.MinExteriorDoors);
            if (plan.MaxExteriorDoors >= 0 && doors > plan.MaxExteriorDoors)
                Report.Add(plan, into, "template_exterior_door_range", -1,
                    "exterior doors=" + doors + " > MaxExteriorDoors=" + plan.MaxExteriorDoors);
        }
    }
}
