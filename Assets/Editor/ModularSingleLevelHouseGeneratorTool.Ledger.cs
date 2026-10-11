#if UNITY_EDITOR
// ModularSingleLevelHouseGeneratorTool.Ledger.cs
//
// Writes ONE line per boundary of the planned house to a FILE, so the wall/doorway decisions can be read
// rather than scraped out of the console.
//
// WHY A FILE. The console was the previous source for these numbers, and it misled twice: a filtered
// Debug.Log does not survive the pipeline, cannot be diffed against the previous run, and cannot be
// re-read after the fact. A file can, and it is written at the moment the plan is decided, so it
// describes the plan the building is actually made from.
//
// WHY IT RE-DERIVES THE BOUNDARIES instead of listing the ones handed in. DiscoverRoomBoundaries keys its
// result by room PAIR and groups every edge of that pair together, so four touching cells are one entry
// and the per-edge detail - how many of those four became a door, how many survived as wall, whether they
// even touch - is lost by the time the doorway pass sees it. Walking the ownership grid reproduces the
// exact cell pairs the walls are built from, which is the question being asked.
//
// THE VERDICTS ARE THE POINT. They evaluate the stated design rules against the finished plan, so a
// regression is a line in this file rather than a screenshot someone has to notice.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
    /// <summary>
    ///     File-based record of every house plan's boundaries, walls, doorways and design verdicts.
    ///     Private, like the model types it reads: it is a report on the plan, not part of the tool's API.
    /// </summary>
    private static class HousePlanLedger
    {
        private const string LedgerPath = "artifacts/house-plan-ledger.txt";

        /// <summary>The path the CURRENT run flushes to. Set by <see cref="BeginRun" />.</summary>
        private static string RunPath = LedgerPath;

        /// <summary>
        ///     Placeholder left where a floor's notes belong. <see cref="FinishRun" /> replaces it once every
        ///     planning pass has finished.
        /// </summary>
        private const string NotesMarker = "@@NOTES@@";

        private static readonly StringBuilder Sb = new();
        private static readonly Dictionary<(int a, int b), BoundaryRow> Rows = new();
        private static readonly List<(int a, int b)> RowOrder = new();

        /// <summary>
        ///     Cells the primary ground door faces, as flat <c>iz * width + ix</c> indices. Populated by
        ///     <see cref="SaveFrontDoor" /> after door planning; empty when no door was planned.
        /// </summary>
        private static readonly HashSet<(int ix, int iz)> _frontDoorCells = new();

        /// <summary>Cells carrying an interior doorway on the floor currently being recorded.</summary>
        private static HashSet<(int ix, int iz)> _doorCells = new();

        /// <summary>Ground-door segment indices, recorded so the placer and the verdicts agree on the door.</summary>
        private static List<int> _groundDoorIndices;

        /// <summary>
        ///     Decisions the arch gate made for this floor, in its own words. Populated during planning and
        ///     flushed with the floor, because the gate's answer is not recoverable from the placed pieces —
        ///     a boundary it REFUSED leaves no trace anywhere else.
        /// </summary>
        private static readonly List<string> _notes = new();
        private static int _level;

        /// <summary>
        ///     The last recorded floor's ownership grid and rooms. Held so <see cref="FinishRun" /> can
        ///     evaluate the front-door rule, which is not answerable when the floor is recorded because the
        ///     door has not been chosen yet.
        /// </summary>
        private static int[,] _lastRoomAt;
        private static List<RoomRegion> _lastRooms;

        /// <summary>Clears the per-floor decision notes. Called before a floor's walls are planned.</summary>
        internal static void ClearNotes() => _notes.Clear();

        /// <summary>Records that a design rule could not be satisfied on this grid, and was relaxed.</summary>
        internal static void NoteRuleGaveWay(string rule, string detail)
        {
            _notes.Add("ruleGaveWay  rule=" + rule + "  subject=" + detail);
        }

        /// <summary>Records that the arch gate refused a boundary, and which cells it read.</summary>
        internal static void NoteArchSkipped(List<RoomRegion> rooms, PlannedInteriorWallSegment wall)
        {
            _notes.Add("archSkipped  pair=" + RoomTypeName(rooms, wall.RoomA) + "|" + RoomTypeName(rooms, wall.RoomB) +
                       "  reason=privateNeighbour  pos=(" + F(wall.Segment.Position.x) + "," +
                       F(wall.Segment.Position.z) + ")");
        }

        /// <summary>Records that the arch gate accepted a boundary and how many tiles the span covers.</summary>
        internal static void NoteSpanBuilt(List<RoomRegion> rooms, int roomA, int roomB, int tiles, Vector3 at)
        {
            _notes.Add("archBuilt    pair=" + RoomTypeName(rooms, roomA) + "|" + RoomTypeName(rooms, roomB) +
                       "  a=" + roomA + " b=" + roomB +
                       "  tiles=" + tiles + "  at=(" + F(at.x) + "," + F(at.z) + ")");
        }

        /// <summary>
        ///     Cross-checks the plan against the room grid: every cell edge between two different rooms must
        ///     have a planned piece, a doorway, or an arch span on it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE CHECK THAT WAS MISSING, and the reason a missing wall kept surviving to the built prefab.
        ///     The boundary rows report a COUNT per room pair — <c>edges=4 doorways=2 walls=2</c> looks fine —
        ///     so a boundary where one specific edge got nothing while its siblings got pieces reads as
        ///     healthy. MEASURED: a 5x6 whose Bedroom had no piece along an entire side, with every pair row
        ///     reporting a non-zero wall count.
        ///     </para>
        ///     <para>
        ///     Enumerated from the GRID, in the grid's own coordinates, so no prefab-to-grid conversion is
        ///     involved and none of the frame mistakes that produced fabricated defects in the probe tooling can
        ///     happen here. This runs inside the planner, which already knows which cell is which.
        ///     </para>
        /// </remarks>
        internal static void NoteUnplannedEdges(
            List<RoomRegion> rooms,
            int[,] roomAt,
            int width,
            int depth,
            IEnumerable<PlannedInteriorWallSegment> planned,
            IEnumerable<ArchSpan> spans)
        {
            if (roomAt == null || rooms == null) return;

            // Cell pairs that a planned piece sits between. Segments are built in GRID coordinates by the
            // planner, so this uses the same convention the planner used to create them.
            var plannedEdges = new HashSet<string>();
            if (planned != null)
                foreach (var wall in planned)
                    plannedEdges.Add(EdgeKeyOfSegment(wall.Segment));

            var spanEdges = new HashSet<string>();
            if (spans != null)
                foreach (var span in spans)
                    AddSpanEdges(span, spanEdges);

            var unplanned = 0;
            for (var ix = 0; ix < width; ix++)
            for (var iz = 0; iz < depth; iz++)
            {
                var a = roomAt[ix, iz];
                if (a < 0) continue;

                foreach (var (dx, dz) in new[] { (1, 0), (0, 1) })
                {
                    var nx = ix + dx;
                    var nz = iz + dz;
                    if (nx >= width || nz >= depth) continue;

                    var b = roomAt[nx, nz];
                    if (b < 0 || b == a) continue;

                    var key = EdgeKey(ix, iz, nx, nz);
                    if (plannedEdges.Contains(key) || spanEdges.Contains(key)) continue;

                    var nameA = RoomTypeName(rooms, a);
                    var nameB = RoomTypeName(rooms, b);

                    _notes.Add("unplannedEdge  " + nameA + "(" + ix + "," + iz + ")"
                               + " | " + nameB + "(" + nx + "," + nz + ")"
                               + "  " + (dz != 0 ? "alongX" : "alongZ")
                               + (IsPrivate(nameA) || IsPrivate(nameB)
                                   ? "   <== PRIVATE ROOM HAS AN OPEN SIDE"
                                   : string.Empty));
                    unplanned++;
                }
            }

            if (unplanned > 0)
                _notes.Add("unplannedEdgeCount=" + unplanned +
                           " (cell edges between rooms carrying no piece and no span)");
        }

        private static bool IsPrivate(string roomType) =>
            roomType == "Bedroom" || roomType == "Bathroom";

        /// <summary>A cell edge as a stable string, ordered so the two directions key the same.</summary>
        private static string EdgeKey(int ix, int iz, int nx, int nz)
        {
            var a = ix * 1000 + iz;
            var b = nx * 1000 + nz;
            return a < b ? a + "-" + b : b + "-" + a;
        }

        /// <summary>
        ///     The cell edge a planner-built segment separates.
        /// </summary>
        /// <remarks>
        ///     AlongX pieces are placed by <c>TryAddNorthBoundary</c> at
        ///     <c>(ix * CellSize, 0, iz * CellSize + CellSize * 0.5)</c> and alongZ pieces by
        ///     <c>TryAddEastBoundary</c> at <c>(ix * CellSize + CellSize * 0.5, 0, iz * CellSize)</c>, so the
        ///     cell indices come straight back out of those expressions.
        /// </remarks>
        private static string EdgeKeyOfSegment(WallSegment segment)
        {
            var alongX = Mathf.Abs((segment.Rotation * Vector3.right).x) > 0.5f;
            var p = segment.Position;

            if (alongX)
            {
                var ix = Mathf.RoundToInt(p.x / CellSize);
                var iz = Mathf.RoundToInt((p.z - CellSize * 0.5f) / CellSize);
                return EdgeKey(ix, iz, ix, iz + 1);
            }

            {
                var ix = Mathf.RoundToInt((p.x - CellSize * 0.5f) / CellSize);
                var iz = Mathf.RoundToInt(p.z / CellSize);
                return EdgeKey(ix, iz, ix + 1, iz);
            }
        }

        /// <summary>
        ///     The cell edges a planner-built arch span covers.
        /// </summary>
        /// <remarks>
        ///     THE NON-ADVANCING AXIS MUST USE THE SAME EXPRESSION AS <see cref="EdgeKeyOfSegment"/>, and it
        ///     did not: this read <c>(p.x - CellSize * 0.5f)</c> where the wall form reads <c>p.x</c>, so every
        ///     span was keyed one cell off the seam it stands on. MEASURED on a generated 5x6 — the
        ///     <c>Kitchen|Dining</c> span is placed at <c>(9, 7.5)</c> with tiles at x = 7.5 and 10.5 on z = 7.45,
        ///     squarely on the seam between the two rooms' volumes (both <c>x[7.5..13.5]</c>), yet the shifted
        ///     form keyed it to cells 3-4 instead of 4-5. The real seam then looked uncovered and the ledger
        ///     printed <c>unplannedEdge Kitchen(4,2) | Dining(4,3)</c> — an "open side" on a boundary carrying a
        ///     two-tile arch. That phantom repeated on every house, and it is why repairs aimed at those
        ///     reports changed nothing visible.
        ///     </remarks>
        private static void AddSpanEdges(ArchSpan span, HashSet<string> into)
        {
            if (span.Tiles <= 0) return;

            var alongZ = Mathf.Abs((span.Rotation * Vector3.right).z) > 0.5f;
            var p = span.Position;

            for (var t = 0; t < span.Tiles; t++)
            {
                if (alongZ)
                {
                    var ix = Mathf.RoundToInt((p.x - CellSize * 0.5f) / CellSize);
                    var iz = Mathf.RoundToInt(p.z / CellSize) + t;
                    into.Add(EdgeKey(ix, iz, ix + 1, iz));
                }
                else
                {
                    var ix = Mathf.RoundToInt(p.x / CellSize);
                    var iz = Mathf.RoundToInt((p.z - CellSize * 0.5f) / CellSize) + t;
                    into.Add(EdgeKey(ix, iz, ix, iz + 1));
                }
            }
        }

        private static string RoomTypeName(List<RoomRegion> rooms, int index) =>
            index >= 0 && index < rooms.Count ? rooms[index].RoomType.ToString() : "?";

        /// <summary>The room type of one grid index, or '?' when the index is out of range.</summary>
        internal static string RoomTypeOf(List<RoomRegion> rooms, int index) => RoomTypeName(rooms, index);

        /// <summary>
        ///     Appends an already-formatted block of note lines verbatim.
        /// </summary>
        /// <remarks>
        ///     For diagnostics that build their own multi-line layout — the room grid and the per-edge
        ///     accounting — where one line per call would break the alignment the block depends on.
        /// </remarks>
        internal static void NoteRaw(string block)
        {
            if (string.IsNullOrEmpty(block)) return;
            _notes.Add(block);
        }

        /// <summary>
        ///     The exact positions the arch placer will use for a span, computed the same way it computes
        ///     them.
        /// </summary>
        /// <remarks>
        ///     The kit is LEFT-EDGE pivoted — measured: <c>Arch_Kit_Left</c> and <c>Arch_Kit_Standard_3m</c>
        ///     both span x[0.000 .. 3.000] about their origin, while <c>Wall</c> spans x[-1.500 .. 1.500] —
        ///     and the first wall of a span sits on the boundary seam, so the seam IS the span's left edge
        ///     and each tile thereafter advances by one cell. Recorded rather than reasoned about because an
        ///     arch piece found off its boundary has to be traceable to the number that put it there.
        /// </remarks>
        internal static void NoteSpanGeometry(int roomA, int roomB, int tiles, string axis, Vector3 start)
        {
            var step = axis == "alongZ" ? new Vector3(0f, 0f, CellSize) : new Vector3(CellSize, 0f, 0f);
            var leftEdge = start;

            var at = new System.Text.StringBuilder();
            for (var t = 0; t < tiles; t++)
            {
                var p = leftEdge + step * t;
                if (t > 0) at.Append(' ');
                at.Append('(').Append(F(p.x)).Append(',').Append(F(p.z)).Append(')');
            }

            _notes.Add("archGeometry pair=" + roomA + "|" + roomB + "  axis=" + axis
                       + "  first=" + F(start.x) + "," + F(start.z)
                       + "  leftEdge=" + F(leftEdge.x) + "," + F(leftEdge.z)
                       + "  tiles=" + tiles + "  at=" + at);
        }

        /// <summary>
        ///     Records one planned interior wall's segment position, so a piece can be traced to the plan
        ///     entry that produced it.
        /// </summary>
        /// <remarks>
        ///     The ledger otherwise reports a wall only as a COUNT against a room pair, which cannot show
        ///     that a piece was planned on the wrong seam. Printing the position is what makes the seam
        ///     itself checkable rather than inferred from the built prefab.
        /// </remarks>
        internal static void NoteWallSegments(int roomA, int roomB, IEnumerable<PlannedInteriorWallSegment> walls)
        {
            if (walls == null) return;

            foreach (var wall in walls)
            {
                if (wall.RoomA != roomA || wall.RoomB != roomB) continue;

                var alongX = wall.Segment.Rotation * Vector3.right;
                var axis = Mathf.Abs(alongX.x) > Mathf.Abs(alongX.z) ? "alongX" : "alongZ";
                _notes.Add("wallSegment  pair=" + roomA + "|" + roomB
                           + "  " + axis
                           + "  pos=" + F(wall.Segment.Position.x) + "," + F(wall.Segment.Position.z)
                           + (wall.IsDoorway ? "  doorway" : string.Empty));
            }
        }


        /// <summary>Starts a fresh ledger and writes the header.</summary>
        internal static void BeginRun(string buildingName, string category, int width, int depth, int floors)
        {
            Sb.Clear();
            Rows.Clear();
            RowOrder.Clear();
            _frontDoorCells.Clear();
            _doorCells = new HashSet<(int ix, int iz)>();
            _runGrid = width + "x" + depth;
            _level = 0;

            Sb.Append("building=").Append(buildingName)
                .Append("  category=").Append(category)
                .Append("  grid=").Append(width).Append('x').Append(depth)
                .Append("  cells=").Append(width * depth)
                .Append("  floors=").Append(floors)
                .AppendLine();
        }

        /// <summary>
        ///     Names this run's own ledger file, once the building's asset name is known.
        /// </summary>
        /// <remarks>
        ///     The name is resolved at the END of generation — after the room plan, which is what the ledger
        ///     records — so it cannot be a <see cref="BeginRun" /> argument. A fixed filename cannot answer a
        ///     multi-footprint sweep either: a run of five footprints overwrote the file four times and left
        ///     one building readable, which is how a regression check that looked complete turned out to have
        ///     evidence for one building out of five.
        /// </remarks>
        internal static void SetRunName(string buildingName)
        {
            var stem = string.IsNullOrWhiteSpace(buildingName) ? "grid-" + _runGrid : buildingName;

            var safe = new StringBuilder(stem.Length);
            foreach (var c in stem)
                safe.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');

            RunPath = "artifacts/house-plan-" + safe + ".txt";
        }

        private static string _runGrid = "?";

        /// <summary>
        ///     Resolves which cell each ground door opens onto. Called once the door segments are chosen, so
        ///     the verdicts can name the room a front door actually enters.
        /// </summary>
        internal static void SaveFrontDoor(GenerationContext context, int width, int depth)
        {
            _frontDoorCells.Clear();
            if (context?.Plan == null) return;

            foreach (var segmentIndex in context.Plan.GroundDoorIndices)
                foreach (var cell in CellsFacingSegment(segmentIndex, width, depth))
                    _frontDoorCells.Add(cell);

            var idx = new StringBuilder("[IndexTrace] LEDGER width=");
            idx.Append(width).Append(" depth=").Append(depth).Append(" indices=");
            foreach (var s in context.Plan.GroundDoorIndices) idx.Append(s).Append(' ');
            idx.Append(" cells=").Append(DescribeCells());
            Debug.Log(idx.ToString());
        }

        /// <summary>The interior cells a perimeter segment opens onto, as (ix,iz) pairs.</summary>
        /// <remarks>
        ///     <para>
        ///     The step inward is HALF a cell, matching <c>FacingRoomType</c> in the door picker. It used to be
        ///     a full <c>CellSize</c>, which walks onto the NEXT cell along: on a 6x4 whose door genuinely
        ///     stands on cell (2,3) the ledger confidently reported (1,2), and every verdict derived from it —
        ///     <c>req2</c>, and the "this door opens into a bathroom" check that would have caught it — was
        ///     then judging a cell the door is not on. A ledger that disagrees with the geometry it describes
        ///     is worse than no ledger, because it reports PASS.
        ///     </para>
        ///     <para>
        ///     THE CELL IS FOUND BY ROUNDING, NOT BY FLOOR. <c>BuildPerimeterSegments</c> puts each wall's
        ///     MIDPOINT on a cell CENTRE, so along the segment's run axis the stepped point lands exactly on
        ///     <c>3k</c> — and the inward offset only moves the OTHER axis, which is already the one the floor
        ///     divides cleanly. Flooring is therefore decided by float noise at an exact boundary.
        ///     MEASURED on a 3x3 by replaying this rule over the perimeter: <c>seg 03</c> resolved to cell
        ///     (-1,1), OFF THE GRID; <c>seg 04</c> to (0,1) where the segment actually opens onto (1,2) — the
        ///     Bathroom — and <c>seg 05</c>/<c>seg 09</c> were one row/column out in the same way. The picker
        ///     filters segments by this same rule, so it offered the bathroom's own north wall as a legal
        ///     front-door host and the door opened into the bathroom.
        ///     </para>
        ///     <para>
        ///     Rounding is exact here for the same reason: the point is AT a centre, so nearest-centre is the
        ///     centre it is on, with no dependence on which side of a boundary the float lands.
        ///     </para>
        /// </remarks>
        private static IEnumerable<(int ix, int iz)> CellsFacingSegment(int segmentIndex, int width, int depth)
        {
            var perimeter = BuildPerimeterSegments(width, depth, 0f);
            if (segmentIndex < 0 || segmentIndex >= perimeter.Count) yield break;

            // Perimeter walls face INWARD, so forward steps onto the interior cell.
            var inward = perimeter[segmentIndex].Rotation * Vector3.forward;
            var pos = perimeter[segmentIndex].Position;
            var ix = Mathf.RoundToInt((pos.x + inward.x * CellSize * 0.5f) / CellSize);
            var iz = Mathf.RoundToInt((pos.z + inward.z * CellSize * 0.5f) / CellSize);
            if (ix < 0 || ix >= width || iz < 0 || iz >= depth) yield break;

            yield return (ix, iz);
        }

        /// <summary>
        ///     Rewrites the already-recorded floors with the front door now known, and flushes.
        /// </summary>
        /// <remarks>
        ///     The rooms are planned BEFORE the doors — the door picker has to know which cells face a
        ///     blocking room — so when a floor is recorded the front-door cells genuinely are not decided
        ///     yet. The floor line therefore carries a placeholder that this call fills in, rather than the
        ///     file being written twice and the first version left to be read by mistake.
        /// </remarks>
        internal static void FinishRun()
        {
            if (_frontDoorCells.Count == 0) return;

            var verdict = VerifyFrontDoorRoom(_lastRooms, _lastRoomAt);

            // The notes block is assembled NOW, not when the floor was recorded: the interior wall plan, the
            // arch spans and the per-edge accounting all finish after that point.
            var notesBlock = new StringBuilder();
            WriteNotes(notesBlock);

            var text = Sb.ToString()
                .Replace(NotesMarker, notesBlock.ToString().TrimEnd('\n'))
                .Replace("frontDoorCells=none", "frontDoorCells=" + DescribeCells())
                .Replace("req2(frontDoor->hallway|livingroom)=N/A",
                    "req2(frontDoor->hallway|livingroom)=" + verdict);
            File.WriteAllText(RunPath, text);

            // The shared file keeps its old contents only if this run IS the shared one; otherwise write the
            // same text there too, so a single building still lands where a reader expects it.
            if (RunPath != LedgerPath)
                File.WriteAllText(LedgerPath, text);
        }

        /// <summary>
        ///     The cells the ground-floor front door COULD open onto, over every perimeter segment.
        /// </summary>
        /// <remarks>
        ///     This is what the room placer consumes, and it exists because of an ordering constraint that
        ///     cannot be removed: the door picker needs the room grid to avoid opening onto a blocking room,
        ///     so the door is chosen AFTER the rooms are placed. Handing the placer the door instead would
        ///     be circular. Handing it every candidate cell gives the host room a perimeter cell to claim,
        ///     and the picker — which only considers segments facing a host room — then lands the door on it.
        /// </remarks>
        internal static HashSet<(int ix, int iz)> CandidateFrontDoorCells(int width, int depth)
        {
            var cells = new HashSet<(int ix, int iz)>();
            var perimeter = BuildPerimeterSegments(width, depth, 0f);

            for (var i = 0; i < perimeter.Count; i++)
                foreach (var cell in CellsFacingSegment(i, width, depth))
                    cells.Add(cell);

            return cells;
        }

        /// <summary>Records the chosen ground-door segment indices, for the placer and the verdicts.</summary>
        internal static void SaveGroundDoorIndices(IEnumerable<int> indices)
        {
            _groundDoorIndices = indices == null ? null : new List<int>(indices);
        }

        /// <summary>
        ///     Appends one floor's plan and flushes the whole ledger to disk.
        /// </summary>
        /// <remarks>
        ///     Door and arch cells come from the PLANNER (see <c>PlanInteriorWalls</c>), not from the placed
        ///     pieces. Re-deriving them from piece positions was the first version of this ledger and it
        ///     reported <c>walls=0</c> almost everywhere: pieces are pulled 0.05 toward the footprint centre
        ///     and butted against their collinear neighbours, so a doorway placed correctly on the seam at
        ///     z=4.5 measures z=4.45 and rounds into the wrong cell. A ledger that infers is a ledger that
        ///     lies, which is the exact failure this file exists to end.
        /// </remarks>
        internal static void RecordFloorPlan(
            GenerationContext context,
            List<RoomRegion> rooms,
            int[,] roomAt,
            int width,
            int depth,
            HashSet<(int ix, int iz)> doorCells,
            Dictionary<(int a, int b), int> archTilesByPair,
            List<PlannedInteriorWallSegment> survivingWalls,
            List<PlannedInteriorWallSegment> archRemovedWalls,
            List<ArchSpan> archSpans)
        {
            if (context == null || rooms == null || roomAt == null)
                return;

            _doorCells = doorCells ?? new HashSet<(int ix, int iz)>();
            _lastRoomAt = roomAt;
            _lastRooms = rooms;

            AppendFloor(rooms, roomAt, width, depth, archTilesByPair,
                survivingWalls, archRemovedWalls, archSpans);
            File.WriteAllText(LedgerPath, Sb.ToString());
        }

        private static void AppendFloor(
            List<RoomRegion> rooms,
            int[,] roomAt,
            int width,
            int depth,
            Dictionary<(int a, int b), int> archTilesByPair,
            List<PlannedInteriorWallSegment> survivingWalls,
            List<PlannedInteriorWallSegment> archRemovedWalls,
            List<ArchSpan> archSpans)
        {
            var totalArchTiles = 0;
            if (archTilesByPair != null)
                foreach (var kv in archTilesByPair) totalArchTiles += kv.Value;

            Sb.Append("L").Append(_level++)
                .Append(" grid=").Append(width).Append('x').Append(depth)
                .Append(" rooms=").Append(rooms.Count)
                .Append(" doorEdges=").Append(_doorCells.Count)
                .Append(" archTiles=").Append(totalArchTiles)
                .Append(" archSpans=").Append(archSpans?.Count ?? 0)
                .Append(" wallsPlanned=").Append(survivingWalls?.Count ?? 0)
                .Append(" wallsRemovedForArches=").Append(archRemovedWalls?.Count ?? 0)
                .Append(" frontDoorCells=none")
                .AppendLine();

            WriteBoundaryRows(rooms, roomAt, width, depth, archTilesByPair);
            WriteRoomRows(rooms, roomAt, width, depth);
            WriteVerdicts(rooms, roomAt, width, depth);

            // The notes are NOT written here. This method runs while the floor is being recorded, which is
            // before the interior wall plan, the arch decisions and the per-edge accounting have finished
            // adding to them. Writing them now baked a stale block into the buffer, and no later call could
            // rewrite it — which is why the ledger carried the arch notes but never the accounting notes.
            // FinishRun appends the finished set.
            Sb.AppendLine(NotesMarker);
            Sb.AppendLine();
        }

        /// <summary>Every arch-gate decision for this floor, in the order it was made.</summary>
        private static void WriteNotes(StringBuilder into)
        {
            if (_notes.Count == 0) return;
            foreach (var note in _notes)
                into.Append("  ").AppendLine(note);
        }

        /// <summary>
        ///     One row per boundary: the two rooms, how many cell edges actually touch, and how those edges
        ///     were spent. This is the row that answers "the bedroom has a frame and no wall".
        /// </summary>
        private static void WriteBoundaryRows(
            List<RoomRegion> rooms,
            int[,] roomAt,
            int width,
            int depth,
            Dictionary<(int a, int b), int> archTilesByPair)
        {
            Rows.Clear();
            RowOrder.Clear();

            for (var ix = 0; ix < width; ix++)
            for (var iz = 0; iz < depth; iz++)
            {
                var a = roomAt[ix, iz];
                if (a < 0) continue;

                AddBoundaryEdge(roomAt, ix, iz, ix + 1, iz, a, width, depth);
                AddBoundaryEdge(roomAt, ix, iz, ix, iz + 1, a, width, depth);
            }

            RowOrder.Sort((x, y) => x.a != y.a ? x.a.CompareTo(y.a) : x.b.CompareTo(y.b));

            foreach (var key in RowOrder)
            {
                var row = Rows[key];

                // Arch tiles are attributed by ROOM PAIR from the spans, then charged against this row's
                // own edges. A pair's tiles can exceed its edges when a span is longer than the run that
                // touches, so walls is clamped at zero rather than allowed to go negative.
                var archTiles = row.Arches;
                if (archTilesByPair != null && archTilesByPair.TryGetValue(key, out var byPair))
                    archTiles = byPair;

                Sb.Append("  pair=").Append(Name(rooms, key.a))
                    .Append('|').Append(Name(rooms, key.b))
                    .Append("  a=").Append(key.a)
                    .Append(" b=").Append(key.b)
                    .Append("  edges=").Append(row.Edges)
                    .Append("  doorways=").Append(row.Doors)
                    .Append("  archTiles=").Append(archTiles)
                    .Append("  walls=").Append(Mathf.Max(0, row.Edges - row.Doors - archTiles))
                    .Append("  seam=").Append(row.Seam)
                    .AppendLine();
            }
        }

        private static void AddBoundaryEdge(
            int[,] roomAt, int ix, int iz, int nx, int nz, int a, int width, int depth)
        {
            if (nx < 0 || nx >= width || nz < 0 || nz >= depth) return;

            var b = roomAt[nx, nz];
            if (b < 0 || b == a) return;

            var key = a < b ? (a, b) : (b, a);
            if (!Rows.TryGetValue(key, out var row))
                row = new BoundaryRow();

            row.Edges++;
            if (_doorCells.Contains((ix, iz)) || _doorCells.Contains((nx, nz))) row.Doors++;

            // Cell (ix,iz) spans x = ix*CellSize .. (ix+1)*CellSize, so the seam between two cells sits on
            // the shared grid line: alongX pieces on z = (iz+1)*CellSize, alongZ pieces on x = (ix+1)*CellSize.
            row.Seam = nz != iz ? "alongX@z=" + F((iz + 1) * 3) : "alongZ@x=" + F((ix + 1) * 3);

            if (!Rows.ContainsKey(key)) RowOrder.Add(key);
            Rows[key] = row;
        }

        /// <summary>One row per room: cells owned, cells its rectangle claims, doorway and external cells.</summary>
        private static void WriteRoomRows(List<RoomRegion> rooms, int[,] roomAt, int width, int depth)
        {
            for (var ri = 0; ri < rooms.Count; ri++)
                Sb.Append("  room=").Append(rooms[ri].RoomType)
                    .Append("  cells=").Append(CountCells(roomAt, width, depth, ri))
                    .Append("  rect=").Append((rooms[ri].Ix1 - rooms[ri].Ix0) * (rooms[ri].Iz1 - rooms[ri].Iz0))
                    .Append("  externalCells=").Append(ExternalCells(roomAt, width, depth, ri))
                    .Append("  doorwayCells=").Append(DoorwayCells(roomAt, width, depth, ri, _doorCells))
                    .AppendLine();
        }

        /// <summary>
        ///     The stated design rules, evaluated against the finished plan. A FAIL is a fact about the
        ///     building, not about the intent.
        /// </summary>
        private static void WriteVerdicts(List<RoomRegion> rooms, int[,] roomAt, int width, int depth)
        {
            Sb.Append("  VERDICT req1(hallway>=2cells)=").Append(VerifyHallway(rooms, roomAt, width, depth))
                .Append("  req2(frontDoor->hallway|livingroom)=").Append(VerifyFrontDoorRoom(rooms, roomAt))
                .Append("  req3(bedroom/bathroom external)=")
                .Append(VerifyPrivateRoomsExternal(rooms, roomAt, width, depth))
                .AppendLine();
        }

        private static string VerifyHallway(List<RoomRegion> rooms, int[,] roomAt, int width, int depth)
        {
            var any = false;
            foreach (var room in rooms)
            {
                if (room.RoomType != RoomType.Hallway) continue;
                any = true;
                if (CountCells(roomAt, width, depth, rooms.IndexOf(room)) >= 2) return "OK";
            }
            return any ? "FAIL" : "N/A";
        }

        private static string VerifyFrontDoorRoom(List<RoomRegion> rooms, int[,] roomAt)
        {
            if (_frontDoorCells.Count == 0) return "N/A";

            foreach (var cell in _frontDoorCells)
            {
                var ri = RoomIndexAt(roomAt, cell.ix, cell.iz);
                if (ri < 0 || ri >= rooms.Count) return "FAIL";

                var type = rooms[ri].RoomType;
                if (type != RoomType.Hallway && type != RoomType.LivingRoom) return "FAIL";
            }

            return "OK";
        }

        private static string VerifyPrivateRoomsExternal(
            List<RoomRegion> rooms, int[,] roomAt, int width, int depth)
        {
            var any = false;
            for (var ri = 0; ri < rooms.Count; ri++)
            {
                var type = rooms[ri].RoomType;
                if (type != RoomType.Bedroom && type != RoomType.Bathroom) continue;
                any = true;
                if (ExternalCells(roomAt, width, depth, ri) < 1) return "FAIL";
            }
            return any ? "OK" : "N/A";
        }

        private static int DoorwayCells(int[,] roomAt, int width, int depth, int ri,
            HashSet<(int ix, int iz)> doorCells)
        {
            var count = 0;
            for (var ix = 0; ix < width; ix++)
            for (var iz = 0; iz < depth; iz++)
            {
                if (roomAt[ix, iz] != ri) continue;
                if (doorCells != null && doorCells.Contains((ix, iz))) count++;
            }
            return count;
        }

        private static int ExternalCells(int[,] roomAt, int width, int depth, int roomIndex)
        {
            var count = 0;
            for (var ix = 0; ix < width; ix++)
            for (var iz = 0; iz < depth; iz++)
                if (roomAt[ix, iz] == roomIndex && IsExternal(ix, iz, width, depth))
                    count++;
            return count;
        }

        private static int CountCells(int[,] roomAt, int width, int depth, int roomIndex)
        {
            var count = 0;
            for (var ix = 0; ix < width; ix++)
            for (var iz = 0; iz < depth; iz++)
                if (roomAt[ix, iz] == roomIndex)
                    count++;
            return count;
        }

        private static bool IsExternal(int ix, int iz, int width, int depth) =>
            ix == 0 || iz == 0 || ix == width - 1 || iz == depth - 1;

        private static int RoomIndexAt(int[,] roomAt, int ix, int iz)
        {
            if (roomAt == null) return -1;
            if (ix < 0 || ix >= roomAt.GetLength(0) || iz < 0 || iz >= roomAt.GetLength(1)) return -1;
            return roomAt[ix, iz];
        }

        private static string DescribeCells()
        {
            if (_frontDoorCells.Count == 0) return "none";

            var cells = new List<(int ix, int iz)>(_frontDoorCells);
            cells.Sort((a, b) => a.ix != b.ix ? a.ix.CompareTo(b.ix) : a.iz.CompareTo(b.iz));

            var sb = new StringBuilder();
            foreach (var cell in cells)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append('(').Append(cell.ix).Append(',').Append(cell.iz).Append(')');
            }
            return sb.ToString();
        }

        private static string Name(List<RoomRegion> rooms, int index) =>
            index >= 0 && index < rooms.Count ? rooms[index].RoomType.ToString() : "?";

        private static string F(int v) => v.ToString(CultureInfo.InvariantCulture);

        private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private struct BoundaryRow
        {
            public int Edges;
            public int Doors;
            public int Arches;
            public string Seam;
        }
    }
    }
}
#endif
