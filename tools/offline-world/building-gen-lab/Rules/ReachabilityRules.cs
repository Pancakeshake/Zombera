using System;
using System.Collections.Generic;
using System.Text;

namespace Zombera.BuildingGenLab
{
    /// <summary>Front door and room-reachability rules. Stairs join levels only through the stair cell.</summary>
    public static class ReachabilityRules
    {
        public static IEnumerable<IPlanRule> All()
        {
            yield return new Rule("front_door_exists",
                "The requested ground door count is present, exactly those level-0 segments are doors, and the primary door is one of them.",
                CheckFrontDoor);
            yield return new Rule("room_reachable_from_front_door",
                "Every room with cells is physically reachable from the front door (ground) or a stair landing (upper) by walking through edges a solid wall does not block.",
                CheckReachable);
            yield return new Rule("room_has_opening",
                "Every room with cells has a walkable edge to another room, or is the only room, or contains the primary door or a stair.",
                CheckHasOpening);
        }

        private static void CheckFrontDoor(PlanView plan, List<Violation> into)
        {
            if (plan.GroundDoorCountRequested <= 0)
                return;

            var level = PlanQuery.Level(plan, 0);
            if (level == null)
            {
                Report.Add(plan, into, "front_door_exists", 0,
                    "requested " + plan.GroundDoorCountRequested + " ground door(s) but there is no level 0");
                return;
            }

            if (plan.GroundDoorIndices.Count != plan.GroundDoorCountRequested)
                Report.Add(plan, into, "front_door_exists", 0,
                    "requested " + plan.GroundDoorCountRequested + " ground door(s), indices=" +
                    Join(plan.GroundDoorIndices));

            var actual = new List<int>();
            foreach (var segment in level.Perimeter)
                if (segment.IsDoor)
                    actual.Add(segment.SegmentIndex);
            actual.Sort();

            var declared = new List<int>(plan.GroundDoorIndices);
            declared.Sort();
            if (!SameSequence(declared, actual))
                Report.Add(plan, into, "front_door_exists", 0,
                    "declared ground door indices=" + Join(declared) + " but level-0 door segments=" +
                    Join(actual));

            if (!plan.GroundDoorIndices.Contains(plan.PrimaryDoorSegmentIndex))
                Report.Add(plan, into, "front_door_exists", 0,
                    "primary door segment " + plan.PrimaryDoorSegmentIndex + " is not in " +
                    Join(plan.GroundDoorIndices));
        }

        private static void CheckReachable(PlanView plan, List<Violation> into)
        {
            var ground = PlanQuery.Level(plan, 0);
            if (ground == null)
                return;

            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;

                var seeds = SeedsFor(plan, level, ground);
                if (seeds == null)
                    continue;

                var reached = Flood(plan, level, seeds);
                var reachedRooms = new HashSet<int>();
                foreach (var (ix, iz) in reached)
                {
                    var room = PlanQuery.RoomAt(level, ix, iz);
                    if (room >= 0)
                        reachedRooms.Add(room);
                }

                var missed = new List<int>();
                for (var i = 0; i < level.Rooms.Count; i++)
                {
                    if (reachedRooms.Contains(i))
                        continue;
                    if (PlanQuery.OwnedCells(level, i).Count == 0)
                        continue;
                    missed.Add(i);
                }

                if (missed.Count == 0)
                    continue;

                var detail = new StringBuilder("unreached rooms:");
                foreach (var i in missed)
                    detail.Append(' ').Append(i).Append(':').Append(level.Rooms[i].Type);
                Report.Add(plan, into, "room_reachable_from_front_door", level.Level, detail.ToString());
            }
        }

        /// <summary>Null means "skip this level" (ground level with no door, or an upper level with no stair).</summary>
        private static List<(int ix, int iz)> SeedsFor(PlanView plan, LevelView level, LevelView ground)
        {
            var seeds = new List<(int ix, int iz)>();
            if (level.Level == 0)
            {
                if (plan.GroundDoorCountRequested <= 0 || plan.GroundDoorIndices.Count == 0 ||
                    plan.PrimaryDoorSegmentIndex < 0)
                    return null;
                if (!plan.GroundDoorIndices.Contains(plan.PrimaryDoorSegmentIndex))
                    return null;
                var segment = plan.PrimaryDoorSegmentIndex;
                if (segment >= 2 * level.Width + 2 * level.Depth)
                    return null;
                seeds.Add(PlanGeometry.SegmentCell(segment, level.Width, level.Depth));
                return seeds;
            }

            foreach (var stair in plan.Stairs)
            {
                if (stair.LowerLevel + 1 == level.Level || stair.LowerLevel == level.Level)
                    seeds.Add((stair.Ix, stair.Iz));
            }

            // An upper level with no stair at all still has to be judged: nothing reaches it.
            return seeds;
        }

        private static HashSet<(int ix, int iz)> Flood(PlanView plan, LevelView level,
            List<(int ix, int iz)> seeds)
        {
            var pieces = PlanQuery.PieceEdgeMap(level);
            var arches = PlanQuery.ArchEdgeSet(level);
            var openings = PlanQuery.StairOpenings(plan, level.Level);
            var reached = new HashSet<(int ix, int iz)>();
            var queue = new Queue<(int ix, int iz)>();

            foreach (var seed in seeds)
            {
                if (!PlanGeometry.InGrid(seed.ix, seed.iz, level.Width, level.Depth))
                    continue;
                if (reached.Add(seed))
                    queue.Enqueue(seed);
            }

            while (queue.Count > 0)
            {
                var (ix, iz) = queue.Dequeue();
                foreach (var (nx, nz) in PlanQuery.Neighbours(ix, iz))
                {
                    if (!PlanGeometry.InGrid(nx, nz, level.Width, level.Depth))
                        continue;
                    var next = (nx, nz);
                    if (reached.Contains(next))
                        continue;
                    var edge = new Edge(ix, iz, nx, nz);
                    if (!PlanQuery.IsPassable(plan, level, edge, pieces, arches, openings))
                        continue;
                    reached.Add(next);
                    queue.Enqueue(next);
                }
            }

            return reached;
        }

        private static void CheckHasOpening(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;

                var roomsWithCells = 0;
                for (var i = 0; i < level.Rooms.Count; i++)
                    if (PlanQuery.OwnedCells(level, i).Count > 0)
                        roomsWithCells++;
                if (roomsWithCells <= 1)
                    continue;

                var primary = PrimaryDoorCell(plan, level);
                var stairCells = PlanQuery.StairCells(plan, level.Level);
                var pieces = PlanQuery.PieceEdgeMap(level);
                var arches = PlanQuery.ArchEdgeSet(level);
                var openings = PlanQuery.StairOpenings(plan, level.Level);

                for (var i = 0; i < level.Rooms.Count; i++)
                {
                    var owned = PlanQuery.OwnedCells(level, i);
                    if (owned.Count == 0)
                        continue;
                    if (primary.HasValue && owned.Contains(primary.Value))
                        continue;
                    if (ContainsAny(owned, stairCells))
                        continue;
                    if (HasOpening(plan, level, i, owned, pieces, arches, openings))
                        continue;

                    Report.Add(plan, into, "room_has_opening", level.Level,
                        "room " + i + " (" + level.Rooms[i].Type + ") has no passable edge to another room",
                        owned);
                }
            }
        }

        private static bool HasOpening(PlanView plan, LevelView level, int roomIndex,
            List<(int ix, int iz)> owned, Dictionary<Edge, List<InteriorWallView>> pieces,
            HashSet<Edge> arches, HashSet<Edge> openings)
        {
            foreach (var (ix, iz) in owned)
            foreach (var (nx, nz) in PlanQuery.Neighbours(ix, iz))
            {
                if (!PlanGeometry.InGrid(nx, nz, level.Width, level.Depth))
                    continue;
                if (PlanQuery.RoomAt(level, nx, nz) == roomIndex)
                    continue;
                var edge = new Edge(ix, iz, nx, nz);
                if (PlanQuery.IsPassable(plan, level, edge, pieces, arches, openings))
                    return true;
            }

            return false;
        }

        private static (int ix, int iz)? PrimaryDoorCell(PlanView plan, LevelView level)
        {
            if (level.Level != 0 || plan.GroundDoorCountRequested <= 0 || plan.PrimaryDoorSegmentIndex < 0)
                return null;
            if (plan.PrimaryDoorSegmentIndex >= 2 * level.Width + 2 * level.Depth)
                return null;
            return PlanGeometry.SegmentCell(plan.PrimaryDoorSegmentIndex, level.Width, level.Depth);
        }

        private static bool ContainsAny(List<(int ix, int iz)> cells, HashSet<(int ix, int iz)> set)
        {
            foreach (var cell in cells)
                if (set.Contains(cell))
                    return true;
            return false;
        }

        private static bool SameSequence(List<int> a, List<int> b)
        {
            if (a.Count != b.Count)
                return false;
            for (var i = 0; i < a.Count; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        private static string Join(List<int> values) =>
            values.Count == 0 ? "(none)" : string.Join(",", values);
    }
}
