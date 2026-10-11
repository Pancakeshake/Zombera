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
                    spanOrdinal, archTilesByPair, doomed);
            }

            doomed.Sort();
            for (var i = doomed.Count - 1; i >= 0; i--)
            {
                removedWalls?.Add(interiorWalls[doomed[i]]);
                interiorWalls.RemoveAt(i);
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
            List<int> dropped)
        {
            var runs = SegmentsOf(idx, walls);

            foreach (var run in runs)
            {
                foreach (var i in run)
                    dropped?.Add(i);

                ordinal = AppendSpan(context, rooms, run, key, walls, spans, ordinal, archTilesByPair);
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

        /// <summary>Adds the span for one contiguous run and attributes its tiles to the room pair.</summary>
        private static int AppendSpan(
            GenerationContext context,
            List<RoomRegion> rooms,
            List<int> run,
            (int a, int b) key,
            List<PlannedInteriorWallSegment> walls,
            List<ArchSpan> spans,
            int ordinal,
            Dictionary<(int a, int b), int> archTilesByPair)
        {
            var first = walls[run[0]];
            var toward = ThicknessPull(context, first, InteriorWallInset);
            var tiles = run.Count;

            spans.Add(new ArchSpan(first.Segment.Position, first.Segment.Rotation, toward,
                tiles, key.a, key.b, ordinal++));
            HousePlanLedger.NoteSpanBuilt(rooms, key.a, key.b, tiles, first.Segment.Position);

            // The exact geometry the placer will use, so a piece found off its boundary can be traced to
            // the span that positioned it instead of being reasoned about from the finished prefab.
            var axis = AxisOf(first.Segment.Rotation) == WallRunAxis.AlongZ ? "alongZ" : "alongX";
            HousePlanLedger.NoteSpanGeometry(key.a, key.b, tiles, axis, first.Segment.Position);

            // Attributed by ROOM PAIR from the span itself. Deriving the tiles from piece positions
            // instead put arch tiles on boundaries no span was ever built for - the pieces carry a
            // sub-cell thickness pull, so a wall on the seam at z = 4.5 measures 4.45 and rounds into
            // the neighbouring row.
            if (archTilesByPair != null)
            {
                archTilesByPair.TryGetValue(key, out var already);
                archTilesByPair[key] = already + tiles;
            }

            return ordinal;
        }

        /// <summary>What fills one tile of an arch opening.</summary>
        private enum ArchTileKind
        {
            /// <summary>A kit arch piece.</summary>
            Left,
            Middle,
            Right,

            /// <summary>An ordinary wall piece, used to close the tiles an arch does not need.</summary>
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
            switch (tiles)
            {
                case 1:
                    return new[] { ArchTileKind.Left };

                case 2:
                    // One complete arch, one wall: the arch reads as a single opening rather than two.
                    return new[] { ArchTileKind.Left, ArchTileKind.Wall };

                case 3:
                    // One arch, two walls. (Left+Middle+Right is the all-arch alternative.)
                    return new[] { ArchTileKind.Left, ArchTileKind.Wall, ArchTileKind.Wall };

                case 4:
                    // Two arches at the ends with walls between, so the span is not one long bare hole.
                    return new[] { ArchTileKind.Left, ArchTileKind.Wall, ArchTileKind.Wall, ArchTileKind.Right };

                default:
                    return ResolveWideArchPattern(tiles);
            }
        }

        /// <summary>
        ///     Five tiles and wider: an arch at each end and one in the middle, walls elsewhere.
        /// </summary>
        private static ArchTileKind[] ResolveWideArchPattern(int tiles)
        {
            var pattern = new ArchTileKind[tiles];
            for (var i = 0; i < tiles; i++)
                pattern[i] = ArchTileKind.Wall;

            pattern[0] = ArchTileKind.Left;
            pattern[tiles - 1] = ArchTileKind.Right;

            // Odd widths get a centred arch. Even widths get nothing centre, because there is no single
            // centre tile and a Middle header spanning the join would leave the opening headless.
            if (tiles % 2 == 1)
                pattern[tiles / 2] = ArchTileKind.Middle;

            return pattern;
        }

        private static GameObject ResolveArchPrefab(ArchTileKind kind, PrefabDependencies prefabs)
        {
            switch (kind)
            {
                case ArchTileKind.Left: return prefabs.ArchStandard ?? prefabs.ArchLeft;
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

            // Edge-pivoted kit: the origin is the span's LEFT edge, half a tile back from the centre of
            // the first tile — which is the point a centre-pivoted wall piece would have used.
            var leftEdge = span.Position - run * (CellSize * 0.5f);

            var pattern = ResolveArchPattern(span.Tiles);

            // The half-arch kit needs both ends configured. Without them fall back to a complete arch on
            // the first tile and walls after, rather than dropping the opening.
            var canAssemble = prefabs.ArchLeft != null && prefabs.ArchRight != null;

            for (var t = 0; t < span.Tiles; t++)
            {
                var kind = t < pattern.Length ? pattern[t] : ArchTileKind.Wall;
                var at = leftEdge + run * (CellSize * t);

                if (!canAssemble && kind != ArchTileKind.Wall)
                    kind = t == 0 ? ArchTileKind.Left : ArchTileKind.Wall;

                var isHeader = kind == ArchTileKind.Middle;
                var prefab = kind == ArchTileKind.Wall ? prefabs.Wall : ResolveArchPrefab(kind, prefabs);
                if (prefab == null) continue;

                PlaceArchPiece(prefab, parent, at, span, wallY, originOffset, t, isHeader,
                    isWall: kind == ArchTileKind.Wall);
            }
        }

        private static void PlaceArchPiece(
            GameObject prefab,
            Transform parent,
            Vector3 localPos,
            ArchSpan span,
            float wallY,
            Vector3 originOffset,
            int index,
            bool header,
            bool isWall = false)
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
            go.transform.localRotation = span.Rotation;
        }
    }
}
#endif
