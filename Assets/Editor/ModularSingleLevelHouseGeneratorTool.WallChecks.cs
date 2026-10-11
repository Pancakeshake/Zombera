#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Checks interior walls against the room ownership grid and logs what does not add up.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Three defects were reported from looking at generated buildings and every one of them is
    ///     checkable from data the generator already has: a wall standing where a room should be whole,
    ///     a wall running into the perimeter instead of stopping at a room, and a wall whose room pair
    ///     does not match the seam it was placed on. Finding them by hand took many rounds and produced
    ///     several confident wrong answers, so they are checked here on every generation instead.
    ///     </para>
    ///     <para>
    ///     DIAGNOSTIC ONLY. This pass never moves, adds or removes geometry — it reports. A wall that
    ///     fails a check is still built, so a run that logs violations produces exactly the building it
    ///     would have produced without this file.
    ///     </para>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Reports interior walls that sit on the perimeter, walls whose room pair disagrees with the
        ///     grid, and walls that separate one room from itself.
        /// </summary>
        private static void ValidateInteriorWalls(GenerationPlan plan)
        {
            for (var i = 0; i < plan.FloorRoomPlans.Count; i++)
                ValidateFloorInteriorWalls(plan.FloorRoomPlans[i]);
        }

        private static void ValidateFloorInteriorWalls(FloorRoomPlan floorPlan)
        {
            var roomAt = floorPlan.RoomAt;
            var walls = floorPlan.InteriorWalls;
            if (roomAt == null || walls == null || walls.Count == 0)
                return;

            var gridW = roomAt.GetLength(0);
            var gridD = roomAt.GetLength(1);
            var report = new StringBuilder();
            var perimeter = 0;
            var mismatched = 0;
            var oneRoom = 0;

            for (var i = 0; i < walls.Count; i++)
            {
                var planned = walls[i];
                var segment = planned.Segment;
                var alongZ = AxisOf(segment.Rotation) == WallRunAxis.AlongZ;

                var seam = Mathf.RoundToInt((alongZ ? segment.Position.x : segment.Position.z) / CellSize);

                // FLOOR, not round: a wall's span is one cell centred on (n + 0.5) * CellSize, so cell
                // n's centre is at 1.5 when CellSize is 3 — and RoundToInt(1.5 / 3) is 2, one row past
                // the wall. Rounding here put every check one cell out of step.
                var spanCentre = alongZ ? segment.Position.z : segment.Position.x;
                var cell = Mathf.FloorToInt(spanCentre / CellSize);

                // A wall sits ON a seam, so the two cells it separates are the ones either side of it.
                var cellA = alongZ ? new Vector2Int(seam - 1, cell) : new Vector2Int(cell, seam - 1);
                var cellB = alongZ ? new Vector2Int(seam, cell) : new Vector2Int(cell, seam);

                var inA = CellInsideGrid(cellA, gridW, gridD);
                var inB = CellInsideGrid(cellB, gridW, gridD);

                // Outside the footprint: the pair is a room and open ground. Interior walls belong
                // between two rooms, so this is the perimeter case.
                if (!inA || !inB)
                {
                    perimeter++;
                    report.Append("  [perimeter] ").Append(Name(planned, i))
                        .Append(" seam=").Append(seam).Append(" cell=").Append(cell)
                        .Append(" cellA=(").Append(cellA.x).Append(',').Append(cellA.y).Append(") inA=").Append(inA)
                        .Append(" cellB=(").Append(cellB.x).Append(',').Append(cellB.y).Append(") inB=").Append(inB)
                        .Append(" grid=").Append(gridW).Append('x').Append(gridD)
                        .Append(" axis=").Append(alongZ ? "AlongZ" : "AlongX")
                        .Append('\n');
                    continue;
                }

                var roomA = roomAt[cellA.x, cellA.y];
                var roomB = roomAt[cellB.x, cellB.y];

                if (roomA < 0 || roomB < 0)
                    continue;

                if (roomA == roomB)
                {
                    oneRoom++;
                    report.Append("  [one room] ").Append(Name(planned, i))
                        .Append(" separates room ").Append(roomA).Append(" from itself at ")
                        .Append(alongZ ? "x=" : "z=").Append((seam * CellSize).ToString("F1"))
                        .Append('\n');
                    continue;
                }

                // The declared pair must be exactly the pair the grid reports, in either order.
                var declared = planned.RoomA == roomA && planned.RoomB == roomB
                               || planned.RoomA == roomB && planned.RoomB == roomA;
                if (declared) continue;

                mismatched++;
                report.Append("  [pair] ").Append(Name(planned, i))
                    .Append(" is declared ").Append(planned.RoomA).Append('-').Append(planned.RoomB)
                    .Append(" but the grid has ").Append(roomA).Append('-').Append(roomB)
                    .Append(" at ").Append(alongZ ? "x=" : "z=").Append((seam * CellSize).ToString("F1"))
                    .Append('\n');
            }

            if (perimeter == 0 && mismatched == 0 && oneRoom == 0)
                return;

            Debug.LogWarning(
                $"[ModularSingleLevelHouseGeneratorTool] Interior wall check, level {floorPlan.Level}: " +
                $"{perimeter} on the perimeter, {mismatched} with a room pair the grid disagrees with, " +
                $"{oneRoom} separating one room from itself. Geometry is unchanged — this is a report.\n" +
                report);
        }

        private static bool CellInsideGrid(Vector2Int cell, int gridW, int gridD) =>
            cell.x >= 0 && cell.y >= 0 && cell.x < gridW && cell.y < gridD;

        private static string Name(PlannedInteriorWallSegment planned, int index) =>
            $"IntWall_{planned.RoomA}_{planned.RoomB}_{index:D2}" + (planned.IsDoorway ? " (doorway)" : string.Empty);
    }
}
#endif
