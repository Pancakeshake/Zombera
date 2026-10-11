#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    /// <summary>
    ///     Divides an open-plan boundary with a spanned arch instead of leaving a bare gap.
    /// </summary>
    /// <remarks>
    ///     Everything here is driven by measured kit geometry (artifacts/probe-archkit.txt):
    ///     <list type="bullet">
    ///       <item><c>Wall</c> / <c>Doorway</c> — CENTRE-pivoted, 3.0 x 3.0.</item>
    ///       <item><c>Arch_Kit_Standard_3m</c> — EDGE-pivoted (x = 0..3), 3.0 x 3.0, one complete arch.</item>
    ///       <item><c>Arch_Kit_Left</c> / <c>Right</c> — EDGE-pivoted, 3.0 x 3.0, exact mirrors.</item>
    ///       <item><c>Arch_Kit_Middle</c> — EDGE-pivoted, 3.0 x 0.5, a plain header authored at y = 0..0.5.</item>
    ///     </list>
    ///     Two consequences follow, and both are silent if missed:
    ///     <list type="number">
    ///       <item>
    ///       The arch kit is edge-pivoted while the wall kit is centre-pivoted, so every piece is
    ///       shifted half a tile back along its run for its origin to land where a wall's left edge
    ///       would be. Without this an arch sits 1.5 m off its own opening.
    ///       </item>
    ///       <item>
    ///       The header is authored at floor level, so it must be lifted to the top of the wall or it
    ///       lies flat on the floor.
    ///       </item>
    ///     </list>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>Authored height of the header slabs (measured: 3.0 x 0.5 x 0.1).</summary>
        private const float ArchHeaderThickness = 0.5f;

        /// <summary>Lift applied to a header, which is authored sitting on y = 0.</summary>
        private static float ArchHeaderLift => WallHeight - ArchHeaderThickness;

        private static bool IsOpenPlanCore(RoomType type) =>
            type == RoomType.LivingRoom || type == RoomType.Kitchen || type == RoomType.Dining;

        /// <summary>
        ///     Whether the boundary between these two rooms should carry an arch.
        /// </summary>
        /// <remarks>
        ///     Bedroom and Bathroom never open up — they keep a solid wall and a door, because an arch
        ///     would leave them permanently open to the rest of the house. Otherwise an arch needs at
        ///     least one open-plan room on a side, and a Hallway opposite an open-plan room counts:
        ///     that is the dining -> kitchen -> hallway case this kit exists for.
        /// </remarks>
        private static bool WantsArch(RoomType a, RoomType b, RoomSettings roomSettings)
        {
            if (a == RoomType.Bedroom || b == RoomType.Bedroom) return false;
            if (a == RoomType.Bathroom || b == RoomType.Bathroom) return false;
            if (a == RoomType.Stairwell || b == RoomType.Stairwell) return false;
            if (a == RoomType.Garage || b == RoomType.Garage) return false;

            var aCore = IsOpenPlanCore(a);
            var bCore = IsOpenPlanCore(b);

            if (aCore && bCore)
                return roomSettings == null ||
                       (roomSettings.CanBeOpenPlan(a) && roomSettings.CanBeOpenPlan(b));

            if (!aCore && !bCore) return false;
            return (aCore ? b : a) == RoomType.Hallway;
        }

        /// <summary>
        ///     True when either cell this segment actually sits between belongs to a room that must stay
        ///     enclosed. Read from the cell-ownership grid, NOT from the segment's RoomA/RoomB indices.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Measured on a generated 5x3: a segment reporting (LivingRoom, Dining) sat between cells
        ///     whose ceilings read LivingRoom and Bedroom. Gating on the indices alone gave that bedroom
        ///     an arch, so it was left with a door leaf and no wall around it.
        ///     </para>
        ///     <para>
        ///     THE COORDINATES ARE SNAPPED, AND THAT IS THE FIX. A segment's position carries the same
        ///     0.05 thickness pull the placed pieces do, so a wall on the seam at z = 4.5 measures 4.45.
        ///     Rounded to the cell grid that is 4.45 / 3 = 1.483 -> cell 1, where the seam is cell 1.5:
        ///     every read landed one row off, which is why this guard was inert and why the same 5x3 came
        ///     back with an arch on LivingRoom|Bedroom. Snapping to the nearest HALF cell recovers 4.5.
        ///     </para>
        /// </remarks>
        private static bool HasPrivateNeighbour(
            PlannedInteriorWallSegment wall,
            int[,] roomAt,
            List<RoomRegion> rooms,
            int width,
            int depth)
        {
            if (roomAt == null || roomAt.GetLength(0) != width || roomAt.GetLength(1) != depth)
                return false;

            var alongX = AxisOf(wall.Segment.Rotation) == WallRunAxis.AlongX;
            var seam = alongX ? wall.Segment.Position.z : wall.Segment.Position.x;
            var along = alongX ? wall.Segment.Position.x : wall.Segment.Position.z;

            var seamCoord = SnapToGridLine(seam);
            var runIndex = SnapToCellCentre(along);

            var lo = Mathf.RoundToInt((seamCoord - CellSize * 0.5f) / CellSize);
            var hi = Mathf.RoundToInt((seamCoord + CellSize * 0.5f) / CellSize);

            return IsPrivateCell(alongX ? (runIndex, lo) : (lo, runIndex), roomAt, rooms) ||
                   IsPrivateCell(alongX ? (runIndex, hi) : (hi, runIndex), roomAt, rooms);
        }

        /// <summary>
        ///     The two rooms a segment ACTUALLY sits between, read from the cell-ownership grid.
        /// </summary>
        /// <remarks>
        ///     Performs the same snap <see cref="HasPrivateNeighbour" /> uses, for the same reason: a segment's
        ///     position carries the 0.05 thickness pull, so a wall on the seam at z = 4.5 measures 4.45.
        ///     Returns (-1,-1) when the grid does not match or either cell is unowned.
        /// </remarks>
        private static (int a, int b) RoomsAcrossSegment(
            PlannedInteriorWallSegment wall, int[,] roomAt, int width, int depth)
        {
            if (roomAt == null || roomAt.GetLength(0) != width || roomAt.GetLength(1) != depth)
                return (-1, -1);

            var alongX = AxisOf(wall.Segment.Rotation) == WallRunAxis.AlongX;
            var seam = alongX ? wall.Segment.Position.z : wall.Segment.Position.x;
            var along = alongX ? wall.Segment.Position.x : wall.Segment.Position.z;

            var seamCoord = SnapToGridLine(seam);
            var runIndex = SnapToCellCentre(along);

            var lo = Mathf.RoundToInt((seamCoord - CellSize * 0.5f) / CellSize);
            var hi = Mathf.RoundToInt((seamCoord + CellSize * 0.5f) / CellSize);

            var cellA = alongX ? (runIndex, lo) : (lo, runIndex);
            var cellB = alongX ? (runIndex, hi) : (hi, runIndex);

            if (cellA.Item1 < 0 || cellA.Item1 >= width || cellA.Item2 < 0 || cellA.Item2 >= depth)
                return (-1, -1);
            if (cellB.Item1 < 0 || cellB.Item1 >= width || cellB.Item2 < 0 || cellB.Item2 >= depth)
                return (-1, -1);

            return (roomAt[cellA.Item1, cellA.Item2], roomAt[cellB.Item1, cellB.Item2]);
        }

        /// <summary>
        ///     Snaps a seam coordinate (which sits ON a cell boundary) to the nearest cell boundary,
        ///     recovering the plan's value from a position carrying a sub-cell thickness pull.
        /// </summary>
        private static float SnapToGridLine(float coordinate)
        {
            var halfCells = Mathf.Round(coordinate / (CellSize * 0.5f));
            return halfCells * CellSize * 0.5f;
        }

        /// <summary>Snaps a run coordinate to the nearest cell index, so a pull cannot shift the row read.</summary>
        private static int SnapToCellCentre(float coordinate) =>
            Mathf.RoundToInt(SnapToGridLine(coordinate) / CellSize);

        private static bool IsPrivateCell((int ix, int iz) cell, int[,] roomAt, List<RoomRegion> rooms)
        {
            if (cell.ix < 0 || cell.ix >= roomAt.GetLength(0)) return false;
            if (cell.iz < 0 || cell.iz >= roomAt.GetLength(1)) return false;

            var ri = roomAt[cell.ix, cell.iz];
            if (ri < 0 || ri >= rooms.Count) return false;

            var type = rooms[ri].RoomType;
            return type == RoomType.Bedroom || type == RoomType.Bathroom;
        }

        /// <summary>
        ///     Removes the walls on every arch boundary and records one span per contiguous run of tiles.
        /// </summary>
        private static void BuildArchSpans(
            GenerationContext context,
            List<PlannedInteriorWallSegment> interiorWalls,
            List<RoomRegion> rooms,
            int[,] roomAt,
            int width,
            int depth,
            RoomSettings roomSettings,
            List<ArchSpan> spans,
            List<PlannedInteriorWallSegment> removedWalls,
            Dictionary<(int a, int b), int> archTilesByPair = null)
        {
            if (interiorWalls == null || rooms == null || interiorWalls.Count == 0)
                return;

            Debug.Log("[ArchEnter] count=" + interiorWalls.Count + " doomedSoon");
            var groups = new Dictionary<(int a, int b), List<int>>();
            for (var i = 0; i < interiorWalls.Count; i++)
            {
                var w = interiorWalls[i];
                if (w.RoomA < 0 || w.RoomA >= rooms.Count) continue;
                if (w.RoomB < 0 || w.RoomB >= rooms.Count) continue;
                if (!WantsArch(rooms[w.RoomA].RoomType, rooms[w.RoomB].RoomType, roomSettings)) continue;

                // Belt and braces: the segment's own pair can disagree with the cells it sits between,
                // and when it did, a bedroom lost its wall and kept only a door.
                if (HasPrivateNeighbour(w, roomAt, rooms, width, depth))
                {
                    HousePlanLedger.NoteArchSkipped(rooms, w);
                    continue;
                }

                var key = w.RoomA < w.RoomB ? (w.RoomA, w.RoomB) : (w.RoomB, w.RoomA);
                if (!groups.TryGetValue(key, out var list))
                {
                    list = new List<int>();
                    groups[key] = list;
                }
                list.Add(i);
            }

            if (groups.Count == 0) return;

            var doomed = new List<int>();
            var spanOrdinal = 0;
            foreach (var kv in groups)
            {
                OrderAlongRun(kv.Value, interiorWalls);
                spanOrdinal = AddContiguousSpans(context, rooms, kv.Value, kv.Key, interiorWalls, spans,
                    spanOrdinal, archTilesByPair, doomed, roomAt, width, depth);
            }

            // Remove by the RECORDED INDEX, never by the loop counter.
            //
            // MEASURED DEFECT: this read `RemoveAt(i)`. The loop runs backwards over `doomed`, so `i` counts
            // 3,2,1,0 while `doomed` holds 0,1,6,7 — two different numbering schemes. The pass therefore
            // RECORDED four walls as removed for arches and DELETED four different ones from the list, and
            // nothing downstream could tell: the removed list restored correctly against its own cell pairs,
            // the survivor count still came out right, and the ledger's per-pair wall counts still balanced.
            // The two walls it ate instead were the Bedroom's whole west side, which is exactly the reported
            // "bedroom does not form an enclosed room". On a 5x6 it silently removed
            // (4.50, 0.00) and (4.50, 3.00) — the only pieces on the LivingRoom|Bedroom boundary — while
            // reporting (0.00,10.50) and (3.00,10.50) as taken. Sorted ascending, so walking backwards keeps
            // every remaining index valid.
            doomed.Sort();
            for (var i = doomed.Count - 1; i >= 0; i--)
            {
                var at = doomed[i];
                removedWalls?.Add(interiorWalls[at]);
                interiorWalls.RemoveAt(at);
            }
        }

        /// <summary>
        ///     Orders a group along the pieces' own local +X, so the first tile is the one a left end
        ///     piece belongs on. Sorting by world X or Z instead is wrong for half the yaw angles.
        /// </summary>
        private static void OrderAlongRun(List<int> idx, List<PlannedInteriorWallSegment> walls)
        {
            var run = walls[idx[0]].Segment.Rotation * Vector3.right;
            var origin = walls[idx[0]].Segment.Position;
            idx.Sort((x, y) => Vector3.Dot(walls[x].Segment.Position - origin, run)
                .CompareTo(Vector3.Dot(walls[y].Segment.Position - origin, run)));
        }

        /// <summary>
        ///     Emits one span per run of tiles that actually touch, and records which walls those spans
        ///     replace. A boundary is normally contiguous, but a single span must never bridge a gap or its
        ///     header would float over empty floor.
        /// </summary>
        /// <remarks>
        ///     A boundary of two or more edges keeps its LAST wall standing: the span is trimmed so the arch
        ///     covers only the tiles it replaces, and the free tile below stays a planned wall that the normal
        ///     interior-wall placer emits. Trimming the span rather than letting it fill all its tiles is what
        ///     keeps the two passes from placing a piece on the same tile.
        /// </remarks>
        private static int AddContiguousSpans(
            GenerationContext context,
            List<RoomRegion> rooms,
            List<int> idx,
            (int a, int b) key,
            List<PlannedInteriorWallSegment> walls,
            List<ArchSpan> spans,
            int ordinal,
            Dictionary<(int a, int b), int> archTilesByPair,
            List<int> dropped,
            int[,] roomAt,
            int width,
            int depth)
        {
            var runs = SegmentsOf(idx, walls);

            foreach (var run in runs)
            {
                ordinal = AppendSpan(context, rooms, run, key, walls, spans, ordinal, archTilesByPair,
                    roomAt, width, depth, out var archDropped);

                // An arch never went up, so the pieces it would have replaced STAY in the list. Nothing is
                // recorded as removed, which is what keeps `RestoreWallsNoSpanCovered` from putting these
                // walls back a second time.
                if (archDropped) continue;

                foreach (var i in run)
                    dropped?.Add(i);
            }

            return ordinal;
        }

        /// <summary>
        ///     Groups a boundary's pieces into runs of tiles that touch. The pieces arrive ordered along the
        ///     run, so a gap larger than one cell starts a new run.
        /// </summary>
        private static List<List<int>> SegmentsOf(List<int> idx, List<PlannedInteriorWallSegment> walls)
        {
            const float tol = 0.01f;

            var runs = new List<List<int>>();
            var current = new List<int> { idx[0] };

            for (var i = 1; i < idx.Count; i++)
            {
                var gap = Vector3.Distance(walls[idx[i]].Segment.Position, walls[idx[i - 1]].Segment.Position);
                if (Mathf.Abs(gap - CellSize) > tol)
                {
                    runs.Add(current);
                    current = new List<int>();
                }

                current.Add(idx[i]);
            }

            runs.Add(current);
            return runs;
        }

        /// <summary>Renders every piece position in a run, in the order the span will consume them.</summary>
        private static string DescribeRun(List<int> run, List<PlannedInteriorWallSegment> walls)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var i in run)
            {
                var p = walls[i].Segment.Position;
                sb.Append('(').Append(p.x.ToString("0.##")).Append(',').Append(p.z.ToString("0.##")).Append(") ");
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>Adds the span for one contiguous run and attributes its tiles to the room pair.</summary>
        private static int AppendSpan(
            GenerationContext context,
            List<RoomRegion> rooms,
            List<int> run,
            (int a, int b) key,
            List<PlannedInteriorWallSegment> walls,
            List<ArchSpan> spans,
            int ordinal,
            Dictionary<(int a, int b), int> archTilesByPair,
            int[,] roomAt,
            int width,
            int depth,
            out bool archDropped)
        {
            var first = walls[run[0]];
            var toward = ThicknessPull(context, first, InteriorWallInset);
            var tiles = run.Count;

            // AN ARCH MUST NOT TAKE A ROOM'S ONLY DOOR.
            //
            // MEASURED DEFECT: this pass built the span and removed the doorway with it, then
            // `DropPiecesUnderArches` found the room sealed and put the DOOR back — so the arch and the door
            // ended up claiming one opening. The probe read it back as room-identity duplicates:
            //     DUPLICATE Dining|Kitchen : frame, DOOR, ARCH
            //     DUPLICATE Dining|Hallway : frame, DOOR, ARCH
            //     DUPLICATE Kitchen|LivingRoom : frame, DOOR, ARCH
            // and the same signature in the user's own report of an "extra door between hall and living room".
            //
            // The restore is not the bug — dropping a room's only opening is. So the decision is made HERE,
            // before the span exists: if the arch would take the opening a room depends on, the arch is what
            // gives way. One opening, one piece.
            if (IsCriticalDoorway(rooms, walls, run))
            {
                archDropped = true;
                return ordinal;
            }

            archDropped = false;

            // THE SPAN'S ROOM PAIR COMES FROM THE CELLS IT SITS BETWEEN, NOT FROM THE GROUPING KEY.
            //
            // The grouping key is what the boundary WALK believed this run belonged to, and it can disagree
            // with where the piece actually landed. MEASURED on a generated 4x3: a span grouped as
            // LivingRoom|Bedroom was recorded at pos=(4.45, 4.50), which is the CORNER where the
            // LivingRoom|Hallway seam also runs — so the arch was attributed to one pair while physically
            // covering another pair's edge. `CoveredCellEdges` then published edges for the WRONG pair and
            // `DropPiecesUnderArches` could not match the doorway standing on the real one, leaving an arch and
            // a door on a single opening. Reading the pair off the grid is the same correction
            // `HasPrivateNeighbour` already makes for the private-room guard.
            var derived = RoomsAcrossSegment(first, roomAt, width, depth);
            var pairA = derived.a >= 0 && derived.b >= 0 ? derived.a : key.a;
            var pairB = derived.a >= 0 && derived.b >= 0 ? derived.b : key.b;
            var ordered = pairA <= pairB ? (a: pairA, b: pairB) : (a: pairB, b: pairA);

            var regrouped = ordered.a != key.a || ordered.b != key.b;

            if (regrouped)
                Debug.Log("[ArchPair] span regrouped key=" + key.a + "->" + key.b
                          + " derived=" + ordered.a + "->" + ordered.b
                          + " pos=(" + first.Segment.Position.x.ToString("0.##") + ","
                          + first.Segment.Position.z.ToString("0.##") + ")");

            spans.Add(new ArchSpan(first.Segment.Position, first.Segment.Rotation, toward,
                tiles, ordered.a, ordered.b, ordinal++, regrouped));
            Debug.Log("[AppendSpan] key=" + key.a + "->" + key.b + " ordered=" + ordered.a + "->" + ordered.b
                      + " tiles=" + tiles + " run0=" + run[0]
                      + " firstPos=(" + first.Segment.Position.x.ToString("0.##") + ","
                      + first.Segment.Position.z.ToString("0.##") + ")"
                      + " runPositions=" + DescribeRun(run, walls));
            HousePlanLedger.NoteSpanBuilt(rooms, ordered.a, ordered.b, tiles, first.Segment.Position);

            // The exact geometry the placer will use, so a piece found off its boundary can be traced to
            // the span that positioned it instead of being reasoned about from the finished prefab.
            var axis = AxisOf(first.Segment.Rotation) == WallRunAxis.AlongZ ? "alongZ" : "alongX";
            HousePlanLedger.NoteSpanGeometry(ordered.a, ordered.b, tiles, axis, first.Segment.Position);

            // Attributed by ROOM PAIR from the span itself. Deriving the tiles from piece positions
            // instead put arch tiles on boundaries no span was ever built for - the pieces carry a
            // sub-cell thickness pull, so a wall on the seam at z = 4.5 measures 4.45 and rounds into
            // the neighbouring row.
            if (archTilesByPair != null)
            {
                archTilesByPair.TryGetValue(ordered, out var already);
                archTilesByPair[ordered] = already + tiles;
            }

            return ordinal;
        }

        /// <summary>
        ///     True when building the arch over <paramref name="run" /> would take a doorway some room
        ///     depends on as its only way in.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This is the decision the arch pass was missing. It used to build the span, delete the doorway
        ///     with it, and leave <c>DropPiecesUnderArches</c> to discover the sealed room and put the door
        ///     back — which is a correct repair applied one step too late, because by then the arch already
        ///     occupied the opening and both pieces shipped.
        ///     </para>
        ///     <para>
        ///     Asked of the walls as they stand NOW, with the run still present, because that is the state
        ///     the room is actually in on the boundary being considered: <c>RoomWouldBeSealed</c> calls an
        ///     edge an opening when a doorway sits on it, so the run's own doors are what it counts. Only a
        ///     room whose remaining openings are all solid walls reports sealed, and only then does the arch
        ///     stand down.
        ///     </para>
        /// </remarks>
        private static bool IsCriticalDoorway(
            List<RoomRegion> rooms,
            List<PlannedInteriorWallSegment> walls,
            List<int> run)
        {
            foreach (var i in run)
            {
                var piece = walls[i];
                if (!piece.IsDoorway) continue;

                var sealedA = RoomWouldBeSealedAfterRun(walls, run, piece.RoomA);
                var sealedB = RoomWouldBeSealedAfterRun(walls, run, piece.RoomB);
                if (!sealedA && !sealedB) continue;

                var room = sealedA ? piece.RoomA : piece.RoomB;
                var name = room >= 0 && room < rooms.Count ? rooms[room].RoomType.ToString() : "?";

                Debug.Log("[ArchDropped] " + piece.RoomA + "->" + piece.RoomB
                          + " pos=(" + piece.Segment.Position.x.ToString("0.##") + ","
                          + piece.Segment.Position.z.ToString("0.##") + ")"
                          + " wouldSeal=" + name + " sealedA=" + sealedA + " sealedB=" + sealedB);

                HousePlanLedger.NoteRuleGaveWay("archKeptOutOfDoorway",
                    "arch dropped so " + name + " kept its door");
                return true;
            }

            return false;
        }

        /// <summary>
        ///     True when <paramref name="room" /> would be left with no opening once the arch pass removes
        ///     every piece in <paramref name="run" />.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     The FIRST version of this check asked <c>RoomWouldBeSealed</c> about the wall list with the run
        ///     STILL IN IT, and that made it a no-op: <c>RoomWouldBeSealed</c> returns false the moment it
        ///     meets any doorway piece, and the run's own door is still sitting there. So it asked the
        ///     pre-removal state a question about the post-removal state, answered "not sealed", and let the
        ///     arch through every time. MEASURED on the first building generated after the change:
        ///         [AppendSpan] key=0->3 tiles=2 run0=3 runPositions=(4.5,0) (4.5,3)
        ///         [SpanDrop] RESTORED door 0->3 pos=(4.5,0) sealedA=True sealedB=True
        ///     — the exact arch-plus-door pair the change was meant to prevent, unchanged.
        ///     </para>
        ///     <para>
        ///     So the question is put to the state the arch will actually CREATE: the same wall list with the
        ///     run taken out. A room is then sealed when its remaining wall pieces are all solid — every door
        ///     it had was inside this run — and nothing borders it at all. Indices are compared against the
        ///     original list, so `run` stays valid while the copy is walked.
        ///     </para>
        /// </remarks>
        private static bool RoomWouldBeSealedAfterRun(
            List<PlannedInteriorWallSegment> walls,
            List<int> run,
            int room)
        {
            var touchesWall = false;

            for (var i = 0; i < walls.Count; i++)
            {
                if (run.Contains(i)) continue;

                var w = walls[i];
                if (w.RoomA != room && w.RoomB != room) continue;

                touchesWall = true;
                if (w.IsDoorway) return false;
            }

            // No piece borders it once the run is gone, so the arch is a wall of its own making.
            return touchesWall;
        }

        /// <summary>What fills one tile of an arch opening.</summary>
        private enum ArchTileKind
        {
            /// <summary>A full-width arch: a pillar at each end of the tile. One tile's opening.</summary>
            Standard,

            /// <summary>A half piece whose pillar is at the tile's FAR end. Used at a span's start.</summary>
            Left,

            /// <summary>A half piece whose pillar is at the tile's NEAR end. Used at a span's end.</summary>
            Right,

            /// <summary>A lintel only — geometry spans the tile but no pillar. Fills a span's middle.</summary>
            Middle,

            /// <summary>An ordinary wall piece, closing a tile.</summary>
            Wall
        }

        /// <summary>
        ///     The kit pieces that fill an opening of a given width, in run order.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     STATED RULE, and the reason this is a table rather than a loop: an opening uses no more arch
        ///     pieces than it has tiles, and any tile the arch does not need is filled with WALL. Half arches
        ///     (<c>Arch_Kit_Left</c> / <c>Arch_Kit_Right</c>) only ever sit at the two ends of a span, because
        ///     each carries a solid corner on ONE side; <c>Arch_Kit_Middle</c> is the header that joins them.
        ///     </para>
        ///     <para>
        ///         1 tile  — one complete arch (<c>Standard_3m</c>)
        ///     </para>
        ///     <para>
        ///         2 tiles — a complete arch plus one wall tile, OR a left arch and a right arch.
        ///     </para>
        ///     <para>
        ///         3 tiles — two walls and one arch; OR left + right with a wall between; OR left + middle +
        ///         right.
        ///     </para>
        ///     <para>
        ///     The default taken here is the LEAST arch for the width — one piece, walls filling the rest —
        ///     because that is the reading that keeps a single wide opening from becoming a colonnade. The
        ///     all-arch variants remain available by changing the entries below.
        ///     </para>
        /// </remarks>
        private static ArchTileKind[] ResolveArchPattern(int tiles)
        {
            // STATED RULE: an arch piece is a wall's worth of opening. One arch opens one tile's width, two
            // arches open two tiles', three open three — and a single arch may stand in for a door.
            //
            // The 2-tile case is BACK TO BACK, and the order matters. MEASURED against two hand-corrected
            // prefabs, which both use the same arrangement: a Right piece on the left tile and a Left piece
            // on the right tile, both unrotated apart from the Right's half-turn. Their pillars then open
            // OUTWARD from the middle — at -1.5, 1.25 and 1.5, 4.25 for a span at the building's edge —
            // giving one six-metre opening. Placing Left first and Right second instead puts the pillars at
            // 2.75 and 5.75, which is the same width but the openings face the wrong way.
            switch (tiles)
            {
                case 1:
                    // A one-tile opening is a COMPLETE arch, not a half piece: a half piece carries its
                    // pillar at one end only, so alone it leaves the other end open to nothing.
                    return new[] { ArchTileKind.Standard };

                case 2:
                    return new[] { ArchTileKind.Right, ArchTileKind.Left };

                case 3:
                    return new[] { ArchTileKind.Right, ArchTileKind.Middle, ArchTileKind.Left };

                default:
                    return ResolveWideArchPattern(tiles);
            }
        }

        /// <summary>
        ///     Four tiles and wider: a Right piece at the near end and a Left at the far end, with Middle
        ///     pieces between, so the whole span is one opening rather than a run of separate doorways.
        /// </summary>
        private static ArchTileKind[] ResolveWideArchPattern(int tiles)
        {
            var pattern = new ArchTileKind[tiles];
            pattern[0] = ArchTileKind.Right;
            pattern[tiles - 1] = ArchTileKind.Left;

            for (var i = 1; i < tiles - 1; i++)
                pattern[i] = ArchTileKind.Middle;

            return pattern;
        }

        private static GameObject ResolveArchPrefab(ArchTileKind kind, PrefabDependencies prefabs)
        {
            switch (kind)
            {
                case ArchTileKind.Standard: return prefabs.ArchStandard ?? prefabs.ArchLeft;
                case ArchTileKind.Left: return prefabs.ArchLeft ?? prefabs.ArchStandard;
                case ArchTileKind.Middle: return prefabs.ArchMiddle ?? prefabs.ArchStandard;
                case ArchTileKind.Right: return prefabs.ArchRight ?? prefabs.ArchStandard;
                default: return null;
            }
        }

        /// <summary>Places one arch assembly per span. A no-op when no arch prefabs are configured.</summary>
        private static void PlaceArchSpans(
            List<ArchSpan> spans,
            PrefabDependencies prefabs,
            Transform parent,
            float wallY,
            Vector3 originOffset)
        {
            if (spans == null || spans.Count == 0 || prefabs == null) return;
            if (prefabs.ArchStandard == null && prefabs.ArchLeft == null) return;

            foreach (var span in spans)
                PlaceArchSpan(span, prefabs, parent, wallY, originOffset);
        }

        private static void PlaceArchSpan(
            ArchSpan span,
            PrefabDependencies prefabs,
            Transform parent,
            float wallY,
            Vector3 originOffset)
        {
            var run = span.Rotation * Vector3.right;

            Debug.Log("[PlaceArch] span a=" + span.RoomA + "->" + span.RoomB + " ord=" + span.Ordinal
                      + " tiles=" + span.Tiles
                      + " spanPos=(" + span.Position.x.ToString("0.##") + "," + span.Position.z.ToString("0.##")
                      + ") run=(" + run.x.ToString("0.##") + "," + run.z.ToString("0.##") + ")");

            // The span's origin is the CENTRE of its first wall, which sits ON the boundary seam between two
            // tiles. Half a tile back from it is the LEFT EDGE of the first tile — where an edge-pivoted arch
            // piece belongs, since those span x[0..3] measured from their own origin.
            //
            // Settled by matching a hand-corrected prefab rather than by re-deriving it: for a span whose
            // first wall sits at 1.5, this puts the pair at -1.5 and +1.5 and their pillars at 1.25 and 4.25,
            // which is exactly what the corrected 5x6 carries. Without the half tile the pillars land at
            // 2.75 and 5.75 — the same opening, shifted one tile east.
            var leftEdge = span.Position - run * (CellSize * 0.5f);

            var pattern = ResolveArchPattern(span.Tiles);

            for (var t = 0; t < span.Tiles; t++)
            {
                var kind = t < pattern.Length ? pattern[t] : ArchTileKind.Middle;
                var prefab = ResolveArchPrefab(kind, prefabs);
                if (prefab == null) continue;

                // THE PIVOT IS NOT THE SAME FOR EVERY PIECE, and placing them all by one rule is what put two
                // arches inside the first tile of a two-tile span and left the second tile empty. MEASURED
                // from the kit meshes:
                //
                //   Arch_Kit_Left / Right / Middle / Standard   x[0..3]      LEFT EDGE
                //   Wall / Doorway / Arch_Kit_Garage_Fill       x[-1.5..1.5] CENTRE
                //
                // A left-edge piece covers [at .. at+3], so it belongs AT the tile's left boundary — the span
                // origin advanced by whole tiles. A centre-pivoted piece covers [at-1.5 .. at+1.5], so it
                // belongs at the tile's centre instead.
                var pivot = PivotOf(kind);
                var at = pivot == PivotKind.LeftEdge
                    ? leftEdge + run * (CellSize * t)
                    : leftEdge + run * (CellSize * t + CellSize * 0.5f);

                // Every arch piece is placed at the span's own rotation, with NO extra half-turn — including
                // the Right piece.
                //
                // MEASURED, and this was the last thing wrong with arch placement. A hand correction to a 6x4
                // changed nothing but yaw: two Right pieces went from 180 back to 0, at identical positions,
                // with no pieces added or removed. The corrected 6x4 and 6x5 both place Right at yaw 0, and
                // their pillars land where they should.
                //
                // The half-turn was added on the reasoning that a right-hand piece must face the other way to
                // close a span from the far end. It does not: the kit's Right piece already carries its pillar
                // at the span's far end, so turning it moves that pillar to the wrong side.
                PlaceArchPiece(prefab, parent, at, span, wallY, originOffset, t,
                    kind == ArchTileKind.Middle, isWall: kind == ArchTileKind.Wall, rotation: span.Rotation);
            }
        }

        /// <summary>Where a kit piece's origin sits relative to the three metres it covers.</summary>
        private enum PivotKind
        {
            /// <summary>Origin at the piece's left edge; it covers <c>[at .. at + CellSize]</c>.</summary>
            LeftEdge,

            /// <summary>Origin at the piece's middle; it covers <c>[at - 1.5 .. at + 1.5]</c>.</summary>
            Centre
        }

        /// <summary>
        ///     The pivot of the piece a tile kind resolves to.
        /// </summary>
        /// <remarks>
        ///     MEASURED, not assumed: <c>Arch_Kit_Left</c>, <c>Right</c>, <c>Middle</c> and
        ///     <c>Standard_3m</c> all span local <c>x[0..3]</c>, while <c>Wall</c> and <c>Doorway</c> span
        ///     <c>x[-1.5..1.5]</c>. Treating them alike shifts every second piece by half a tile.
        /// </remarks>
        private static PivotKind PivotOf(ArchTileKind kind) =>
            kind == ArchTileKind.Wall ? PivotKind.Centre : PivotKind.LeftEdge;

        private static void PlaceArchPiece(
            GameObject prefab,
            Transform parent,
            Vector3 localPos,
            ArchSpan span,
            float wallY,
            Vector3 originOffset,
            int index,
            bool header,
            bool isWall = false,
            Quaternion? rotation = null)
        {
            if (prefab == null) return;

            var go = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (go == null) return;

            go.name = isWall
                ? $"IntWall_ArchFill_{span.RoomA}_{span.RoomB}_{span.Ordinal:D2}_{index:D2}"
                : (header ? "ArchHeader_" : "Arch_") + span.RoomA + "_" + span.RoomB + "_" +
                  span.Ordinal.ToString("D2") + "_" + index.ToString("D2");

            // Same 0.05 pull as the walls, or an arch would sit off the wall line it butts against.
            go.transform.localPosition = new Vector3(
                localPos.x + originOffset.x + span.Toward.x,
                wallY + (header ? ArchHeaderLift : 0f),
                localPos.z + originOffset.z + span.Toward.z);
            go.transform.localRotation = rotation ?? span.Rotation;
        }
    }
}
#endif
