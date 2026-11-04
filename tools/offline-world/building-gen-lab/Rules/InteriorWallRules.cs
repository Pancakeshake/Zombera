using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Interior-wall rules, all measured against geometry truth and the plan's own grid.</summary>
    public static class InteriorWallRules
    {
        public static IEnumerable<IPlanRule> All()
        {
            yield return new Rule("wall_on_seam",
                "Every piece resolves by geometry truth to an in-grid cell seam.", CheckOnSeam);
            yield return new Rule("wall_separates_two_rooms",
                "A piece between two cells of the same room walls a room from itself.", CheckSeparates);
            yield return new Rule("wall_pair_matches_grid",
                "The declared RoomA/RoomB equals the pair the grid has, in either order.", CheckPairMatches);
            yield return new Rule("edge_not_doubled",
                "At most one piece per edge, and no piece on an edge an arch tile already covers.", CheckNotDoubled);
            yield return new Rule("room_edge_not_a_hole",
                "Every different-room cell edge carries a piece or an arch tile, unless it is a stair opening.",
                CheckNoHoles);
            yield return new Rule("generator_wall_lookup_correct",
                "The generator's real TryWallCellPair result equals the geometry-truth edge.", CheckGeneratorWalls);
            yield return new Rule("generator_arch_lookup_correct",
                "The generator's real CoveredCellEdges set equals the geometry-truth arch tile edges.",
                CheckGeneratorArches);
        }

        private static void CheckOnSeam(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            foreach (var wall in level.InteriorWalls)
            {
                if (PlanGeometry.TryEdge(wall, level.Width, level.Depth, out _))
                    continue;
                Report.Add(plan, into, "wall_on_seam", level.Level,
                    "piece at (" + F(wall.X) + "," + F(wall.Z) + ") axis=" +
                    (wall.AlongX ? "AlongX" : "AlongZ") + " is off-seam or outside the " +
                    level.Width + "x" + level.Depth + " grid");
            }
        }

        private static void CheckSeparates(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;
                foreach (var wall in level.InteriorWalls)
                {
                    if (!PlanGeometry.TryEdge(wall, level.Width, level.Depth, out var edge))
                        continue;
                    var roomA = PlanQuery.RoomAt(level, edge.Ax, edge.Az);
                    var roomB = PlanQuery.RoomAt(level, edge.Bx, edge.Bz);
                    if (roomA != roomB)
                        continue;
                    Report.AddEdge(plan, into, "wall_separates_two_rooms", level.Level,
                        "piece separates cells that both belong to room " + roomA + " (" +
                        PlanQuery.RoomType(level, roomA) + ")", edge,
                        new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                }
            }
        }

        private static void CheckPairMatches(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;
                foreach (var wall in level.InteriorWalls)
                {
                    if (!PlanGeometry.TryEdge(wall, level.Width, level.Depth, out var edge))
                        continue;
                    var roomA = PlanQuery.RoomAt(level, edge.Ax, edge.Az);
                    var roomB = PlanQuery.RoomAt(level, edge.Bx, edge.Bz);
                    if (SamePair(wall.RoomA, wall.RoomB, roomA, roomB))
                        continue;
                    Report.AddEdge(plan, into, "wall_pair_matches_grid", level.Level,
                        "declared " + wall.RoomA + "|" + wall.RoomB + " but grid has " + roomA + "|" + roomB,
                        edge, new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                }
            }
        }

        private static void CheckNotDoubled(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                var map = PlanQuery.PieceEdgeMap(level);
                foreach (var pair in map)
                {
                    if (pair.Value.Count <= 1)
                        continue;
                    Report.AddEdge(plan, into, "edge_not_doubled", level.Level,
                        pair.Value.Count + " pieces on one edge", pair.Key,
                        new[] { (pair.Key.Ax, pair.Key.Az), (pair.Key.Bx, pair.Key.Bz) });
                }

                var arches = PlanQuery.ArchEdgeSet(level);
                if (arches.Count == 0)
                    continue;
                foreach (var wall in level.InteriorWalls)
                {
                    if (!PlanGeometry.TryEdge(wall, level.Width, level.Depth, out var edge))
                        continue;
                    if (!arches.Contains(edge))
                        continue;
                    Report.AddEdge(plan, into, "edge_not_doubled", level.Level,
                        "piece sits on an edge an arch tile already covers", edge,
                        new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                }
            }
        }

        private static void CheckNoHoles(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;
                var pieces = PlanQuery.PieceEdgeMap(level);
                var arches = PlanQuery.ArchEdgeSet(level);
                var openings = PlanQuery.StairOpenings(plan, level.Level);

                ForEachRoomEdge(level, (edge, roomA, roomB) =>
                {
                    if (openings.Contains(edge) || pieces.ContainsKey(edge) || arches.Contains(edge))
                        return;
                    Report.AddEdge(plan, into, "room_edge_not_a_hole", level.Level,
                        "rooms " + roomA + "(" + PlanQuery.RoomType(level, roomA) + ") and " + roomB + "(" +
                        PlanQuery.RoomType(level, roomB) + ") are joined by a bare gap", edge,
                        new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                });
            }
        }

        private static void CheckGeneratorWalls(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            foreach (var wall in level.InteriorWalls)
            {
                var truthOk = PlanGeometry.TryEdge(wall, level.Width, level.Depth, out var truth);
                if (!truthOk)
                {
                    if (wall.GenResolved)
                        Report.Add(plan, into, "generator_wall_lookup_correct", level.Level,
                            "off-seam piece resolved by generator to " +
                            GenPair(wall) + " but geometry truth has no in-grid seam");
                    continue;
                }

                if (!wall.GenResolved)
                {
                    Report.AddEdge(plan, into, "generator_wall_lookup_correct", level.Level,
                        "generator did not resolve an on-seam in-grid piece at (" + F(wall.X) + "," +
                        F(wall.Z) + "); truth=" + truth, truth,
                        new[] { (truth.Ax, truth.Az), (truth.Bx, truth.Bz) });
                    continue;
                }

                var gen = new Edge(wall.GenAx, wall.GenAz, wall.GenBx, wall.GenBz);
                if (gen.Equals(truth))
                    continue;
                Report.AddEdge(plan, into, "generator_wall_lookup_correct", level.Level,
                    "generator pair " + gen + " != truth " + truth + " at (" + F(wall.X) + "," + F(wall.Z) + ")",
                    truth, new[] { (truth.Ax, truth.Az), (truth.Bx, truth.Bz) });
            }
        }

        private static void CheckGeneratorArches(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                var truth = new HashSet<Edge>();
                foreach (var arch in level.Arches)
                    foreach (var edge in PlanGeometry.ArchEdges(arch))
                        truth.Add(edge);

                var gen = new HashSet<Edge>();
                foreach (var (ax, az, bx, bz) in level.GenArchCovered)
                    gen.Add(new Edge(ax, az, bx, bz));

                foreach (var edge in truth)
                {
                    if (gen.Contains(edge))
                        continue;
                    Report.AddEdge(plan, into, "generator_arch_lookup_correct", level.Level,
                        "truth arch edge missing from generator CoveredCellEdges", edge,
                        new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                }

                foreach (var edge in gen)
                {
                    if (truth.Contains(edge))
                        continue;
                    Report.AddEdge(plan, into, "generator_arch_lookup_correct", level.Level,
                        "generator CoveredCellEdges has an edge no arch tile covers", edge,
                        new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                }
            }
        }

        public static void ForEachRoomEdge(LevelView level, Action<Edge, int, int> action)
        {
            for (var ix = 0; ix < level.Width; ix++)
            for (var iz = 0; iz < level.Depth; iz++)
            {
                var roomA = PlanQuery.RoomAt(level, ix, iz);
                if (roomA < 0)
                    continue;
                foreach (var (nx, nz) in PlanQuery.Neighbours(ix, iz))
                {
                    if (nx < ix || (nx == ix && nz < iz))
                        continue;
                    if (!PlanGeometry.InGrid(nx, nz, level.Width, level.Depth))
                        continue;
                    var roomB = PlanQuery.RoomAt(level, nx, nz);
                    if (roomB < 0 || roomA == roomB)
                        continue;
                    action(new Edge(ix, iz, nx, nz), roomA, roomB);
                }
            }
        }

        private static bool SamePair(int a, int b, int x, int y) =>
            (a == x && b == y) || (a == y && b == x);

        private static string GenPair(InteriorWallView wall) =>
            wall.GenResolved
                ? "(" + wall.GenAx + "," + wall.GenAz + ")-(" + wall.GenBx + "," + wall.GenBz + ")"
                : "(unresolved)";

        private static string F(float value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    }
}
