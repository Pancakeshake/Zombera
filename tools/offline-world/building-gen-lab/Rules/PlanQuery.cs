using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Shared, read-only queries over a <see cref="PlanView" />. Geometry truth only.</summary>
    public static class PlanQuery
    {
        public static bool HasInterior(LevelView level) =>
            level != null && level.RoomAt != null && level.Rooms.Count > 0;

        public static LevelView Level(PlanView plan, int level)
        {
            foreach (var candidate in plan.Levels)
                if (candidate.Level == level)
                    return candidate;
            return null;
        }

        public static bool GridMatches(LevelView level, out int width, out int depth)
        {
            width = level?.Width ?? 0;
            depth = level?.Depth ?? 0;
            return level?.RoomAt != null
                   && level.RoomAt.GetLength(0) == width
                   && level.RoomAt.GetLength(1) == depth;
        }

        public static int RoomAt(LevelView level, int ix, int iz)
        {
            if (level?.RoomAt == null)
                return -1;
            if (ix < 0 || iz < 0 || ix >= level.RoomAt.GetLength(0) || iz >= level.RoomAt.GetLength(1))
                return -1;
            return level.RoomAt[ix, iz];
        }

        public static List<(int ix, int iz)> OwnedCells(LevelView level, int roomIndex)
        {
            var cells = new List<(int ix, int iz)>();
            if (level?.RoomAt == null)
                return cells;
            for (var ix = 0; ix < level.RoomAt.GetLength(0); ix++)
            for (var iz = 0; iz < level.RoomAt.GetLength(1); iz++)
                if (level.RoomAt[ix, iz] == roomIndex)
                    cells.Add((ix, iz));
            return cells;
        }

        public static List<int> RoomsOfType(LevelView level, string type)
        {
            var found = new List<int>();
            for (var i = 0; i < level.Rooms.Count; i++)
                if (string.Equals(level.Rooms[i].Type, type, StringComparison.Ordinal))
                    found.Add(i);
            return found;
        }

        public static string RoomType(LevelView level, int roomIndex)
        {
            if (roomIndex < 0 || roomIndex >= level.Rooms.Count)
                return "(none)";
            return level.Rooms[roomIndex].Type;
        }

        public static Dictionary<Edge, List<InteriorWallView>> PieceEdgeMap(LevelView level)
        {
            var map = new Dictionary<Edge, List<InteriorWallView>>();
            foreach (var wall in level.InteriorWalls)
            {
                if (!PlanGeometry.TryEdge(wall, level.Width, level.Depth, out var edge))
                    continue;
                if (!map.TryGetValue(edge, out var list))
                    map[edge] = list = new List<InteriorWallView>();
                list.Add(wall);
            }

            return map;
        }

        public static HashSet<Edge> ArchEdgeSet(LevelView level)
        {
            var set = new HashSet<Edge>();
            foreach (var arch in level.Arches)
                foreach (var edge in PlanGeometry.ArchEdges(arch))
                    set.Add(edge);
            return set;
        }

        /// <summary>The opening edges of this level: lower entrance edges and upper landing edges.</summary>
        public static HashSet<Edge> StairOpenings(PlanView plan, int level)
        {
            var set = new HashSet<Edge>();
            foreach (var stair in plan.Stairs)
            {
                if (stair.LowerLevel == level)
                    set.Add(PlanGeometry.StairEntranceEdge(stair));
                if (stair.LowerLevel + 1 == level)
                    set.Add(PlanGeometry.StairLandingEdge(stair));
            }

            return set;
        }

        /// <summary>The stair cells that physically exist on this level (lower and upper side).</summary>
        public static HashSet<(int ix, int iz)> StairCells(PlanView plan, int level)
        {
            var set = new HashSet<(int ix, int iz)>();
            foreach (var stair in plan.Stairs)
                if (stair.LowerLevel == level || stair.LowerLevel + 1 == level)
                    set.Add((stair.Ix, stair.Iz));
            return set;
        }

        /// <summary>
        ///     Whether a person can walk between two in-grid cells of one level. A doorway, an arch, a stair
        ///     opening, a bare gap and an edge touching an unowned cell are all passable; only a planned
        ///     interior wall that is neither a doorway nor covered by an arch blocks the edge.
        /// </summary>
        public static bool IsPassable(PlanView plan, LevelView level, Edge edge,
            Dictionary<Edge, List<InteriorWallView>> pieces = null, HashSet<Edge> arches = null,
            HashSet<Edge> openings = null)
        {
            if (!PlanGeometry.InGrid(edge.Ax, edge.Az, level.Width, level.Depth) ||
                !PlanGeometry.InGrid(edge.Bx, edge.Bz, level.Width, level.Depth))
                return false;

            openings ??= StairOpenings(plan, level.Level);
            if (openings.Contains(edge))
                return true;

            arches ??= ArchEdgeSet(level);
            if (arches.Contains(edge))
                return true;

            pieces ??= PieceEdgeMap(level);
            if (!pieces.TryGetValue(edge, out var list))
                return true;
            foreach (var piece in list)
                if (!piece.IsDoorway)
                    return false;
            return true;
        }

        /// <summary>Whether two rooms touch along at least one cell edge (doorway or not).</summary>
        public static bool RoomsShareEdge(LevelView level, int roomA, int roomB, out Edge first)
        {
            first = default;
            var width = level.RoomAt.GetLength(0);
            var depth = level.RoomAt.GetLength(1);
            for (var ix = 0; ix < width; ix++)
            for (var iz = 0; iz < depth; iz++)
            {
                if (level.RoomAt[ix, iz] != roomA)
                    continue;
                foreach (var (nx, nz) in Neighbours(ix, iz))
                {
                    if (RoomAt(level, nx, nz) != roomB)
                        continue;
                    first = new Edge(ix, iz, nx, nz);
                    return true;
                }
            }

            return false;
        }

        public static IEnumerable<(int ix, int iz)> Neighbours(int ix, int iz)
        {
            yield return (ix + 1, iz);
            yield return (ix - 1, iz);
            yield return (ix, iz + 1);
            yield return (ix, iz - 1);
        }

        public static string RoomList(LevelView level)
        {
            var parts = new List<string>(level.Rooms.Count);
            for (var i = 0; i < level.Rooms.Count; i++)
                parts.Add(i + ":" + level.Rooms[i].Type);
            return string.Join(",", parts);
        }
    }
}
