#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Gives each generated building a floor THEME, and enforces it per connected space.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE DEFECT THIS EXISTS FOR. <see cref="RoomFloorSkinConfig" /> is keyed by room TYPE, and the
    ///     pass that consumed it picked one material per type and then let each cell take its own type's
    ///     material. That is correct per room and wrong per building: a 3-cell open-plan floor that the
    ///     planner had merged into one living space came out as a Kitchen quadrant sharing a seam with a
    ///     Dining quadrant and a LivingRoom quadrant, so the floor changed tile mid-room with no wall,
    ///     no threshold and no door to justify it. Room type is the wrong key. The visible floor is
    ///     partitioned by WALLS, so the material has to be too.
    ///     </para>
    ///     <para>
    ///     TWO IDEAS, in this order:
    ///     <list type="number">
    ///       <item>
    ///       A SPACE is a maximal set of cells in one level connected through boundaries that carry no
    ///       wall — either the planner planned no piece there at all, or the arch pass replaced the
    ///       pieces with a span. A doorway is NOT an opening for this purpose: a door is where one room
    ///       legitimately ends and another begins, which is exactly where a flooring change belongs.
    ///       </item>
    ///       <item>
    ///       The building picks a THEME of one or two floor materials, rolled by the building's own seeded
    ///       <see cref="GenerationRandom" /> so a fixed seed still reproduces a building exactly. The
    ///       theme is SIZED by the plan: a building with no sealed room is never handed a second material
    ///       it has nowhere coherent to spend.
    ///       </item>
    ///     </list>
    ///     </para>
    ///     <para>
    ///     The per-type lists are not discarded — they become the ALLOWED POOL the theme is drawn from, so
    ///     a Kitchen still cannot receive a bathroom tile, and a config that lists one material for a type
    ///     still pins it. What changes is that a room type can no longer force a hard cut on a boundary the
    ///     planner left open.
    ///     </para>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>Chance a building with somewhere to spend a second material actually takes one.</summary>
        private const float SecondFloorMaterialChance = 0.45f;

        /// <summary>
        ///     Room types the building's SECOND floor material is spent on: the rooms a house conventionally
        ///     floors differently, and the rooms that are always behind a door.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS A ROOM-TYPE RULE AND NOT AN "ISOLATED SURFACE" RULE, which is the obvious design
        ///     and the wrong one. A surface is connected through boundaries with no wall, and a DOORWAY is not
        ///     such a boundary — but the room behind the door still shares the surface, because the doorway
        ///     joins them for a connectivity walk even though a floor material should not cross it. So a
        ///     sealed bedroom's surface also holds the hallway it opens off, and "the surface with exactly one
        ///     private room" selects almost nothing: on a generated 5x4 it would have fired on no room at all.
        ///
        ///     Keying the second material on the room TYPE is also what actually protects the guarantee. A
        ///     hard cut is only a defect when NO wall stands on the boundary, and every boundary around a
        ///     Bedroom or Bathroom carries a wall or a door by construction — <c>WantsArch</c> refuses to
        ///     arch them. So a change of material at those boundaries always has a divider under it.
        /// </remarks>
        private static bool IsPrivateFloorRoom(RoomType type)
        {
            type = HospitalPropFallback(type);
            return type == RoomType.Bedroom || type == RoomType.Bathroom;
        }

        /// <summary>
        ///     One connected walkable floor surface within a single level: every cell reachable from every
        ///     other without crossing a planned wall or an arch header.
        /// </summary>
        private sealed class FloorSurface
        {
            internal readonly List<FloorCell> Cells = new();

            /// <summary>Room indices this surface covers, in ascending order and free of duplicates.</summary>
            internal readonly List<int> Rooms = new();

            /// <summary>Owning room index per cell, so stamping a material needs no second grid walk.</summary>
            internal readonly Dictionary<FloorCell, int> CellRoom = new();

            /// <summary>Room type per room index on this surface, so the allowed pool needs no second scan.</summary>
            internal readonly Dictionary<int, RoomType> RoomTypes = new();

            /// <summary>True when some room on this surface is a Bedroom or Bathroom.</summary>
            internal bool HasPrivateRoom;
        }

        /// <summary>
        ///     Rebuilds each level's room grid into connected surfaces, then resolves one material per
        ///     surface from a single building-wide theme.
        /// </summary>
        /// <param name="roomRects">Every room's decomposed cell rectangles, across all levels.</param>
        /// <param name="config">Supplies the per-room-type allowed pools the theme is drawn from.</param>
        /// <param name="random">The building's seeded RNG, so a fixed seed reproduces the palette.</param>
        /// <returns>Cell to material for every room cell on every level. Empty when nothing is configured.</returns>
        private static Dictionary<FloorCell, Material> ResolveFloorThemeMaterials(
            List<RoomFloorCellRect> roomRects,
            RoomFloorSkinConfig config,
            GenerationRandom random)
        {
            var byCell = new Dictionary<FloorCell, Material>();
            if (roomRects.Count == 0 || config == null)
                return byCell;

            var boundaries = CollectWalledBoundariesByLevel(roomRects);
            var surfaces = new List<FloorSurface>();

            foreach (var level in CollectRectLevels(roomRects))
                surfaces.AddRange(BuildLevelFloorSurfaces(roomRects, boundaries, level));

            if (surfaces.Count == 0)
                return byCell;

            return ApplyHouseFloorTheme(surfaces, config, random);
        }

        /// <summary>Ascending, distinct level indices present in the rectangle list.</summary>
        private static List<int> CollectRectLevels(List<RoomFloorCellRect> roomRects)
        {
            var levels = new List<int>();
            foreach (var rect in roomRects)
            {
                if (!levels.Contains(rect.Level))
                    levels.Add(rect.Level);
            }

            levels.Sort();
            return levels;
        }

        // ── Space connectivity ──────────────────────────────────────────────

        /// <summary>
        ///     Every cell boundary on which the finished plan carries a piece — a wall or a door, but not an
        ///     open-plan seam and not a boundary an arch replaced.
        /// </summary>
        /// <remarks>
        ///     Read from <c>FloorRoomPlan.InteriorWalls</c>, which is what SURVIVES planning: the arch pass
        ///     removes the pieces it replaces before anything is placed, and puts back any it removed without
        ///     a span to cover. So "is there an entry here" is the finished answer to "is there a wall here",
        ///     with no need to re-derive the arch and doorway rules a third time.
        ///
        ///     THE RUN COORDINATE IS SNAPPED, where reading it directly would misjudge which cells the piece
        ///     sits between. A wall's position carries the same sub-cell thickness pull the placed piece does
        ///     (a seam at 4.5 measures 4.45), so the index has to be recovered by rounding to the nearest half
        ///     cell first — the same fix <c>HasPrivateNeighbour</c> and <c>RoomsAcrossSegment</c> needed.
        ///     Whether an index ENTERS a cell rectangle is a plain floor, so the half-cell offset is removed
        ///     here rather than carried into the comparison.
        /// </remarks>
        private static Dictionary<int, HashSet<long>> CollectWalledBoundariesByLevel(
            List<RoomFloorCellRect> roomRects)
        {
            var byLevel = new Dictionary<int, HashSet<long>>();
            foreach (var rect in roomRects)
            {
                var plan = rect.Plan;
                if (plan?.InteriorWalls == null || plan.RoomAt == null)
                    continue;

                if (!byLevel.TryGetValue(rect.Level, out var set))
                {
                    set = new HashSet<long>();
                    byLevel[rect.Level] = set;
                }

                foreach (var wall in plan.InteriorWalls)
                    AddWallBoundary(set, wall, rect.OriginOffset, rect.GridWidth, rect.GridDepth);
            }

            return byLevel;
        }

        private static void AddWallBoundary(
            HashSet<long> into,
            PlannedInteriorWallSegment wall,
            Vector3 originOffset,
            int gridWidth,
            int gridDepth)
        {
            var position = wall.Segment.Position;
            var alongX = AxisOf(wall.Segment.Rotation) == WallRunAxis.AlongX;

            var ix = CellIndexFromPieceCoordinate(position.x - originOffset.x);
            var iz = CellIndexFromPieceCoordinate(position.z - originOffset.z);
            if (ix < 0 || iz < 0 || ix >= gridWidth || iz >= gridDepth)
                return;

            // A run piece sits at the centre of the cell it occupies and its seam lies between that cell
            // and the next one across the wall; the other axis is the one that steps.
            var second = alongX ? (ix, iz + 1) : (ix + 1, iz);
            if (second.Item1 < 0 || second.Item2 < 0)
                return;
            if (second.Item1 >= gridWidth || second.Item2 >= gridDepth)
                return;

            into.Add(CellPairKey(new FloorCell(0, ix, iz), new FloorCell(0, second.Item1, second.Item2)));
        }

        /// <summary>
        ///     The cell index a floor-slab or wall piece at this local coordinate occupies, undoing the
        ///     half-cell origin offset. The epsilon absorbs float error in the exact boundary case, so a slab
        ///     measured at 3.000001 still reads as cell 1.
        /// </summary>
        private static int CellIndexFromPieceCoordinate(float localCoordinate)
        {
            var index = Mathf.FloorToInt(localCoordinate / CellSize + 0.5f + 1e-4f);
            return Mathf.Clamp(index, -1, 4096);
        }

        /// <summary>Order-independent key for the boundary between two cells, level excluded.</summary>
        private static long CellPairKey(FloorCell a, FloorCell b)
        {
            var first = a.Ix * 4096 + a.Iz;
            var second = b.Ix * 4096 + b.Iz;
            var lo = first < second ? first : second;
            var hi = first < second ? second : first;
            return (long)lo * 16777216L + hi;
        }

        /// <summary>
        ///     Groups one level's cells into connected surfaces. Two cells join when nothing walled separates
        ///     them, which covers both a room's own interior and an open-plan seam between two rooms.
        /// </summary>
        private static List<FloorSurface> BuildLevelFloorSurfaces(
            List<RoomFloorCellRect> roomRects,
            Dictionary<int, HashSet<long>> boundaries,
            int level)
        {
            var surfaces = new List<FloorSurface>();

            var gridWidth = 0;
            var gridDepth = 0;
            foreach (var rect in roomRects)
            {
                if (rect.Level != level)
                    continue;

                gridWidth = Mathf.Max(gridWidth, rect.GridWidth);
                gridDepth = Mathf.Max(gridDepth, rect.GridDepth);
            }

            if (gridWidth <= 0 || gridDepth <= 0)
                return surfaces;

            var owner = new int[gridWidth, gridDepth];
            for (var ix = 0; ix < gridWidth; ix++)
                for (var iz = 0; iz < gridDepth; iz++)
                    owner[ix, iz] = -1;

            foreach (var rect in roomRects)
            {
                if (rect.Level != level)
                    continue;

                for (var ix = rect.Ix0; ix <= rect.Ix1; ix++)
                    for (var iz = rect.Iz0; iz <= rect.Iz1; iz++)
                        if (ix >= 0 && iz >= 0 && ix < gridWidth && iz < gridDepth)
                            owner[ix, iz] = rect.RoomIndex;
            }

            boundaries.TryGetValue(level, out var walled);
            var parent = new int[gridWidth * gridDepth];
            for (var i = 0; i < parent.Length; i++)
                parent[i] = i;

            for (var ix = 0; ix < gridWidth; ix++)
            {
                for (var iz = 0; iz < gridDepth; iz++)
                {
                    if (owner[ix, iz] < 0)
                        continue;

                    // Flat index is ix * gridDepth + iz, so gridDepth must be the array's SECOND extent.
                    // Reaching outside `parent` here is what an IndexOutOfRangeException in FindRoot means,
                    // and this is the only place that index is formed.
                    if (ix * gridDepth + iz >= parent.Length || ix * gridDepth + iz < 0)
                    {
                        Debug.LogError(
                            $"[FloorTheme] flat index out of range at L{level} cell ({ix},{iz}) " +
                            $"grid={gridWidth}x{gridDepth} parent={parent.Length}");
                        continue;
                    }

                    if (ix + 1 < gridWidth)
                        JoinIfOpen(owner, walled, parent, gridDepth, (ix, iz), (ix + 1, iz));
                    if (iz + 1 < gridDepth)
                        JoinIfOpen(owner, walled, parent, gridDepth, (ix, iz), (ix, iz + 1));
                }
            }

            var byRoot = new Dictionary<int, FloorSurface>();
            for (var ix = 0; ix < gridWidth; ix++)
            {
                for (var iz = 0; iz < gridDepth; iz++)
                {
                    var room = owner[ix, iz];
                    if (room < 0)
                        continue;

                    var root = FindRoot(parent, ix * gridDepth + iz);
                    if (!byRoot.TryGetValue(root, out var surface))
                    {
                        surface = new FloorSurface();
                        byRoot[root] = surface;
                    }

                    surface.Cells.Add(new FloorCell(level, ix, iz));
                    surface.CellRoom[new FloorCell(level, ix, iz)] = room;
                    if (!surface.Rooms.Contains(room))
                        surface.Rooms.Add(room);
                }
            }

            foreach (var surface in byRoot.Values)
            {
                surface.Rooms.Sort();
                foreach (var room in surface.Rooms)
                {
                    var roomType = ResolveRoomType(roomRects, level, room);
                    surface.RoomTypes[room] = roomType;
                    if (IsPrivateFloorRoom(roomType))
                        surface.HasPrivateRoom = true;
                }

                surfaces.Add(surface);
            }

            return surfaces;
        }

        private static void JoinIfOpen(
            int[,] owner,
            HashSet<long> walled,
            int[] parent,
            int gridDepth,
            (int ix, int iz) a,
            (int ix, int iz) b)
        {
            var roomA = owner[a.ix, a.iz];
            var roomB = owner[b.ix, b.iz];
            if (roomA < 0 || roomB < 0)
                return;
            if (roomA != roomB && walled != null &&
                walled.Contains(CellPairKey(new FloorCell(0, a.ix, a.iz), new FloorCell(0, b.ix, b.iz))))
                return;

            // gridDepth is the STRIDE, and it must be the owner array's second extent or every flat index
            // is wrong. Passing the field named gridWidth here was a real defect: on a 5x4 it produced
            // indices up to 5 * 5 + 3 = 28 into a 20-element array.
            Union(parent, a.ix * gridDepth + a.iz, b.ix * gridDepth + b.iz);
        }

        private static int FindRoot(int[] parent, int index)
        {
            if (index < 0 || index >= parent.Length)
                return 0;

            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        private static void Union(int[] parent, int a, int b)
        {
            if (a < 0 || a >= parent.Length || b < 0 || b >= parent.Length)
                return;

            var rootA = FindRoot(parent, a);
            var rootB = FindRoot(parent, b);
            if (rootA != rootB)
                parent[rootB] = rootA;
        }

        private static RoomType ResolveRoomType(List<RoomFloorCellRect> roomRects, int level, int roomIndex)
        {
            foreach (var rect in roomRects)
            {
                if (rect.Level == level && rect.RoomIndex == roomIndex)
                    return rect.RoomType;
            }

            return RoomType.LivingRoom;
        }

        // ── House theme ─────────────────────────────────────────────────────

        /// <summary>
        ///     Chooses the building's one or two floor materials, then hands every cell the material its own
        ///     room's share of that theme calls for.
        /// </summary>
        /// <remarks>
        ///     The theme size is decided FIRST and from the plan, not rolled blind. The PRIMARY material goes
        ///     to every shared living space, which is what makes a whole open-plan area read as one floor no
        ///     matter how many rooms the planner merged into it. The SECOND material, when the building has a
        ///     Bedroom or Bathroom to spend it on, goes to exactly those rooms — the ones a house does floor
        ///     differently, and the ones whose every boundary carries a wall.
        /// </remarks>
        private static Dictionary<FloorCell, Material> ApplyHouseFloorTheme(
            List<FloorSurface> surfaces,
            RoomFloorSkinConfig config,
            GenerationRandom random)
        {
            var byCell = new Dictionary<FloorCell, Material>();
            var hasPrivateRoom = false;
            var allAllowed = new List<Material>();
            var openAllowed = new List<Material>();

            foreach (var surface in surfaces)
            {
                var allowed = CollectAllowedMaterials(config, surface);
                if (surface.HasPrivateRoom)
                    hasPrivateRoom = true;

                AddDistinct(allAllowed, allowed);
                if (!surface.HasPrivateRoom)
                    AddDistinct(openAllowed, allowed);
            }

            // Prefer a material the shared living space itself permits, so the primary never contradicts the
            // room type a player is standing in. Fall back to the whole building when every surface is
            // private — a bedroom-only floor still needs a floor.
            var primaryPool = openAllowed.Count > 0 ? openAllowed : allAllowed;
            var primary = PickFloorMaterialExcluding(primaryPool, null, random);
            if (primary == null)
                return byCell;

            Material secondary = null;
            if (hasPrivateRoom && random.Value01() < SecondFloorMaterialChance)
                secondary = PickFloorMaterialExcluding(allAllowed, primary, random);

            // One material per ROOM, then one pass to stamp each room's cells. Cells are not tagged with an
            // owner because FloorCell is the key of the returned map and its equality is deliberately just
            // level + index.
            var materialByRoom = new Dictionary<(int level, int room), Material>();

            foreach (var surface in surfaces)
            {
                var level = surface.Cells[0].Level;
                foreach (var room in surface.Rooms)
                {
                    if (!surface.RoomTypes.TryGetValue(room, out var roomType))
                        continue;

                    // The second material is confined to the private rooms, so every boundary it appears on
                    // is one the planner walled or put a door in.
                    materialByRoom[(level, room)] =
                        secondary != null && IsPrivateFloorRoom(roomType) ? secondary : primary;
                }
            }

            foreach (var surface in surfaces)
            {
                var level = surface.Cells[0].Level;
                foreach (var cell in surface.Cells)
                {
                    if (!surface.CellRoom.TryGetValue(cell, out var room))
                        continue;
                    if (!materialByRoom.TryGetValue((level, room), out var material))
                        continue;

                    byCell[cell] = material;
                }
            }

            return byCell;
        }

        /// <summary>
        ///     Every distinct material the surface's rooms permit, scanned in room order so the pool is stable
        ///     for a fixed seed.
        /// </summary>
        /// <remarks>
        ///     WEIGHT 0 DOES NOT MEAN EXCLUDED, and treating it that way silently dropped a real material.
        ///     <c>RoomFloorSkinConfig.PickWeightedFromList</c> falls back to the first non-null entry whenever a
        ///     list's total weight is zero, so <c>LivingRoom</c>'s single <c>{checkered_pavement_tiles, w=0}</c>
        ///     IS the living room floor. The rule here mirrors that weighting exactly — a list counts as
        ///     weighted only when its positive weights sum above zero — or the theme would be drawn from a
        ///     pool the per-type picker does not actually use.
        /// </remarks>
        private static List<Material> CollectAllowedMaterials(RoomFloorSkinConfig config, FloorSurface surface)
        {
            var allowed = new List<Material>();
            foreach (var roomIndex in surface.Rooms)
            {
                if (!surface.RoomTypes.TryGetValue(roomIndex, out var roomType))
                    continue;

                var typeName = RoomFloorSkinConfig.RoomTypeNameFromIndex((int)HospitalPropFallback(roomType));
                if (string.IsNullOrEmpty(typeName))
                    continue;

                AddAllowedFromList(allowed, config.GetMaterialsForRoom(typeName));
            }

            return allowed;
        }

        /// <summary>Adds a config entry's materials, reproducing its own weighted-vs-uniform rule.</summary>
        private static void AddAllowedFromList(List<Material> into, WeightedMaterial[] list)
        {
            if (list == null || list.Length == 0)
                return;

            var totalWeight = 0f;
            foreach (var weighted in list)
            {
                if (weighted.material == null)
                    continue;

                totalWeight += Mathf.Max(0f, weighted.weight);
            }

            var entryIsWeighted = totalWeight > 0f;
            foreach (var weighted in list)
            {
                if (weighted.material == null)
                    continue;
                if (entryIsWeighted && weighted.weight <= 0f)
                    continue;

                AddDistinct(into, weighted.material);
            }
        }

        private static void AddDistinct(List<Material> into, Material material)
        {
            if (material == null)
                return;

            foreach (var existing in into)
            {
                if (existing == material)
                    return;
            }

            into.Add(material);
        }

        private static void AddDistinct(List<Material> into, List<Material> from)
        {
            foreach (var material in from)
                AddDistinct(into, material);
        }

        /// <summary>Picks a material from the pool, optionally refusing one.</summary>
        private static Material PickFloorMaterialExcluding(List<Material> pool, Material exclude, GenerationRandom random)
        {
            if (pool == null || pool.Count == 0)
                return null;

            // Config-declared weights are not carried on the resolved Material list, so the theme roll is
            // uniform over the pool. The per-type weights still gate membership above.
            var start = random.RangeExclusive(0, pool.Count);
            for (var i = 0; i < pool.Count; i++)
            {
                var candidate = pool[(start + i) % pool.Count];
                if (candidate != null && candidate != exclude)
                    return candidate;
            }

            return null;
        }
    }
}
#endif
