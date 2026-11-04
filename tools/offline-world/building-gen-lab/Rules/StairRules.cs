using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Stair placement, opening and skip-landing rules.</summary>
    public static class StairRules
    {
        public static IEnumerable<IPlanRule> All()
        {
            yield return new Rule("stair_count_matches",
                "Stairs.Count equals EffectiveStairCount, one per lower level 0..n-1.", CheckCount);
            yield return new Rule("stair_in_bounds",
                "A stair cell is inside both its lower and upper level grid.", CheckBounds);
            yield return new Rule("stair_entrance_in_footprint",
                "The lower entrance neighbour and the upper landing neighbour are both inside their grids.",
                CheckEntranceFootprint);
            yield return new Rule("stair_cell_is_stairwell",
                "On both levels the stair cell's room is Stairwell and owns exactly that one cell.",
                CheckStairwellRoom);
            yield return new Rule("stair_entrance_open",
                "The lower entrance edge and the upper landing edge carry no solid wall.", CheckEntranceOpen);
            yield return new Rule("stair_extra_opening",
                "No edge touching a stair cell is an unplanned hole (no piece, no arch, not an opening).",
                CheckExtraOpening);
            yield return new Rule("upper_landing_skipped",
                "SkipUpperLanding holds exactly the cell above each stair, and nothing else.", CheckSkipLanding);
        }

        private static void CheckCount(PlanView plan, List<Violation> into)
        {
            if (plan.Stairs.Count != plan.EffectiveStairCount)
                Report.Add(plan, into, "stair_count_matches", -1,
                    "Stairs.Count=" + plan.Stairs.Count + " EffectiveStairCount=" + plan.EffectiveStairCount);

            var seen = new HashSet<int>();
            foreach (var stair in plan.Stairs)
            {
                if (!seen.Add(stair.LowerLevel))
                    Report.Add(plan, into, "stair_count_matches", stair.LowerLevel,
                        "more than one stair claims lower level " + stair.LowerLevel);
                if (stair.LowerLevel < 0 || stair.LowerLevel >= plan.EffectiveStairCount)
                    Report.Add(plan, into, "stair_count_matches", stair.LowerLevel,
                        "stair lower level " + stair.LowerLevel + " is outside 0.." +
                        (plan.EffectiveStairCount - 1));
            }

            for (var level = 0; level < plan.EffectiveStairCount; level++)
                if (!seen.Contains(level))
                    Report.Add(plan, into, "stair_count_matches", level,
                        "no stair for lower level " + level);
        }

        private static void CheckBounds(PlanView plan, List<Violation> into)
        {
            foreach (var stair in plan.Stairs)
            {
                var lower = PlanQuery.Level(plan, stair.LowerLevel);
                var upper = PlanQuery.Level(plan, stair.LowerLevel + 1);
                if (lower != null && !PlanGeometry.InGrid(stair.Ix, stair.Iz, lower.Width, lower.Depth))
                    Report.Add(plan, into, "stair_in_bounds", stair.LowerLevel,
                        "stair cell (" + stair.Ix + "," + stair.Iz + ") is outside lower level " + lower.Width +
                        "x" + lower.Depth, new[] { (stair.Ix, stair.Iz) });
                if (upper != null && !PlanGeometry.InGrid(stair.Ix, stair.Iz, upper.Width, upper.Depth))
                    Report.Add(plan, into, "stair_in_bounds", upper.Level,
                        "stair cell (" + stair.Ix + "," + stair.Iz + ") is outside upper level " + upper.Width +
                        "x" + upper.Depth, new[] { (stair.Ix, stair.Iz) });
            }
        }

        private static void CheckEntranceFootprint(PlanView plan, List<Violation> into)
        {
            foreach (var stair in plan.Stairs)
            {
                var lower = PlanQuery.Level(plan, stair.LowerLevel);
                var upper = PlanQuery.Level(plan, stair.LowerLevel + 1);
                var entrance = PlanGeometry.StairEntranceCell(stair);
                var landing = PlanGeometry.StairLandingCell(stair);
                if (lower != null && !PlanGeometry.InGrid(entrance.ix, entrance.iz, lower.Width, lower.Depth))
                    Report.Add(plan, into, "stair_entrance_in_footprint", stair.LowerLevel,
                        "entrance cell (" + entrance.ix + "," + entrance.iz + ") is outside lower level " +
                        lower.Width + "x" + lower.Depth, new[] { entrance });
                if (upper != null && !PlanGeometry.InGrid(landing.ix, landing.iz, upper.Width, upper.Depth))
                    Report.Add(plan, into, "stair_entrance_in_footprint", upper.Level,
                        "landing cell (" + landing.ix + "," + landing.iz + ") is outside upper level " +
                        upper.Width + "x" + upper.Depth, new[] { landing });
            }
        }

        private static void CheckStairwellRoom(PlanView plan, List<Violation> into)
        {
            foreach (var stair in plan.Stairs)
            {
                CheckStairwellOn(plan, into, stair, plan.Levels.Find(l => l.Level == stair.LowerLevel));
                CheckStairwellOn(plan, into, stair, plan.Levels.Find(l => l.Level == stair.LowerLevel + 1));
            }
        }

        private static void CheckStairwellOn(PlanView plan, List<Violation> into, StairView stair, LevelView level)
        {
            if (level == null || !PlanQuery.HasInterior(level))
                return;
            if (!PlanGeometry.InGrid(stair.Ix, stair.Iz, level.Width, level.Depth))
                return;

            var room = PlanQuery.RoomAt(level, stair.Ix, stair.Iz);
            if (room < 0)
            {
                Report.Add(plan, into, "stair_cell_is_stairwell", level.Level,
                    "stair cell (" + stair.Ix + "," + stair.Iz + ") is not owned by any room",
                    new[] { (stair.Ix, stair.Iz) });
                return;
            }

            var type = PlanQuery.RoomType(level, room);
            if (!string.Equals(type, "Stairwell", StringComparison.Ordinal))
            {
                Report.Add(plan, into, "stair_cell_is_stairwell", level.Level,
                    "stair cell (" + stair.Ix + "," + stair.Iz + ") belongs to room " + room + " (" + type +
                    ")", new[] { (stair.Ix, stair.Iz) });
                return;
            }

            var owned = PlanQuery.OwnedCells(level, room);
            if (owned.Count != 1)
                Report.Add(plan, into, "stair_cell_is_stairwell", level.Level,
                    "stairwell room " + room + " owns " + owned.Count + " cells, expected exactly the stair cell",
                    owned);
        }

        private static void CheckEntranceOpen(PlanView plan, List<Violation> into)
        {
            foreach (var stair in plan.Stairs)
            {
                var lower = PlanQuery.Level(plan, stair.LowerLevel);
                if (lower != null)
                    CheckOpen(plan, into, lower, PlanGeometry.StairEntranceEdge(stair), "lower entrance");
                var upper = PlanQuery.Level(plan, stair.LowerLevel + 1);
                if (upper != null)
                    CheckOpen(plan, into, upper, PlanGeometry.StairLandingEdge(stair), "upper landing");
            }
        }

        private static void CheckOpen(PlanView plan, List<Violation> into, LevelView level, Edge edge,
            string what)
        {
            var pieces = PlanQuery.PieceEdgeMap(level);
            var arches = PlanQuery.ArchEdgeSet(level);
            if (arches.Contains(edge))
                return;
            if (!pieces.TryGetValue(edge, out var list))
                return;
            foreach (var piece in list)
                if (piece.IsDoorway)
                    return;
            Report.AddEdge(plan, into, "stair_entrance_open", level.Level,
                what + " edge carries a solid wall", edge,
                new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
        }

        private static void CheckExtraOpening(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                var stairCells = PlanQuery.StairCells(plan, level.Level);
                if (stairCells.Count == 0)
                    continue;
                var openings = PlanQuery.StairOpenings(plan, level.Level);
                var pieces = PlanQuery.PieceEdgeMap(level);
                var arches = PlanQuery.ArchEdgeSet(level);

                foreach (var (ix, iz) in stairCells)
                {
                    if (!PlanGeometry.InGrid(ix, iz, level.Width, level.Depth))
                        continue;
                    foreach (var (nx, nz) in PlanQuery.Neighbours(ix, iz))
                    {
                        if (!PlanGeometry.InGrid(nx, nz, level.Width, level.Depth))
                            continue;
                        var edge = new Edge(ix, iz, nx, nz);
                        if (openings.Contains(edge) || arches.Contains(edge) || pieces.ContainsKey(edge))
                            continue;
                        Report.AddEdge(plan, into, "stair_extra_opening", level.Level,
                            "edge touching stair cell (" + ix + "," + iz + ") is an unplanned hole", edge,
                            new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                    }
                }
            }
        }

        private static void CheckSkipLanding(PlanView plan, List<Violation> into)
        {
            var expected = new HashSet<(int Level, int Ix, int Iz)>();
            foreach (var stair in plan.Stairs)
                expected.Add((stair.LowerLevel + 1, stair.Ix, stair.Iz));

            var actual = new HashSet<(int Level, int Ix, int Iz)>();
            foreach (var skip in plan.SkipUpperLanding)
                actual.Add((skip.Level, skip.Ix, skip.Iz));

            foreach (var cell in expected)
                if (!actual.Contains(cell))
                    Report.Add(plan, into, "upper_landing_skipped", cell.Level,
                        "missing skip landing for the cell above the level-" + (cell.Level - 1) + " stair",
                        new[] { (cell.Ix, cell.Iz) });
            foreach (var cell in actual)
                if (!expected.Contains(cell))
                    Report.Add(plan, into, "upper_landing_skipped", cell.Level,
                        "skip landing on a cell with no stair below",
                        new[] { (cell.Ix, cell.Iz) });
        }
    }
}
