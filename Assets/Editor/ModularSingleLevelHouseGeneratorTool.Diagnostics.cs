#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Per-cell-edge accounting for one floor: what the room grid says, and what the interior wall plan
    ///     put on each edge.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. Boundary rows in the main ledger report a COUNT per room pair, so a pair with
    ///     four edges and three pieces reads as healthy while one specific edge carries nothing. That is
    ///     exactly the shape of the reported defect — a Bedroom with no wall along one of its sides — and
    ///     counting per pair cannot show it.
    ///     </para>
    ///     <para>
    ///     EVERYTHING HERE IS IN GRID COORDINATES, derived from the plan's own
    ///     <c>WallSegment.Position</c> values. No prefab position is converted, so none of the frame
    ///     mistakes that produced fabricated defects elsewhere can happen here: the planner wrote these
    ///     numbers itself.
    ///     </para>
    ///     <para>
    ///     DIAGNOSTIC ONLY. Nothing is moved, added or removed.
    ///     </para>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Turns the per-edge report on. OFF by default, and that default is the honest setting.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     One line per cell edge between two rooms, naming what carries it — the right shape, and the
        ///     room grid it prints alongside is the most useful thing the ledger outputs.
        ///     </para>
        ///     <para>
        ///     THE VERDICTS ARE NOT TRUSTWORTHY YET. It has been wrong every time it mattered: a phantom hole
        ///     on every private-room edge, a phantom pair of overlapping panels on a second edge, and a
        ///     phantom "doorway under an arch" on a 6x6 — each traced to its own cell-to-edge mapping rather
        ///     than to the plan. A check that cries wolf on a clean building is worse than no check, because
        ///     it sends the next debugging hour into the wrong file. Flip this on only while rebuilding that
        ///     mapping, and never read its holes as facts.
        ///     </para>
        /// </remarks>
        internal static bool EnableEdgeAccounting;

        /// <summary>
        ///     Writes the room grid and, when <see cref="EnableEdgeAccounting" /> is set, one line per cell
        ///     edge between two different rooms naming what carries that edge.
        /// </summary>
        private static void NoteEdgeAccounting(
            List<RoomRegion> rooms,
            int[,] roomAt,
            int width,
            int depth,
            List<PlannedInteriorWallSegment> planned,
            List<ArchSpan> spans)
        {
            if (roomAt == null || rooms == null || rooms.Count == 0) return;

            GridW = width;
            GridD = depth;

            // The origin is stated explicitly because it is the one number a reader cannot re-derive: room
            // bounds and placed pieces are written in two different conventions, and every attempt to infer
            // the offset between them from a prefab produced a confident wrong answer. Stating it here means
            // no reader has to infer it.
            var grid = new StringBuilder();
            grid.Append("roomGrid grid=").Append(width).Append('x').Append(depth)
                .Append("  cellSize=").Append(CellSize.ToString("F1"))
                .Append("  cellCentre(ix,iz)=(").Append(CellSize.ToString("F1")).Append("*ix - ")
                .Append((CellSize * 0.5f).ToString("F1")).Append(", ")
                .Append(CellSize.ToString("F1")).Append("*iz - ")
                .Append((CellSize * 0.5f).ToString("F1")).Append(")")
                .Append("  roomBoundsMin(ix,iz)=same")
                .Append('\n');
            AppendRoomGrid(grid, roomAt, width, depth);
            grid.Append("  legend: ");
            for (var i = 0; i < rooms.Count; i++)
            {
                if (i > 0) grid.Append("  ");
                grid.Append(RoomGlyph(i)).Append('=').Append(HousePlanLedger.RoomTypeOf(rooms, i));
            }

            HousePlanLedger.NoteRaw(grid.ToString());

            if (!EnableEdgeAccounting) return;

            var report = new StringBuilder();
            var betweenRooms = 0;
            var carried = 0;
            var conflicts = 0;
            var overlaps = 0;

            for (var ix = 0; ix < width; ix++)
            for (var iz = 0; iz < depth; iz++)
            {
                if (roomAt[ix, iz] < 0) continue;

                // East edge, between (ix,iz) and (ix+1,iz). TryAddEastBoundary places it at a seam:
                // (ix * CellSize + CellSize * 0.5, 0, iz * CellSize).
                if (ix + 1 < width)
                    ReportEdge(report, ref betweenRooms, ref carried, ref conflicts, ref overlaps,
                        "alongZ", roomAt, rooms, ix, iz, ix + 1, iz, planned, spans);

                // North edge, between (ix,iz) and (ix,iz+1). TryAddNorthBoundary places it at a seam:
                // (ix * CellSize, 0, iz * CellSize + CellSize * 0.5).
                if (iz + 1 < depth)
                    ReportEdge(report, ref betweenRooms, ref carried, ref conflicts, ref overlaps,
                        "alongX", roomAt, rooms, ix, iz, ix, iz + 1, planned, spans);
            }

            // A doorway IS a piece on the edge — you can walk through it, and a private room is allowed to
            // have one — so it counts as carried. Reporting a door-only edge as bare put four false
            // "BARE ON A PRIVATE ROOM" lines into the first useful run of this file.
            report.Append("edgeAccounting  edgesBetweenRooms=").Append(betweenRooms)
                .Append("  carryingAPiece=").Append(carried)
                .Append("  carryingNothing=").Append(betweenRooms - carried)
                .Append("  redundantDoorways=").Append(conflicts)
                .Append("  overlappingPanels=").Append(overlaps)
                .Append("  (a doorway or an arch counts as carrying; only a truly empty edge is nothing)");
            HousePlanLedger.NoteRaw(report.ToString());
        }

        /// <summary>
        ///     Names the planned pieces standing on one cell edge, or reports the edge as bare.
        /// </summary>
        private static void ReportEdge(
            StringBuilder report,
            ref int betweenRooms,
            ref int carried,
            ref int conflicts,
            ref int overlaps,
            string axis,
            int[,] roomAt,
            List<RoomRegion> rooms,
            int ax, int az, int bx, int bz,
            List<PlannedInteriorWallSegment> planned,
            List<ArchSpan> spans)
        {
            var a = roomAt[ax, az];
            var b = roomAt[bx, bz];
            if (a == b) return;

            betweenRooms++;

            var pieces = new StringBuilder();
            var walls = 0;
            var doors = 0;
            var doorNames = new StringBuilder();
            var wallNames = new StringBuilder();

            if (planned != null)
                for (var i = 0; i < planned.Count; i++)
                {
                    if (!SameEdge(planned[i].Segment, ax, az, bx, bz)) continue;
                    if (pieces.Length > 0) pieces.Append(',');
                    pieces.Append(planned[i].IsDoorway ? "door#" : "wall#").Append(i);

                    if (planned[i].IsDoorway)
                    {
                        doors++;
                        if (doorNames.Length > 0) doorNames.Append(',');
                        doorNames.Append('#').Append(i);
                    }
                    else
                    {
                        walls++;
                        if (wallNames.Length > 0) wallNames.Append(',');
                        wallNames.Append('#').Append(i);
                    }
                }

            var arches = ArchTilesOnEdge(spans, ax, az, bx, bz);
            if (arches > 0)
            {
                if (pieces.Length > 0) pieces.Append(',');
                pieces.Append("arch x").Append(arches);
            }

            var nameA = HousePlanLedger.RoomTypeOf(rooms, a);
            var nameB = HousePlanLedger.RoomTypeOf(rooms, b);
            var isPrivate = IsPrivateRoom(nameA) || IsPrivateRoom(nameB);

            var seamX = axis == "alongZ" ? ax * CellSize + CellSize * 0.5f : ax * CellSize;
            var seamZ = axis == "alongX" ? az * CellSize + CellSize * 0.5f : az * CellSize;

            // Anything ON the edge counts as carrying it: a wall panel, a doorway you can walk through, or
            // an arch tile. Only an edge with none of the three is a hole, and only that is worth flagging —
            // and a hole on a Bedroom or Bathroom is worth flagging loudly.
            var hasPiece = walls > 0 || doors > 0 || arches > 0;
            if (hasPiece) carried++;

            report.Append("edge  ").Append(nameA).Append('(').Append(ax).Append(',').Append(az).Append(')')
                .Append('|').Append(nameB).Append('(').Append(bx).Append(',').Append(bz).Append(')')
                .Append("  ").Append(axis)
                .Append("  seam=").Append(seamX.ToString("F1")).Append(',').Append(seamZ.ToString("F1"))
                .Append("  walls=").Append(walls)
                .Append("  doorways=").Append(doors)
                .Append("  pieces=").Append(pieces.Length > 0 ? pieces.ToString() : "none");

            // ONE EDGE, ONE OPENING. A doorway and an arch on the same cell edge is two pieces claiming the
            // same square metre of hole — the door leaf stands inside the arch it is meant to be an
            // alternative to. Reported for every footprint so it cannot survive to a prefab unnoticed again.
            if (arches > 0 && doors > 0)
            {
                report.Append("   <== DOORWAY UNDER AN ARCH, door(s) ").Append(doorNames)
                    .Append(" redundant");
                conflicts++;
            }

            // Two panels covering the same metre is a double-thickness bulge at a joint, not a wall.
            if (walls > 1)
            {
                report.Append("   <== ").Append(walls).Append(" WALL PANELS ON ONE EDGE, ")
                    .Append(wallNames).Append(" overlap");
                overlaps++;
            }

            if (!hasPiece)
                report.Append(isPrivate ? "   <== HOLE ON A PRIVATE ROOM" : "   <== bare");
            else if (walls == 0 && doors == 0)
                report.Append("   (arch only)");
            else if (walls == 0)
                report.Append("   (door only)");

            report.Append('\n');
        }

        /// <summary>
        ///     True when a planner-built piece separates exactly these two cells.
        /// </summary>
        /// <remarks>
        ///     DELEGATES to <c>TryWallCellPair</c> rather than re-deriving the cells, and that delegation is
        ///     the point rather than tidiness. This used to carry its own copy of the derivation, and the two
        ///     copies detected the run axis with OPPOSITE conventions — this one tested the segment's
        ///     <c>right</c> vector, the planner tests its <c>forward</c> one, which for a wall at yaw -90
        ///     disagree. The result was two checks in one codebase giving different answers for the same
        ///     piece: this file reported a door standing under an arch on cell edge (1,3)-(2,3) while the
        ///     pass that drops such doors was looking at the same piece as edge (1,4)-(2,4) and correctly
        ///     keeping it. One derivation, used by both, is the only way these two can be compared.
        /// </remarks>
        private static bool SameEdge(WallSegment segment, int ax, int az, int bx, int bz)
        {
            if (!TryWallCellPair(GridW, GridD, segment, out var a, out var b))
                return false;

            return a == (ax, az) && b == (bx, bz) || a == (bx, bz) && b == (ax, az);
        }

        /// <summary>Grid size of the floor being reported. Set by <c>NoteEdgeAccounting</c>.</summary>
        private static int GridW;
        private static int GridD;

        /// <summary>The number of arch tiles a span puts on one cell edge.</summary>
        /// <remarks>
        ///     Mirrors <c>PlaceArchSpan</c> exactly, including the half-tile shift: a span's origin is the
        ///     CENTRE of its first wall, which sits on the boundary seam, so the run it covers starts half a
        ///     tile back from that origin. Omitting the shift here reported a covered edge as bare — the
        ///     first run of this diagnostic put a phantom hole on Hallway(1,4)|Kitchen(1,5).
        /// </remarks>
        private static int ArchTilesOnEdge(List<ArchSpan> spans, int ax, int az, int bx, int bz)
        {
            if (spans == null) return 0;

            var count = 0;
            foreach (var span in spans)
            {
                if (span.Tiles <= 0) continue;

                var alongZ = Mathf.Abs((span.Rotation * Vector3.right).z) > 0.5f;

                // span.Position is the first wall's centre; its leading edge is half a tile earlier.
                var originX = span.Position.x - (alongZ ? CellSize * 0.5f : 0f);
                var originZ = span.Position.z - (alongZ ? 0f : CellSize * 0.5f);

                for (var t = 0; t < span.Tiles; t++)
                {
                    int sx, sz, ex, ez;
                    if (alongZ)
                    {
                        var ix = Mathf.RoundToInt(originX / CellSize);
                        var iz = Mathf.RoundToInt(originZ / CellSize) + t;
                        sx = ix; sz = iz; ex = ix + 1; ez = iz;
                    }
                    else
                    {
                        var ix = Mathf.RoundToInt(originX / CellSize) + t;
                        var iz = Mathf.RoundToInt(originZ / CellSize);
                        sx = ix; sz = iz; ex = ix; ez = iz + 1;
                    }

                    if (sx == ax && sz == az && ex == bx && ez == bz
                        || sx == bx && sz == bz && ex == ax && ez == az)
                    {
                        count++;
                        break;
                    }
                }
            }

            return count;
        }

        /// <summary>Renders the room-ownership grid, one character per cell.</summary>
        private static void AppendRoomGrid(StringBuilder sb, int[,] roomAt, int width, int depth)
        {
            sb.Append("        ");
            for (var ix = 0; ix < width; ix++) sb.Append("ix").Append(ix).Append(ix == width - 1 ? '\n' : ' ');

            for (var iz = depth - 1; iz >= 0; iz--)
            {
                sb.Append("  iz=").Append(iz).Append("  ");
                for (var ix = 0; ix < width; ix++)
                {
                    var r = roomAt[ix, iz];
                    sb.Append(r < 0 ? '.' : RoomGlyph(r));
                    if (ix != width - 1) sb.Append("  ");
                }
                sb.Append('\n');
            }
        }

        /// <summary>One character for a room index: 0-9 then a-z.</summary>
        private static char RoomGlyph(int index) =>
            index < 10 ? (char)('0' + index) : (char)('a' + (index - 10) % 26);

        private static bool IsPrivateRoom(string roomType) =>
            roomType == "Bedroom" || roomType == "Bathroom";
    }
}
#endif
