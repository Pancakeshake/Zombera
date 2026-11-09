#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>World Y of the floor slab surface for story index <paramref name="level"/> (0 = ground).</summary>
        private static float LevelFloorSurfaceY(int level)
        {
            return FloorSurfaceY + level * WallHeight;
        }

        private static int ResolveAxisCells(int fixedCellsOrZero, int min, int max, int cap,
            GenerationRandom random) // shopping-mall dispatch
        {
            min = Mathf.Clamp(min, MinFootprintCells, cap); // shopping-mall dispatch
            max = Mathf.Clamp(max, MinFootprintCells, cap); // shopping-mall dispatch
            if (max < min)
                max = min;

            if (fixedCellsOrZero > 0)
                return Mathf.Clamp(fixedCellsOrZero, MinFootprintCells, cap); // shopping-mall dispatch

            return random.RangeInclusive(min, max);
        }

        private static HashSet<int> PickUniqueIndices(int count, int pick, GenerationRandom random)
        {
            pick = Mathf.Clamp(pick, 0, count);
            var set = new HashSet<int>();
            if (pick == 0 || count <= 0)
                return set;

            var guard = 0;
            while (set.Count < pick && guard++ < 4096)
                set.Add(random.RangeExclusive(0, count));

            return set;
        }

        /// <summary>
        /// Plans stair transitions so every stair chains to the next: each stair's forward
        /// neighbor becomes the next stair's base cell, creating a continuous traversable path.
        /// When the grid is smaller than the transition count, cells are reused with a 2-level
        /// gap (alternating shafts) so stairs can stack vertically.
        /// </summary>
        private static bool TryPlanStairLocations(int width, int depth, int transitionCount, GenerationRandom random,
            out StairTransition[] result)
        {
            result = Array.Empty<StairTransition>();
            if (transitionCount <= 0)
                return true;

            var totalCells = width * depth;
            var allowReuse = transitionCount > totalCells;

            var lastUsedAtLevel = new Dictionary<Vector2Int, int>();
            var holesAtLevel = new List<HashSet<Vector2Int>>(transitionCount + 1);
            for (var i = 0; i <= transitionCount; i++)
                holesAtLevel.Add(new HashSet<Vector2Int>());

            result = new StairTransition[transitionCount];

            // Track the previous stair's forward neighbor so the next stair can chain from it
            var chainTarget = new Vector2Int(-1, -1);
            var hasChainTarget = false;

            for (var t = 0; t < transitionCount; t++)
            {
                var cellCtx = new StairCellContext(width, depth, lastUsedAtLevel, holesAtLevel[t], t, allowReuse);
                if (!TryResolveStairCell(cellCtx, random,
                        ref chainTarget, ref hasChainTarget, out var ix, out var iz))
                    return false;

                lastUsedAtLevel[new Vector2Int(ix, iz)] = t;

                var isLast = t == transitionCount - 1;
                var rot = PickStairRotation(ix, iz, width, depth, isLast, t, random); // cutout: flight level

                result[t] = new StairTransition(t, ix, iz, rot);
                holesAtLevel[t + 1].Add(new Vector2Int(ix, iz));

                UpdateChainTarget(ix, iz, rot, width, depth, ref chainTarget, ref hasChainTarget);
            }

            return true;
        }

        private static bool TryResolveStairCell(StairCellContext ctx, GenerationRandom random,
            ref Vector2Int chainTarget, ref bool hasChainTarget, out int ix, out int iz)
        {
            ix = 0;
            iz = 0;

            if (hasChainTarget
                && chainTarget.x >= 0 && chainTarget.x < ctx.Width
                && chainTarget.y >= 0 && chainTarget.y < ctx.Depth)
            {
                var chainCell = new Vector2Int(chainTarget.x, chainTarget.y);
                var canChain = ctx.AllowReuse
                    ? !ctx.LastUsedAtLevel.TryGetValue(chainCell, out var lastLvl) || ctx.CurrentLevel - lastLvl >= 2
                    : !ctx.LastUsedAtLevel.ContainsKey(chainCell);

                if (canChain)
                {
                    if (IsCutOnFlight(ctx.CurrentLevel, chainTarget.x, chainTarget.y)) // cutout
                        return TryPickStairCell(ctx, random, out ix, out iz);
                    ix = chainTarget.x;
                    iz = chainTarget.y;
                    return true;
                }
            }

            return TryPickStairCell(ctx, random, out ix, out iz);
        }

        private static void UpdateChainTarget(int ix, int iz, float rot, int width, int depth,
            ref Vector2Int chainTarget, ref bool hasChainTarget)
        {
            if (TryGetForwardNeighborCell(ix, iz, rot, width, depth, out var fx, out var fz))
            {
                chainTarget = new Vector2Int(fx, fz);
                hasChainTarget = true;
            }
            else
            {
                hasChainTarget = false;
            }
        }

        private readonly struct StairCellContext
        {
            public readonly int Width;
            public readonly int Depth;
            public readonly Dictionary<Vector2Int, int> LastUsedAtLevel;
            public readonly HashSet<Vector2Int> HoleCellsOnThisLevel;
            public readonly int CurrentLevel;
            public readonly bool AllowReuse;

            public StairCellContext(int width, int depth,
                Dictionary<Vector2Int, int> lastUsedAtLevel,
                HashSet<Vector2Int> holeCellsOnThisLevel, int currentLevel, bool allowReuse)
            {
                Width = width;
                Depth = depth;
                LastUsedAtLevel = lastUsedAtLevel;
                HoleCellsOnThisLevel = holeCellsOnThisLevel;
                CurrentLevel = currentLevel;
                AllowReuse = allowReuse;
            }
        }

        private static bool IsCellAvailable(int ix, int iz, StairCellContext ctx)
        {
            if (ix < 0 || ix >= ctx.Width || iz < 0 || iz >= ctx.Depth)
                return false;
            if (IsCutOnFlight(ctx.CurrentLevel, ix, iz)) return false; // cutout

            var cell = new Vector2Int(ix, iz);
            if (ctx.HoleCellsOnThisLevel.Contains(cell))
                return false;

            if (ctx.AllowReuse)
            {
                if (ctx.LastUsedAtLevel.TryGetValue(cell, out var lastLevel)
                    && ctx.CurrentLevel - lastLevel < 2)
                    return false;
            }
            else if (ctx.LastUsedAtLevel.ContainsKey(cell))
            {
                return false;
            }

            return true;
        }
        private static bool TryPickStairCell(StairCellContext ctx,
            GenerationRandom random, out int ix, out int iz)
        {
            foreach (var preferInterior in new[] { true, false })
            {
                var interiorOnly = preferInterior && ctx.Width >= 3 && ctx.Depth >= 3;
                var candidates = EnumerateGridCells(ctx.Width, ctx.Depth, interiorOnly);
                var pool = new List<Vector2Int>();
                foreach (var candidate in candidates)
                {
                    if (IsCellAvailable(candidate.x, candidate.y, ctx))
                        pool.Add(candidate);
                }

                if (pool.Count <= 0)
                    continue;

                var pick = pool[random.RangeExclusive(0, pool.Count)];
                ix = pick.x;
                iz = pick.y;
                return true;
            }

            ix = 0;
            iz = 0;
            return false;
        }

        /// <summary>
        /// Picks a rotation (0/90/180/270) for a stair. For the last stair (<paramref name="requireClearance"/>),
        /// the forward neighbor must have clearance from the grid edge so the player walks onto open floor.
        /// For intermediate stairs the forward neighbor becomes the next stair's base, so any valid
        /// direction works.
        /// </summary>
        private static float PickStairRotation(int ix, int iz, int width, int depth, bool requireClearance,
            int lowerLevel, GenerationRandom random) // cutout: level used by the flight
        {
            var preferred = new List<int>();
            var fallback = new List<int>();

            for (var r = 0; r < 4; r++)
            {
                var rot = r * 90f;
                if (!TryGetForwardNeighborCell(ix, iz, rot, width, depth, out var fx, out var fz))
                    continue;
                if (IsCutOnFlight(lowerLevel, fx, fz)) continue; // cutout

                if (HasForwardClearance(fx, fz, rot, width, depth))
                    preferred.Add(r);
                else
                    fallback.Add(r);
            }

            int chosen;
            if (preferred.Count > 0)
                chosen = preferred[random.RangeExclusive(0, preferred.Count)];
            else if (!requireClearance && fallback.Count > 0)
                chosen = fallback[random.RangeExclusive(0, fallback.Count)];
            else if (fallback.Count > 0)
                // Last stair with no clearance available — pick the least-bad direction
                chosen = fallback[random.RangeExclusive(0, fallback.Count)];
            else
                chosen = random.RangeExclusive(0, 4);

            return chosen * 90f;
        }

        /// <summary>
        /// Returns true if there is at least one more cell in the forward direction beyond (fx,fz)
        /// before hitting the grid boundary.
        /// </summary>
        private static bool HasForwardClearance(int fx, int fz, float rotationY, int width, int depth)
        {
            var forward = Quaternion.Euler(0f, rotationY, 0f) * Vector3.forward;
            if (Mathf.Abs(forward.x) >= Mathf.Abs(forward.z))
            {
                var step = forward.x >= 0f ? 1 : -1;
                var nextX = fx + step;
                return nextX >= 0 && nextX < width;
            }
            else
            {
                var step = forward.z >= 0f ? 1 : -1;
                var nextZ = fz + step;
                return nextZ >= 0 && nextZ < depth;
            }
        }

        /// <summary>Neighbor cell in the direction the stair faces (Unity forward after Y rotation).</summary>
        private static bool TryGetForwardNeighborCell(int ix, int iz, float rotationY, int width, int depth,
            out int fx, out int fz)
        {
            var forward = Quaternion.Euler(0f, rotationY, 0f) * Vector3.forward;
            fx = ix;
            fz = iz;
            if (Mathf.Abs(forward.x) >= Mathf.Abs(forward.z))
            {
                var step = forward.x >= 0f ? 1 : -1;
                fx = ix + step;
            }
            else
            {
                var step = forward.z >= 0f ? 1 : -1;
                fz = iz + step;
            }

            if (fx < 0 || fx >= width || fz < 0 || fz >= depth)
                return false;

            return true;
        }

        private static List<Vector2Int> EnumerateGridCells(int width, int depth, bool interiorOnly)
        {
            if (interiorOnly && (width < 3 || depth < 3))
                return EnumerateGridCells(width, depth, interiorOnly: false);

            var list = new List<Vector2Int>();
            var xMin = interiorOnly ? 1 : 0;
            var xMax = interiorOnly ? width - 2 : width - 1;
            var zMin = interiorOnly ? 1 : 0;
            var zMax = interiorOnly ? depth - 2 : depth - 1;

            for (var x = xMin; x <= xMax; x++)
            {
                for (var z = zMin; z <= zMax; z++)
                    list.Add(new Vector2Int(x, z));
            }

            return list;
        }

        /// <summary>
        /// Creates floor holes only at the stair landing cell (where the player arrives).
        /// The forward neighbor is left as solid floor since the next stair sits there.
        /// When skyscraper mode is active, validates skip cells against per-floor dimensions.
        /// </summary>
        private static HashSet<FloorCell> BuildStairUpperLandingSkipSet(StairTransition[] transitions,
            GenerationPlan plan)
        {
            var set = new HashSet<FloorCell>();
            foreach (var transition in transitions)
            {
                var upper = transition.LowerLevel + 1;
                var upperW = plan.SkyscraperMode ? plan.FloorWidths[upper] : plan.Width;
                var upperD = plan.SkyscraperMode ? plan.FloorDepths[upper] : plan.Depth;

                // Only the landing cell gets a hole — forward neighbor is solid floor for the next stair
                if (transition.Ix >= 0 && transition.Ix < upperW && transition.Iz >= 0 && transition.Iz < upperD)
                    set.Add(new FloorCell(upper, transition.Ix, transition.Iz));
            }

            return set;
        }

        private static List<WallSegment> BuildPerimeterSegments(int width, int depth, float wallY, Vector3 originOffset = default)
        {
            var list = new List<WallSegment>();
            // wallInset moved to class-level WallInset constant

            for (var ix = 0; ix < width; ix++)
            {
                var cx = ix * CellSize + originOffset.x;
                var cz = originOffset.z;
                list.Add(new WallSegment(
                    new Vector3(cx, wallY, cz - CellSize * 0.5f + WallInset),
                    Quaternion.identity));
            }

            for (var ix = 0; ix < width; ix++)
            {
                var cx = ix * CellSize + originOffset.x;
                var cz = (depth - 1) * CellSize + originOffset.z;
                list.Add(new WallSegment(
                    new Vector3(cx, wallY, cz + CellSize * 0.5f - WallInset),
                    Quaternion.Euler(0f, 180f, 0f)));
            }

            for (var iz = 0; iz < depth; iz++)
            {
                var cx = originOffset.x;
                var cz = iz * CellSize + originOffset.z;
                list.Add(new WallSegment(
                    new Vector3(cx - CellSize * 0.5f + WallInset, wallY, cz),
                    Quaternion.Euler(0f, 90f, 0f)));
            }

            for (var iz = 0; iz < depth; iz++)
            {
                var cx = (width - 1) * CellSize + originOffset.x;
                var cz = iz * CellSize + originOffset.z;
                list.Add(new WallSegment(
                    new Vector3(cx + CellSize * 0.5f - WallInset, wallY, cz),
                    Quaternion.Euler(0f, -90f, 0f)));
            }

            return list;
        }

        private static void PlanPerimeterWalls(GenerationContext context)
        {
            context.Plan.PerimeterWallPlans.Clear();
            var plan = context.Plan;

            for (var level = 0; level < plan.FloorCount; level++)
            {
                var levelWidth = plan.SkyscraperMode ? plan.FloorWidths[level] : plan.Width;
                var levelDepth = plan.SkyscraperMode ? plan.FloorDepths[level] : plan.Depth;
                var levelOffset = plan.SkyscraperMode ? plan.FloorOffsets[level] : Vector3.zero;
                var wallY = LevelFloorSurfaceY(level);
                var perimeter = BuildPerimeterSegments(levelWidth, levelDepth, wallY, levelOffset);
                Debug.Log("[GridTrace] PlanPerimeterWalls L" + level + " ring=" + levelWidth + "x" + levelDepth
                          + " segments=" + perimeter.Count);
                var levelPlan = new LevelWallPlan { Level = level, WallY = wallY };
                var vehicleDoors = new HashSet<(Vector2Int owned, Vector2Int outside)>(
                    LargeVehicleDoorEdges(plan, context.ActiveTemplate, level));
                var openEdges = new HashSet<(Vector2Int owned, Vector2Int outside)>(
                    LargeOpenEdges(plan, context.ActiveTemplate, level));

                for (var i = 0; i < perimeter.Count; i++)
                {
                    var isDoor = level == 0 && plan.GroundDoorIndices.Contains(i);
                    if (isDoor)
                        Debug.Log("[IndexTrace] RING picked seg=" + i + " cell=("
                                  + Mathf.RoundToInt((perimeter[i].Position.x
                                                      + (perimeter[i].Rotation * Vector3.forward).x * CellSize * 0.5f) / CellSize)
                                  + ","
                                  + Mathf.RoundToInt((perimeter[i].Position.z
                                                      + (perimeter[i].Rotation * Vector3.forward).z * CellSize * 0.5f) / CellSize)
                                  + ")");
                    // Snapping commercial types keep windows off the side walls.
                    var sideWindowAllowed = !IsCommercialSnapType(context) || i < 2 * levelWidth;
                    var windowRule = UsesBankProgram(context.ActiveTemplate) ? BankWindowRule // bank dispatch
                        : WindowRuleFor(context.ActiveTemplate); // retail dispatch
                    var isWindow = UsesChurchProgram(context.ActiveTemplate) // church dispatch
                        ? !isDoor && context.Prefabs.Window != null && ChurchIsPerimeterWindow(i)
                        : windowRule != null
                            ? !isDoor && context.Prefabs.Window != null &&
                              windowRule(plan, level, i, levelWidth, levelDepth) // retail dispatch
                            : !isDoor
                              && sideWindowAllowed
                              && context.Prefabs.Window != null
                              && context.Settings.WindowChance > 0f
                              && context.Random.Value01() < context.Settings.WindowChance;
                    var isVehicleDoor = isDoor && vehicleDoors.Remove(VehicleDoorEdge(i, levelWidth, levelDepth));
                    var isOpenEdge = !isDoor && openEdges.Remove(VehicleDoorEdge(i, levelWidth, levelDepth));
                    levelPlan.Segments.Add(new PlannedPerimeterSegment(perimeter[i], i, isDoor,
                        isOpenEdge ? false : isWindow, isVehicleDoor: isVehicleDoor, isOpenEdge: isOpenEdge));
                }

                ApplyCutoutsToLevelWalls(context, levelPlan, levelWidth, levelDepth, vehicleDoors, openEdges); // cutout
                foreach (var edge in vehicleDoors)
                    Debug.LogWarning("[Large] dropped L" + level + " vehicle door " + edge.owned.x + "," + edge.owned.y
                                     + " -> " + edge.outside.x + "," + edge.outside.y
                                     + ": not a door on that level.");
                foreach (var edge in openEdges)
                    Debug.LogWarning("[Large] dropped L" + level + " open edge " + edge.owned.x + "," + edge.owned.y
                                     + " -> " + edge.outside.x + "," + edge.outside.y
                                     + ": not a ring/cut edge, or a door.");

                if (level == 0 && plan.PrimaryDoorSegmentIndex < 0)
                {
                    for (var s = 0; s < levelPlan.Segments.Count; s++)
                    {
                        if (!levelPlan.Segments[s].IsDoor)
                            continue;
                        plan.PrimaryDoorSegmentIndex = levelPlan.Segments[s].SegmentIndex;
                        break;
                    }
                }

                context.Plan.PerimeterWallPlans.Add(levelPlan);
            }
        }



        private static void PlanFloorRooms(GenerationContext context)
        {
            context.Plan.FloorRoomPlans.Clear();

            // Commercial interiors are deterministic: front sales floor + one back room.
            if (context.BuildingCategory == CityDistrictType.Commercial)
            {
                if (UsesBankProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // bank dispatch
                else if (UsesGasStationProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // gas-station dispatch
                else if (UsesPharmacyProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // pharmacy dispatch
                else if (UsesRestaurantProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // restaurant dispatch
                else if (UsesPostOfficeProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // post-office dispatch
                else if (UsesSupermarketProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // supermarket dispatch
                else if (UsesGymProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // gym dispatch
                else if (UsesMallProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // shopping-mall dispatch
                else if (UsesGunStoreProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // gun-store dispatch
                else if (UsesHardwareStoreProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // hardware-store dispatch
                else if (UsesLibraryProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // library dispatch
                else if (UsesChurchProgram(context.ActiveTemplate))
                    PlanTemplateRooms(context); // church dispatch
                else
                    PlanCommercialRooms(context);
                FinishFloorRoomPlans(context.Plan);
                return;
            }

            if (context.ActiveTemplate != null)
            {
                PlanTemplateRooms(context);
                if (TryHandleTemplateFallback(context))
                {
                    FinishFloorRoomPlans(context.Plan);
                    return;
                }
            }

            PlanLegacyRooms(context);
            FinishFloorRoomPlans(context.Plan);
        }

        /// <summary>
        ///     Brings every floor's room rectangles into line with its cell ownership grid, then resolves
        ///     wall joints.
        /// </summary>
        /// <remarks>
        ///     Three consumers read a room's rectangle — the visible floor quads, the room labels and prop
        ///     placement — while the walls are built from the ownership GRID. Planning does not guarantee
        ///     the two agree, and when they disagree the visible result is colour that does not match the
        ///     walls. On the six footprints measured so far the partitioner already tiles the grid
        ///     exactly, so this rebuild is a no-op; it is here so that stays true.
        /// </remarks>
        private static void FinishFloorRoomPlans(GenerationPlan plan)
        {
            // The interior-wall joint pass is OFF.
            //
            // It moves wall pieces to close corner notches, and it is the only step in the pipeline that
            // relocates geometry after it has been planned. With it on, generated buildings were reported
            // as worse than before it existed; with it off, walls are built exactly where the planner put
            // them, which is the behaviour described as nearly correct.
            //
            // Not deleted — the file and its 19-check self-test remain — but it must not be switched back
            // on until that self-test passes AND a generated building has been compared side by side with
            // one built without it. Three of those checks still fail, so it does not do what it claims.
            //
            //   ResolveInteriorWallJoints(plan);

            // RebuildRoomRegionsFromCells is OFF again.
            //
            // With it on, a generated 4x6 came back with 9 of its 24 cells unowned and a 6x5 with 15 of
            // 30 — it drops rooms that own no cells and reindexes ownership, and cells are lost in that
            // remap. Its "no-op" reputation was not the problem; dropping rooms is.
            //
            //   for (var i = 0; i < plan.FloorRoomPlans.Count; i++)
            //       RebuildRoomRegionsFromCells(plan.FloorRoomPlans[i]);

            // ValidateInteriorWalls is OFF as well. It only logs, but it judges walls against a seam
            // convention this generator does not use, so it printed false alarms on correct buildings and
            // argued for a change that made them worse. Nothing it reports should be trusted until it is
            // re-anchored to the real convention.
            //
            //   ValidateInteriorWalls(plan);
        }

        /// <summary>
        ///     Rewrites each room's rectangle as the bounding box of the cells it actually owns, so the
        ///     rectangles and the grid describe the same rooms.
        /// </summary>
        /// <remarks>
        ///     A bounding box is still an approximation for a room whose cells are not contiguous, but it
        ///     is the same approximation every consumer already makes, and it is now derived from the data
        ///     the walls were built from rather than from an earlier planning step's intent. Rooms are
        ///     removed if they own no cells at all, because nothing downstream can render or place them.
        /// </remarks>
        private static void RebuildRoomRegionsFromCells(FloorRoomPlan floorPlan)
        {
            var roomAt = floorPlan.RoomAt;
            var rooms = floorPlan.Rooms;
            if (roomAt == null || rooms == null || rooms.Count == 0)
                return;

            var gridW = roomAt.GetLength(0);
            var gridD = roomAt.GetLength(1);

            var next = new List<RoomRegion>(rooms.Count);
            var reindex = new Dictionary<int, int>(rooms.Count);

            for (var oldIndex = 0; oldIndex < rooms.Count; oldIndex++)
            {
                if (!TryMeasureRoomCells(roomAt, gridW, gridD, oldIndex, out var ix0, out var iz0,
                        out var ix1, out var iz1))
                    continue;

                var room = rooms[oldIndex];
                if (ix0 == room.Ix0 && iz0 == room.Iz0 && ix1 == room.Ix1 && iz1 == room.Iz1)
                {
                    reindex[oldIndex] = next.Count;
                    next.Add(room);
                    continue;
                }

                reindex[oldIndex] = next.Count;
                next.Add(new RoomRegion(ix0, iz0, ix1, iz1, room.Name, room.RoomType));
            }

            floorPlan.Rooms = next;
            RemapRoomOwnership(roomAt, gridW, gridD, reindex);
        }

        private static bool TryMeasureRoomCells(int[,] roomAt, int gridW, int gridD, int roomIndex,
            out int ix0, out int iz0, out int ix1, out int iz1)
        {
            ix0 = gridW; iz0 = gridD; ix1 = 0; iz1 = 0;
            var found = false;

            for (var ix = 0; ix < gridW; ix++)
            for (var iz = 0; iz < gridD; iz++)
            {
                if (roomAt[ix, iz] != roomIndex) continue;
                found = true;
                ix0 = Mathf.Min(ix0, ix);
                iz0 = Mathf.Min(iz0, iz);
                ix1 = Mathf.Max(ix1, ix + 1);
                iz1 = Mathf.Max(iz1, iz + 1);
            }

            return found;
        }

        /// <summary>
        ///     Rewrites grid values after rooms were dropped, so every value still indexes
        ///     <c>floorPlan.Rooms</c>. Cells whose room was dropped become unowned.
        /// </summary>
        private static void RemapRoomOwnership(int[,] roomAt, int gridW, int gridD,
            Dictionary<int, int> reindex)
        {
            for (var ix = 0; ix < gridW; ix++)
            for (var iz = 0; iz < gridD; iz++)
            {
                var current = roomAt[ix, iz];
                if (current < 0) continue;

                roomAt[ix, iz] = reindex.TryGetValue(current, out var mapped) ? mapped : -1;
            }
        }

        /// <summary>Returns true when template rooms were produced and legacy should be skipped.</summary>
        private static bool TryHandleTemplateFallback(GenerationContext context)
        {
            if (context.Plan.FloorRoomPlans.Count > 0)
            {
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Template '{context.ActiveTemplate.DisplayName}' generated {context.Plan.FloorRoomPlans.Count} floor(s) of rooms.");
                return true;
            }

            Debug.LogWarning(
                $"[ModularSingleLevelHouseGeneratorTool] Template '{context.ActiveTemplate.DisplayName}' produced no rooms. " +
                (context.Settings.MaxRoomsPerFloor > 0
                    ? "Falling back to legacy MaxRoomsPerFloor slider."
                    : "No legacy fallback configured — building will have no interior rooms or walls."));
            return false;
        }

        /// <summary>
        ///     Commercial interiors: a SalesFloor strip at the front and, when the back
        ///     strip is large enough, one back-of-house room. Back room type comes from
        ///     the active template's required/optional pool, else a default weighted pool.
        /// </summary>
        private static void PlanCommercialRooms(GenerationContext context)
        {
            var plan = context.Plan;
            if (plan.FloorCount <= 0)
                return;

            var width = plan.Width;
            var depth = plan.Depth;
            if (width <= 1 || depth <= 1)
                return;

            var frontDepth = Mathf.Max(1, Mathf.RoundToInt(depth * 0.6f));
            var backDepth = depth - frontDepth;

            var backType = ResolveCommercialBackRoomType(context);

            // Kitchen shops seat customers in front of the kitchen; other shops
            // use a sales floor in front of their back-of-house room.
            var kitchenFront = backType == RoomType.CommercialKitchen;
            var frontType = kitchenFront ? RoomType.Dining : RoomType.SalesFloor;
            var frontName = kitchenFront ? "Dining Area" : "Sales Floor";

            var rooms = new List<RoomRegion>
            {
                new RoomRegion(0, 0, width, frontDepth, frontName, frontType)
            };

            if (backDepth >= 2 && width >= 2)
            {
                var backName = backType == RoomType.CommercialKitchen ? "Kitchen" : "Back Room";
                rooms.Add(new RoomRegion(0, frontDepth, width, depth, backName, backType));
            }

            var roomAt = BuildRoomAtGrid(rooms, width, depth);
            var interiorWalls = PlanInteriorWalls(
                rooms, roomAt, width, depth,
                CollectDoorwayBlockedCellsForLevel(
                    plan.StairTransitions, plan.SkipUpperLandingFloors, 0, width, depth),
                context.Prefabs.Doorway != null,
                context.Random);

            plan.FloorRoomPlans.Add(new FloorRoomPlan
            {
                Level = 0,
                FloorY = LevelFloorSurfaceY(0),
                FloorPlanWidth = width,
                FloorPlanDepth = depth,
                Rooms = rooms,
                RoomAt = roomAt,
                InteriorWalls = interiorWalls
            });

            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Commercial rooms: {rooms.Count} room(s) on {width}x{depth} (frontDepth={frontDepth}).");
        }

        private static RoomType ResolveCommercialBackRoomType(GenerationContext context)
        {
            var pool = new List<RoomType>();
            var template = context.ActiveTemplate;

            if (template != null)
            {
                if (template.RequiredRooms != null)
                    for (var i = 0; i < template.RequiredRooms.Length; i++)
                        if (template.RequiredRooms[i].RoomType != RoomType.SalesFloor)
                            pool.Add(template.RequiredRooms[i].RoomType);

                if (pool.Count == 0 && template.OptionalRooms != null)
                    for (var i = 0; i < template.OptionalRooms.Length; i++)
                        if (template.OptionalRooms[i].RoomType != RoomType.SalesFloor)
                            pool.Add(template.OptionalRooms[i].RoomType);
            }

            // Stockroom is the most common back room for shops.
            if (pool.Count > 0 && pool.Contains(RoomType.Stockroom))
                pool.Add(RoomType.Stockroom);

            if (pool.Count == 0)
            {
                pool.Add(RoomType.Stockroom);
                pool.Add(RoomType.Stockroom);
                pool.Add(RoomType.CommercialKitchen);
                pool.Add(RoomType.Office);
                pool.Add(RoomType.StaffRoom);
            }

            return pool[context.Random.RangeExclusive(0, pool.Count)];
        }

        private static int[,] BuildRoomAtGrid(List<RoomRegion> rooms, int width, int depth)
        {
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            // FIRST writer wins — a cell already owned is never taken by a later room.
            //
            // The room rectangles can overlap. Measured on a generated 4x6: the rectangles claimed 31
            // cells on a 24-cell floor (Bathroom 16 against Hallway 6, Bedroom 8 against LivingRoom 1).
            // With the original blind `roomAt[x, z] = ri` the later room silently took the shared cells
            // and the earlier room lost them — the Bathroom's rectangle said 16 cells and it owned 11.
            //
            // Walls, floors, ceilings and props all read this one grid, so a room quietly losing a
            // third of itself moves walls: TryAddEastBoundary/TryAddNorthBoundary place a wall wherever
            // two adjacent cells differ. Refusing the overwrite keeps each room inside its own
            // rectangle, and the refused count is reported so the overlap is visible rather than
            // absorbed.
            var overlaps = 0;
            for (var ri = 0; ri < rooms.Count; ri++)
            {
                var room = rooms[ri];
                for (var x = Mathf.Max(0, room.Ix0); x < room.Ix1 && x < width; x++)
                    for (var z = Mathf.Max(0, room.Iz0); z < room.Iz1 && z < depth; z++)
                    {
                        if (roomAt[x, z] >= 0)
                        {
                            overlaps++;
                            continue;
                        }

                        roomAt[x, z] = ri;
                    }
            }

            if (overlaps > 0)
                Debug.LogWarning("[HouseGenerator] " + overlaps + " cell(s) of " + (width * depth) +
                                 " are claimed by more than one room rectangle; the first claim won.");

            return roomAt;
        }

        private static bool IsCommercialSnapType(GenerationContext context)
        {
            if (UsesBankProgram(context.ActiveTemplate))
                return false; // bank dispatch
            if (UsesGasStationProgram(context.ActiveTemplate))
                return false; // gas-station dispatch: the gas program owns its doors
            if (UsesPharmacyProgram(context.ActiveTemplate))
                return false; // pharmacy dispatch
            if (UsesRestaurantProgram(context.ActiveTemplate))
                return false; // restaurant dispatch: the restaurant program owns its doors
            if (UsesPostOfficeProgram(context.ActiveTemplate))
                return false; // post-office dispatch
            if (UsesSupermarketProgram(context.ActiveTemplate))
                return false; // supermarket dispatch
            if (UsesGymProgram(context.ActiveTemplate))
                return false; // gym dispatch: the gym program owns its doors
            if (UsesMallProgram(context.ActiveTemplate))
                return false; // shopping-mall dispatch
            if (UsesGunStoreProgram(context.ActiveTemplate))
                return false; // gun-store dispatch: the gun program owns its doors
            if (UsesHardwareStoreProgram(context.ActiveTemplate))
                return false; // hardware-store dispatch: the hardware program owns its windows
            if (UsesLibraryProgram(context.ActiveTemplate))
                return false; // library dispatch: the library program owns its doors
            if (UsesChurchProgram(context.ActiveTemplate))
                return false; // church dispatch
            if (context.BuildingCategory != CityDistrictType.Commercial)
                return false;
            return context.ActiveTemplate == null || !context.ActiveTemplate.AllowSideWindows;
        }

        private static void PlanLegacyRooms(GenerationContext context)
        {
            if (context.Settings.MaxRoomsPerFloor <= 0)
                return;

            var plan = context.Plan;

            for (var level = 0; level < plan.FloorCount; level++)
            {
                var levelWidth = plan.SkyscraperMode ? plan.FloorWidths[level] : plan.Width;
                var levelDepth = plan.SkyscraperMode ? plan.FloorDepths[level] : plan.Depth;

                if (levelWidth * levelDepth <= 9)
                    continue;

                var targetRoomCount = PickRoomCountForFloor(
                    context.Settings.MinRoomsPerFloor,
                    context.Settings.MaxRoomsPerFloor,
                    context.Random);
                if (targetRoomCount <= 0)
                    continue;

                var blockedDoorwayCells = CollectDoorwayBlockedCellsForLevel(
                    context.Plan.StairTransitions,
                    context.Plan.SkipUpperLandingFloors,
                    level,
                    levelWidth,
                    levelDepth);

                var rooms = PartitionIntoRooms(levelWidth, levelDepth, targetRoomCount, context.Random);
                if (rooms.Count == 0)
                    continue;

                // The cell ownership grid has to be built BEFORE stairwell injection and passed in, so a
                // stairwell claims its cell and the wall pass can see it. Passing null instead makes
                // PlanInteriorWalls fall back to per-room bounding boxes, which for any non-rectangular
                // room claims cells it does not own and misses cells it does. That is what left whole
                // boundary segments without a wall while the same approximation put walls (and so
                // doorways) against cells no room owns.
                var roomAt = BuildRoomAtGrid(rooms, levelWidth, levelDepth);

                InjectStairwellRooms(context, rooms, roomAt, level, levelWidth, levelDepth);

                var interiorWalls = PlanInteriorWalls(
                    rooms, roomAt,
                    levelWidth,
                    levelDepth,
                    blockedDoorwayCells,
                    context.Prefabs.Doorway != null,
                    context.Random,
                    level: level);

                RemoveStairwellEntranceWalls(context, interiorWalls, rooms, levelWidth, levelDepth, level);

                context.Plan.FloorRoomPlans.Add(new FloorRoomPlan
                {
                    Level = level,
                    FloorY = LevelFloorSurfaceY(level),
                    FloorPlanWidth = levelWidth,
                    FloorPlanDepth = levelDepth,
                    Rooms = rooms,
                    RoomAt = roomAt,
                    InteriorWalls = interiorWalls
                });
            }
        }

        /// <summary>
        ///     Template-driven room planning. Reads RequiredRooms + OptionalRooms from the active
        ///     template, applies sizing constraints, adjacency rules, and open-plan merging.
        /// </summary>
        /// <summary>
        ///     Adds any missing intended adjacency rule to the settings asset, in memory, and logs what it
        ///     added. Add-only: an authored rule is never overwritten, so a deliberate hand-edit survives.
        /// </summary>
        /// <remarks>
        ///     In memory rather than persisted: generation must not write to a project asset as a side
        ///     effect of building a prefab. The point is that the layout is placed against the intended
        ///     rules, and that a stale asset reports its drift instead of silently mis-placing rooms.
        /// </remarks>
        private static void MergeIntendedAdjacencyRules(RoomSettings roomSettings)
        {
            if (roomSettings == null || s_adjacencyRulesMerged) return;

            s_adjacencyRulesMerged = true;
            var added = roomSettings.MergeMissingRules(RoomSettings.IntendedRules());
            if (added <= 0)
                return;

            Debug.LogWarning("[HouseGenerator] RoomSettings was missing " + added +
                             " intended adjacency rule(s); they were added IN MEMORY for this run only. " +
                             "Re-import the asset to persist them.");
        }

        private static bool s_adjacencyRulesMerged;

        private static void PlanTemplateRooms(GenerationContext context)
        {
            var template = context.ActiveTemplate;
            if (template == null)
                return;

            // Self-heal a drifted RoomSettings asset before its rules are used to place anything.
            MergeIntendedAdjacencyRules(context.Settings.RoomSettings);

            var plan = context.Plan;

            // Build a flat list of concrete room slots from the template.
            var largeProgram = UsesLargeProgram(template);
            var roomSlots = largeProgram
                ? new List<RoomSlot>()
                : CollectTemplateRoomSlots(template, context.Random, context.Settings.RoomSettings);
            if (!largeProgram && roomSlots.Count == 0)
                return;

            var splitStoreys = !largeProgram && plan.FloorCount > 1 && !plan.SkyscraperMode && UsesStoreySplit(template);
            var useHouseMinima = splitStoreys && UsesHouseProgram(template);
            var slotsByLevel = splitStoreys
                ? SplitSlotsPerStorey(roomSlots, template, plan, context.Settings.RoomSettings)
                : null;

            for (var level = 0; level < plan.FloorCount; level++)
            {
                var levelWidth = plan.SkyscraperMode ? plan.FloorWidths[level] : plan.Width;
                var levelDepth = plan.SkyscraperMode ? plan.FloorDepths[level] : plan.Depth;

                var blockedDoorwayCells = CollectDoorwayBlockedCellsForLevel(
                    plan.StairTransitions,
                    plan.SkipUpperLandingFloors,
                    level,
                    levelWidth,
                    levelDepth);

                var totalCells = levelWidth * levelDepth;
                if (totalCells <= 0)
                    continue;

                var levelSlots = splitStoreys ? slotsByLevel[level] : roomSlots;
                var circulation = splitStoreys
                    ? BuildStoreyCirculationAnchor(plan, level, levelWidth, levelDepth, levelSlots,
                        context.Settings.RoomSettings)
                    : null;

                // large-program dispatch
                var (rooms, roomAt) = largeProgram
                    ? PlaceLargeProgramRooms(context, level, levelWidth, levelDepth, blockedDoorwayCells)
                    : PlaceTemplateRooms(levelSlots, levelWidth, levelDepth, blockedDoorwayCells,
                        context.Settings.RoomSettings, context.Random, plan, level, circulation?.Cells,
                        circulation?.Host, useHouseMinima);

                if (rooms.Count == 0)
                    continue;

                InjectStairwellRooms(context, rooms, roomAt, level, levelWidth, levelDepth);

                if (splitStoreys)
                    ClaimStairFootCellsToCirculation(rooms, roomAt, plan.StairTransitions, level,
                        levelWidth, levelDepth, context.Settings.RoomSettings);

                ClaimBlockedCells(rooms, roomAt, blockedDoorwayCells, levelWidth, levelDepth,
                    context.Settings.RoomSettings);

                var archSpans = new List<ArchSpan>();
                var archRemovedWalls = new List<PlannedInteriorWallSegment>();
                var interiorWalls = PlanInteriorWalls(
                    rooms, roomAt,
                    levelWidth,
                    levelDepth,
                    blockedDoorwayCells,
                    context.Prefabs.Doorway != null,
                    context.Random,
                    context,
                    openPlan: template.PreferOpenPlan,
                    archSpansOut: archSpans,
                    archRemovedOut: archRemovedWalls,
                    level: level);

                RemoveStairwellEntranceWalls(context, interiorWalls, rooms, levelWidth, levelDepth, level);
                if (UsesTowerProgram(template)) // tower dispatch
                    EnsureTowerStaffDoor(rooms, interiorWalls);

                // Open plan is missing walls, not merged rooms: Kitchen and Dining stay real rooms
                // (cells, ceilings, visuals, props) and their dividing walls become spanned arches.
                context.Plan.FloorRoomPlans.Add(new FloorRoomPlan
                {
                    Level = level,
                    FloorY = LevelFloorSurfaceY(level),
                    FloorPlanWidth = levelWidth,
                    FloorPlanDepth = levelDepth,
                    Rooms = rooms,
                    RoomAt = roomAt,
                    InteriorWalls = interiorWalls,
                    ArchSpans = archSpans,
                    ArchRemovedWalls = archRemovedWalls
                });
            }
        }

        /// <summary>
        ///     Builds a concrete list of room slots from the template's RequiredRooms and
        ///     OptionalRooms. Each slot carries sizing constraints and a target floor percentage.
        ///     Optional rooms may be randomly excluded; required rooms are always included.
        /// </summary>
        private static void AddSlotEntries(RoomTemplateEntry entry,
            List<RoomSlot> slots, GenerationRandom random, bool allowSkip, RoomSettings roomSettings)
        {
            var count = entry.ResolveCount(new System.Random(random.RangeExclusive(1, int.MaxValue)));
            if (allowSkip && count <= 0)
                return;
            var cfg = roomSettings != null ? roomSettings.GetConfig(entry.RoomType) : RoomTypeConfig.DefaultFor(entry.RoomType);
            var pct = ResolvePctFromConfig(cfg, random);
            for (var i = 0; i < count; i++)
                slots.Add(new RoomSlot(entry.RoomType, pct));
        }

        private static int ResolvePctFromConfig(RoomTypeConfig cfg, GenerationRandom random)
        {
            var min = Mathf.Max(0, cfg.FloorPercentageMin);
            var max = Mathf.Max(min, cfg.FloorPercentageMax);
            if (min >= max) return min;
            return min + new System.Random(random.RangeExclusive(1, int.MaxValue)).Next(0, max - min + 1);
        }

        private static List<RoomSlot> CollectTemplateRoomSlots(
            ResidentialHouseTemplate template,
            GenerationRandom random,
            RoomSettings roomSettings)
        {
            var slots = new List<RoomSlot>();

            foreach (var entry in template.RequiredRooms)
                AddSlotEntries(entry, slots, random, allowSkip: false, roomSettings);

            foreach (var entry in template.OptionalRooms)
                AddSlotEntries(entry, slots, random, allowSkip: true, roomSettings);

            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Template '{template.DisplayName}': collected {slots.Count} room slot(s) " +
                      $"(required={template.RequiredRooms.Length}, optional={template.OptionalRooms.Length}).");
            return slots;
        }

        /// <summary>
        ///     Places template room slots into a grid using percentage-based allocation.
        ///     Each room's FloorPercentage determines its share of the total available area.
        ///     Rooms are placed smallest-first, then expanded to fill the grid completely.
        /// </summary>
        private static (List<RoomRegion> regions, int[,] roomAt) PlaceTemplateRooms(
            List<RoomSlot> slots,
            int gridWidth,
            int gridDepth,
            HashSet<Vector2Int> blockedCells,
            RoomSettings roomSettings,
            GenerationRandom random,
            GenerationPlan plan,
            int level = 0,
            List<(int ix, int iz)> circulationCells = null,
            RoomType? circulationHost = null,
            bool useHouseMinima = false)
        {
            var regions = new List<RoomRegion>();
            if (slots.Count == 0 || gridWidth <= 0 || gridDepth <= 0)
                return (regions, null);

            var occupied = new bool[gridWidth, gridDepth];
            var blockedInBounds = 0;
            foreach (var blocked in blockedCells)
                if (blocked.x >= 0 && blocked.x < gridWidth && blocked.y >= 0 && blocked.y < gridDepth)
                {
                    occupied[blocked.x, blocked.y] = true;
                    blockedInBounds++;
                }

            var availableCells = gridWidth * gridDepth - blockedInBounds
                                 - SeedCutoutCells(plan, level, occupied, gridWidth, gridDepth); // cutout

            // Open plan is applied AFTER placement, by dropping the walls between open-plan rooms
            // (SuppressOpenPlanWalls). It used to be applied here by merging their slots, which
            // deleted the Kitchen and Dining rooms outright — so neither had ceiling cells, a room
            // visual or props, and the floor read as one oversized LivingRoom.
            var ordered = new List<RoomSlot>(slots);

            var roomTargets = ComputeRoomTargets(ordered, availableCells, roomSettings, useHouseMinima);

            var placedIndices = PlaceRoomSlots(regions, ordered, roomTargets, occupied, gridWidth, gridDepth,
                roomSettings, FrontDoorCellsForLevel(plan, level, gridWidth, gridDepth),
                circulationCells, circulationHost, level, useHouseMinima);

            var ctx = new RoomFloodFillContext(regions, placedIndices, roomTargets, occupied, (gridWidth, gridDepth), random);
            FloodFillRemaining(ctx);
            FillOrphanedCells(ctx);

            // Rebuild bounding boxes from cell ownership so room shapes match actual cell assignments.
            RebuildRegionsFromCells(ctx);

            // Square-only: clamp each region to its smaller dimension after flood-fill expansion.
            // Restored after removing it made every room's shape change at once and the reports got
            // worse, not better. The "unowned cells" that justified removing it were a measurement
            // error on my side: the partitioner tiles the footprint exactly.
            MakeRegionsSquare(ctx.Regions, gridWidth, gridDepth, roomSettings, useHouseMinima);

            ClampRegionsToGrid(regions, gridWidth, gridDepth);

            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] PlaceTemplateRooms: grid={gridWidth}x{gridDepth}, slots={slots.Count}, " +
                      $"availableCells={availableCells}, placed={placedIndices.Count}/{ordered.Count}, regions={regions.Count}.");
            return (regions, ctx.RoomAt);
        }

        /// <summary>
        ///     Converts room slots into a cell budget: every room gets its MINIMUM TILES first, then the
        ///     floor left over is shared out by the slots' percentages.
        /// </summary>
        /// <remarks>
        ///     Percentages alone cannot size a room on a small floor. Measured on a generated 5x3 — six
        ///     rooms on fifteen cells — the bands were unsatisfiable (LivingRoom's 10-40% is 1.5 to 6
        ///     cells) and the result was a LivingRoom of one cell beside a Bedroom of nine. A room's
        ///     viability is absolute, not a share, so the minimum is honoured first and the percentage
        ///     only decides how the surplus is split. The old body also never read FloorPercentageMin or
        ///     FloorPercentageMax at all; it renormalised the slots and allocated proportionally.
        ///
        ///     When the minima cannot fit the floor the plan is infeasible. Rather than hand out rooms
        ///     that cannot exist, the minima are scaled down to fit and the shortfall is logged.
        /// </remarks>
        private static int[] ComputeRoomTargets(List<RoomSlot> ordered, int availableCells,
            RoomSettings roomSettings, bool useHouseMinima)
        {
            var count = ordered.Count;
            var targets = new int[count];
            if (count == 0) return targets;

            var minima = new int[count];
            var minSum = 0;
            for (var i = 0; i < count; i++)
            {
                minima[i] = useHouseMinima
                    ? EffectiveMinCells(ordered[i].Type, roomSettings)
                    : Mathf.Max(1, roomSettings != null ? roomSettings.MinTilesFor(ordered[i].Type) : 1);
                minSum += minima[i];
            }

            if (minSum >= availableCells)
            {
                var scale = (float)availableCells / minSum;
                ScaleMinimaToFit(ordered, minima, targets, scale, availableCells);

                Debug.LogWarning("[HouseGenerator] " + count + " room(s) want at least " + minSum +
                                 " cells but the floor has " + availableCells +
                                 "; room sizes were scaled down to fit.");
                TrimToFloor(targets, availableCells);
                return targets;
            }

            var surplus = availableCells - minSum;
            var totalPct = 0;
            for (var i = 0; i < count; i++) totalPct += Mathf.Max(0, ordered[i].TargetPct);

            for (var i = 0; i < count; i++)
            {
                var share = totalPct > 0
                    ? Mathf.RoundToInt(surplus * (float)Mathf.Max(0, ordered[i].TargetPct) / totalPct)
                    : surplus / count;
                targets[i] = minima[i] + share;
            }

            TrimToFloor(targets, availableCells);
            ClampToTargetBand(ordered, targets, roomSettings, availableCells, useHouseMinima);
            return targets;
        }

        /// <summary>
        ///     Shrinks every room's minimum to fit an over-subscribed floor, giving the cells up in
        ///     LARGEST-REMAINDER order rather than truncating each one independently.
        /// </summary>
        /// <remarks>
        ///     Truncating each room separately rounded every small room down to 1 and left the leftover
        ///     unallocated. On a 5x3 with six rooms the scale is 15/16 = 0.9375, so a Bathroom and a
        ///     Hallway that each wanted 1.36 cells both came back as 1 — the closet hallway again, reached
        ///     by a different route than the minimum itself. Largest-remainder hands those spare cells to
        ///     the rooms that lost the most in the rounding.
        /// </remarks>
        private static void ScaleMinimaToFit(
            List<RoomSlot> ordered, int[] minima, int[] targets, float scale, int availableCells)
        {
            var remainder = new float[ordered.Count];
            var assigned = 0;

            for (var i = 0; i < ordered.Count; i++)
            {
                var exact = minima[i] * scale;
                targets[i] = Mathf.Max(1, Mathf.FloorToInt(exact));
                remainder[i] = exact - Mathf.Floor(exact);
                assigned += targets[i];
            }

            var leftover = availableCells - assigned;
            while (leftover > 0)
            {
                var best = -1;
                for (var i = 0; i < remainder.Length; i++)
                    if (best < 0 || remainder[i] > remainder[best])
                        best = i;

                if (best < 0 || remainder[best] <= 0f) break;
                targets[best]++;
                remainder[best] = 0f;
                leftover--;
            }
        }

        /// <summary>
        ///     Raises any room below its authored <c>FloorPercentageMin</c> of the floor, taking the cells
        ///     from rooms that are above their own <c>FloorPercentageMax</c> and above their minimum.
        /// </summary>
        /// <remarks>
        ///     The percentage band was previously unreachable on a tight floor: percentages only ever
        ///     distributed the SURPLUS after every minimum, so a room authored at 25% of the floor received
        ///     25% of 5 cells. Measured on a 5x3, the Hallway's authored 5-10% band is 0.75-1.5 cells, so
        ///     the band alone still cannot express "a hallway must be a distributor" — that is what
        ///     <c>MinTiles</c> is for. This clamp is what stops the opposite failure, a room sitting far
        ///     BELOW its authored floor share while another sits above its ceiling.
        /// </remarks>
        private static void ClampToTargetBand(
            List<RoomSlot> ordered, int[] targets, RoomSettings roomSettings, int availableCells,
            bool useHouseMinima)
        {
            if (roomSettings == null) return;

            for (var pass = 0; pass < ordered.Count; pass++)
            {
                var deficit = 0;
                var deficitRoom = -1;

                for (var i = 0; i < ordered.Count; i++)
                {
                    var minPct = roomSettings.GetConfig(ordered[i].Type).FloorPercentageMin;
                    if (minPct <= 0) continue;

                    var wanted = Mathf.CeilToInt(availableCells * minPct / 100f);
                    var floor = useHouseMinima
                        ? EffectiveMinCells(ordered[i].Type, roomSettings)
                        : roomSettings.MinTilesFor(ordered[i].Type);
                    if (wanted <= Mathf.Max(floor, targets[i])) continue;

                    deficit = wanted - Mathf.Max(floor, targets[i]);
                    deficitRoom = i;
                    break;
                }

                if (deficitRoom < 0) break;

                var taken = TakeFromRoomsAboveCeiling(ordered, targets, roomSettings, deficitRoom, deficit,
                    availableCells, useHouseMinima);
                if (taken == 0) break;

                targets[deficitRoom] += taken;
            }
        }

        /// <summary>
        ///     Moves up to <paramref name="wanted"/> cells out of rooms sitting above their own
        ///     <c>FloorPercentageMax</c>, never taking a room below its own minimum. Returns cells taken.
        /// </summary>
        private static int TakeFromRoomsAboveCeiling(
            List<RoomSlot> ordered, int[] targets, RoomSettings roomSettings,
            int receiver, int wanted, int availableCells, bool useHouseMinima)
        {
            var taken = 0;
            for (var i = 0; i < ordered.Count && taken < wanted; i++)
            {
                if (i == receiver) continue;

                var maxPct = roomSettings.GetConfig(ordered[i].Type).FloorPercentageMax;
                if (maxPct <= 0 || maxPct >= 100) continue;

                var ceiling = availableCells * maxPct / 100f;
                var floor = useHouseMinima
                    ? EffectiveMinCells(ordered[i].Type, roomSettings)
                    : Mathf.Max(1, roomSettings.MinTilesFor(ordered[i].Type));
                var spare = Mathf.Min(targets[i] - floor, Mathf.FloorToInt(targets[i] - ceiling));
                if (spare <= 0) continue;

                var give = Mathf.Min(spare, wanted - taken);
                targets[i] -= give;
                taken += give;
            }

            return taken;
        }

        /// <summary>Nudges single cells between rooms so the targets sum to exactly the floor.</summary>
        private static void TrimToFloor(int[] targets, int availableCells)
        {
            var sum = 0;
            for (var i = 0; i < targets.Length; i++) sum += targets[i];

            var guard = 0;
            while (sum > availableCells && guard++ < availableCells * 2)
            {
                var biggest = 0;
                for (var i = 1; i < targets.Length; i++)
                    if (targets[i] > targets[biggest]) biggest = i;
                if (targets[biggest] <= 1) break;
                targets[biggest]--;
                sum--;
            }

            guard = 0;
            while (sum < availableCells && guard++ < availableCells * 2)
            {
                var smallest = 0;
                for (var i = 1; i < targets.Length; i++)
                    if (targets[i] < targets[smallest]) smallest = i;
                targets[smallest]++;
                sum++;
            }
        }

        /// <summary>
        ///     Places each room's seed rectangle, choosing WHERE by the room rules rather than by the first
        ///     free gap.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     The old body took the first free rectangle in scan order, which is why the 5x3 hallway ended
        ///     up wherever a gap happened to be and the front door opened into the Dining room. Two rules
        ///     are now HARD — the front-door room must cover the cell the door faces, and a private room
        ///     must own at least one footprint-edge cell — with a logged relax-and-continue when the grid
        ///     cannot satisfy them, and the authored adjacency rules score every remaining candidate.
        ///     </para>
        ///     <para>
        ///     No silent degradation: a rule that cannot be met writes a line to the plan ledger, so the
        ///     next report says which rule gave way rather than leaving it to be inferred.
        ///     </para>
        /// </remarks>
        private static List<int> PlaceRoomSlots(
            List<RoomRegion> regions,
            List<RoomSlot> ordered,
            int[] roomTargets,
            bool[,] occupied,
            int gridWidth,
            int gridDepth,
            RoomSettings roomSettings = null,
            HashSet<(int ix, int iz)> frontDoorCells = null,
            List<(int ix, int iz)> circulationCells = null,
            RoomType? circulationHost = null,
            int level = 0,
            bool useHouseMinima = false)
        {
            var placeOrder = new List<int>();
            for (var i = 0; i < ordered.Count; i++)
                placeOrder.Add(i);
            // Largest target first. A big room needs a big CONTIGUOUS rectangle, while a 1-cell
            // bathroom or hallway fits in any leftover gap. Placing smallest-first meant the largest
            // room was placed last, by which point the floor was fragmented, so TryPlaceRect failed
            // and it took the 1x1 fallback below — leaving the biggest room in the house at one cell.
            // ONE comparator, not two chained sorts: List.Sort is not stable, so a second sort would
            // discard the area ordering entirely. Front-door hosts are placed first (so the anchor has not
            // already been eaten by a larger room), then largest target first as before.
            //
            // The host preference is a preference and not a reservation: the door is chosen AFTER the rooms,
            // because the picker has to know which cells face a blocking room. At placement time the door is
            // a target, and the plan ledger verdicts whether it was met.
            var hasCirculationAnchor = circulationCells != null && circulationCells.Count > 0;
            var hostFirst = (frontDoorCells != null && frontDoorCells.Count > 0 || hasCirculationAnchor)
                && roomSettings != null;
            placeOrder.Sort((a, b) =>
            {
                if (hostFirst)
                {
                    var aHosts = roomSettings.CanHostFrontDoor(ordered[a].Type)
                                 || IsCirculationHost(ordered[a].Type, circulationHost);
                    var bHosts = roomSettings.CanHostFrontDoor(ordered[b].Type)
                                 || IsCirculationHost(ordered[b].Type, circulationHost);
                    if (aHosts != bHosts) return aHosts ? -1 : 1;
                }

                return roomTargets[b].CompareTo(roomTargets[a]);
            });

            var placedIndices = new List<int>();
            var placedRooms = new List<RoomSlot>();
            var anchored = frontDoorCells == null || frontDoorCells.Count == 0;
            var circulationAnchored = !hasCirculationAnchor || !circulationHost.HasValue;

            // Which room owns each seed rectangle, so adjacency can be tested against real neighbouring
            // cells. Built here rather than read from the plan grid, which does not exist until after this
            // method returns.
            var ownerOfCell = new int[gridWidth, gridDepth];
            for (var x = 0; x < gridWidth; x++)
                for (var z = 0; z < gridDepth; z++)
                    ownerOfCell[x, z] = -1;

            foreach (var idx in placeOrder)
            {
                var slot = ordered[idx];
                var targetArea = roomTargets[idx];
                var minSide = roomSettings != null ? roomSettings.MinTileSideFor(slot.Type) : 1;
                var dim = useHouseMinima
                    ? HouseSeedDim(slot.Type, gridWidth, gridDepth, roomSettings)
                    : BestRectForArea(targetArea, gridWidth, gridDepth, minSide);
                if (!circulationAnchored && IsCirculationHost(slot.Type, circulationHost))
                    dim = ChooseCirculationHostDim(dim, occupied, circulationCells, gridWidth, gridDepth);

                var origin = useHouseMinima
                    ? ChooseHouseSeedOrigin(slot, dim, occupied, gridWidth, gridDepth,
                        roomSettings, placedRooms, frontDoorCells, ownerOfCell,
                        circulationCells, circulationHost, ref anchored, ref circulationAnchored, out dim)
                    : ChooseSeedOrigin(slot, dim, occupied, gridWidth, gridDepth,
                        roomSettings, placedRooms, frontDoorCells, ownerOfCell,
                        circulationCells, circulationHost, ref anchored, ref circulationAnchored);

                var originX = origin.x;
                var originZ = origin.y;

                var usedFallback = originX < 0;
                if (ShouldDropHouseRoom(useHouseMinima, slot.Type, level, idx, ordered, origin, dim))
                    continue;
                if (usedFallback && !TryPlaceRect(occupied, gridWidth, gridDepth, 1, 1, out originX, out originZ))
                    continue;

                // The fallback only proved one cell free, so it seeds one cell; the flood fill grows it from there.
                var rw = usedFallback ? 1 : Mathf.Min(dim.w, gridWidth - originX);
                var rd = usedFallback ? 1 : Mathf.Min(dim.d, gridDepth - originZ);
                if (rw <= 0 || rd <= 0)
                {
                    rw = 1;
                    rd = 1;
                }

                MarkRectOccupied(occupied, originX, originZ, rw, rd);
                regions.Add(new RoomRegion(originX, originZ, originX + rw, originZ + rd,
                    slot.Type.ToString(), slot.Type));
                placedIndices.Add(idx);

                var roomIndex = placedRooms.Count;
                placedRooms.Add(slot);
                for (var x = originX; x < originX + rw; x++)
                    for (var z = originZ; z < originZ + rd; z++)
                        ownerOfCell[x, z] = roomIndex;
            }

            return placedIndices;
        }

        /// <summary>
        ///     Picks the best free origin for a room's seed rectangle, honouring the hard rules first and
        ///     the authored adjacency rules second. Returns (-1,-1) when nothing is free.
        /// </summary>
        private static Vector2Int ChooseSeedOrigin(
            RoomSlot slot,
            (int w, int d) dim,
            bool[,] occupied,
            int gridWidth,
            int gridDepth,
            RoomSettings roomSettings,
            List<RoomSlot> placedRooms,
            HashSet<(int ix, int iz)> frontDoorCells,
            int[,] ownerOfCell,
            List<(int ix, int iz)> circulationCells,
            RoomType? circulationHost,
            ref bool anchored,
            ref bool circulationAnchored)
        {
            // Circulation is attempted first when this slot is the chosen host. The host picker leaves
            // another front-door host on the floor, so this does not replace the level-0 door anchor.
            if (!circulationAnchored && IsCirculationHost(slot.Type, circulationHost))
            {
                var circulationOrigin = TryPlaceCirculationAnchor(
                    occupied, circulationCells, dim, gridWidth, gridDepth);
                if (circulationOrigin.x >= 0)
                {
                    circulationAnchored = true;
                    return circulationOrigin;
                }

                circulationAnchored = true;
                HousePlanLedger.NoteRuleGaveWay("stairCirculationAnchor", slot.Type.ToString());
            }

            // The front-door room is placed first onto the door's own cell. If that cell's rectangle does
            // not fit, the anchor is released for the rest of the floor and the fact is recorded.
            if (!anchored && roomSettings != null && roomSettings.CanHostFrontDoor(slot.Type))
            {
                var anchoredOrigin = TryPlaceAnchoredRoom(occupied, frontDoorCells, dim, gridWidth, gridDepth);
                if (anchoredOrigin.x >= 0)
                {
                    anchored = true;
                    return anchoredOrigin;
                }

                anchored = true;
                HousePlanLedger.NoteRuleGaveWay("frontDoorAnchor", slot.Type.ToString());
            }

            var best = new Vector2Int(-1, -1);
            var bestScore = int.MinValue;

            for (var ix = 0; ix <= gridWidth - dim.w; ix++)
            for (var iz = 0; iz <= gridDepth - dim.d; iz++)
            {
                if (!IsRectFree(occupied, ix, iz, dim.w, dim.d, gridWidth, gridDepth)) continue;
                if (roomSettings != null && roomSettings.NeedsExternalWall(slot.Type) &&
                    !RectTouchesEdge(ix, iz, dim.w, dim.d, gridWidth, gridDepth))
                    continue;

                var score = ScoreCandidate(slot, ix, iz, dim.w, dim.d, ownerOfCell, placedRooms, roomSettings);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new Vector2Int(ix, iz);
                }
            }

            if (best.x >= 0) return best;

            // The external-wall rule admitted nothing: relax it, record it, and take the best free origin.
            if (roomSettings != null && roomSettings.NeedsExternalWall(slot.Type))
            {
                HousePlanLedger.NoteRuleGaveWay("externalWall", slot.Type.ToString());
                for (var ix = 0; ix <= gridWidth - dim.w; ix++)
                for (var iz = 0; iz <= gridDepth - dim.d; iz++)
                    if (IsRectFree(occupied, ix, iz, dim.w, dim.d, gridWidth, gridDepth))
                        return new Vector2Int(ix, iz);
            }

            return new Vector2Int(-1, -1);
        }

        /// <summary>
        ///     Places a seed rectangle so that it COVERS one of the cells the front door faces, which is what
        ///     makes "the front door opens into the hallway" true rather than merely likely.
        /// </summary>
        private static Vector2Int TryPlaceAnchoredRoom(
            bool[,] occupied, HashSet<(int ix, int iz)> frontDoorCells,
            (int w, int d) dim, int gridWidth, int gridDepth)
        {
            foreach (var cell in frontDoorCells)
            {
                for (var ox = 0; ox < dim.w; ox++)
                for (var oz = 0; oz < dim.d; oz++)
                {
                    var ix = cell.ix - ox;
                    var iz = cell.iz - oz;
                    if (ix < 0 || iz < 0 || ix + dim.w > gridWidth || iz + dim.d > gridDepth) continue;
                    if (IsRectFree(occupied, ix, iz, dim.w, dim.d, gridWidth, gridDepth))
                        return new Vector2Int(ix, iz);
                }
            }

            return new Vector2Int(-1, -1);
        }

        private static bool RectTouchesEdge(int ix, int iz, int w, int d, int gridWidth, int gridDepth) =>
            ix == 0 || iz == 0 || ix + w == gridWidth || iz + d == gridDepth;

        /// <summary>
        ///     Scores a candidate origin by the authored adjacency rules tested against the cells the
        ///     candidate rectangle would actually TOUCH.
        /// </summary>
        /// <remarks>
        ///     The test is cell-level, not rule-level. An earlier version added a score merely because a
        ///     rule existed between two types both present in the plan, which is true for every candidate
        ///     and therefore ranked nothing. To be adjacent, the candidate must share an edge with a cell
        ///     already owned by a room of the required type.
        /// </remarks>
        private static int ScoreCandidate(
            RoomSlot slot,
            int ix, int iz, int w, int d,
            int[,] ownerOfCell,
            List<RoomSlot> placedRooms,
            RoomSettings roomSettings)
        {
            if (roomSettings?.AdjacencyRules == null || placedRooms.Count == 0) return 0;

            var score = 0;
            foreach (var rule in roomSettings.AdjacencyRules)
            {
                var other = OtherEndOf(rule, slot.Type);
                if (other == null) continue;

                var touches = RectTouchesRoomType(ix, iz, w, d, ownerOfCell, placedRooms, other.Value,
                    roomSettings);
                if (!touches) continue;

                switch (rule.Adjacency)
                {
                    case AdjacencyType.Required: score += 100; break;
                    case AdjacencyType.Preferred: score += 10; break;
                    case AdjacencyType.Avoid: score -= 1000; break;
                }
            }

            return score;
        }

        /// <summary>True when any edge of the rectangle touches a cell owned by the given room type.</summary>
        private static bool RectTouchesRoomType(
            int ix, int iz, int w, int d, int[,] ownerOfCell,
            List<RoomSlot> placedRooms, RoomType type, RoomSettings roomSettings)
        {
            var gridW = ownerOfCell.GetLength(0);
            var gridD = ownerOfCell.GetLength(1);

            for (var x = ix; x < ix + w; x++)
                if (TouchesTypeAt(ownerOfCell, placedRooms, x, iz - 1, gridW, gridD, type, roomSettings) ||
                    TouchesTypeAt(ownerOfCell, placedRooms, x, iz + d, gridW, gridD, type, roomSettings))
                    return true;

            for (var z = iz; z < iz + d; z++)
                if (TouchesTypeAt(ownerOfCell, placedRooms, ix - 1, z, gridW, gridD, type, roomSettings) ||
                    TouchesTypeAt(ownerOfCell, placedRooms, ix + w, z, gridW, gridD, type, roomSettings))
                    return true;

            return false;
        }

        private static bool TouchesTypeAt(
            int[,] ownerOfCell, List<RoomSlot> placedRooms,
            int x, int z, int gridW, int gridD, RoomType type, RoomSettings roomSettings)
        {
            if (x < 0 || z < 0 || x >= gridW || z >= gridD) return false;

            var owner = ownerOfCell[x, z];
            if (owner < 0 || owner >= placedRooms.Count) return false;

            return placedRooms[owner].Type == type;
        }

        /// <summary>The far end of an adjacency rule when one end is <paramref name="type"/>, else null.</summary>
        private static RoomType? OtherEndOf(RoomAdjacencyRule rule, RoomType type)
        {
            if (rule.RoomA == type) return rule.RoomB;
            if (rule.RoomB == type) return rule.RoomA;
            return null;
        }

        /// <summary>
        ///     The interior cells the ground-floor front doors open onto, as a set for the placer.
        /// </summary>
        /// <remarks>
        ///     Empty for every level above ground, and empty when the doors have not been chosen yet — the
        ///     template path plans rooms BEFORE its doors, because the door picker needs to know which cells
        ///     face a blocking room. The placer therefore treats these as a target rather than a fact, and
        ///     the plan ledger's req2 verdict reports whether it was met.
        /// </remarks>
        private static HashSet<(int ix, int iz)> FrontDoorCellsForLevel(GenerationPlan plan, int level,
            int gridWidth, int gridDepth) // cutout: mask-aware candidate cells
        {
            if (level != 0) return EmptyCellSet;

            return HousePlanLedger.CandidateFrontDoorCells(plan, gridWidth, gridDepth);
        }

        private static readonly HashSet<(int ix, int iz)> EmptyCellSet = new();

        private static void ClampRegionsToGrid(List<RoomRegion> regions, int gridWidth, int gridDepth)
        {
            for (var i = 0; i < regions.Count; i++)
            {
                var r = regions[i];
                var clampedIx0 = Mathf.Clamp(r.Ix0, 0, gridWidth);
                var clampedIz0 = Mathf.Clamp(r.Iz0, 0, gridDepth);
                var clampedIx1 = Mathf.Clamp(r.Ix1, clampedIx0, gridWidth);
                var clampedIz1 = Mathf.Clamp(r.Iz1, clampedIz0, gridDepth);
                if (clampedIx0 != r.Ix0 || clampedIz0 != r.Iz0 || clampedIx1 != r.Ix1 || clampedIz1 != r.Iz1)
                    regions[i] = new RoomRegion(clampedIx0, clampedIz0, clampedIx1, clampedIz1, r.Name, r.RoomType);
            }
        }

        /// <summary>
        ///     The tightest w×d rectangle that holds <paramref name="targetArea"/> cells, preferring a shape
        ///     with no one-cell side and tie-broken toward the grid's own aspect ratio.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This used to return ceil(sqrt(area)) SQUARED — always at least the target, often far
        ///     more, and blind to the grid's shape: 3 gave 4, 5 gave 9, 8 gave 9. Those oversized
        ///     seeds ate the floor, so whichever room was placed last fell back to a single cell.
        ///     Measured, with targets that were all correct: LivingRoom targets of 4, 6, 7 and 8 on
        ///     5x3, 4x5, 4x6 and 6x5 landed on 1, 1, 2 and 4 cells.
        ///     </para>
        ///     <para>
        ///     A 1 x N strip is penalised for the same reason, and MEASURED on a generated 5x5 it was not
        ///     enough on its own: the LivingRoom still came out <c>1 x 5</c>, because a strip and a block of
        ///     the same area tie and the strip won the aspect tie-break. <paramref name="minSide"/> is
        ///     therefore a HARD filter — every candidate with a side below it is rejected outright, so a
        ///     block is found even when that costs an extra cell of area. The extra cell is the price of the
        ///     room having corners at all, and corners are what let a boundary be two edges wide and keep a
        ///     wall beside its door.
        ///     </para>
        ///     <para>
        ///     <paramref name="minSide"/> is 1 for a hallway: a corridor is the one shape where a
        ///     single-cell width is correct.
        ///     </para>
        /// </remarks>
        private static (int w, int d) BestRectForArea(int targetArea, int gridW, int gridD, int minSide = 1)
        {
            targetArea = Mathf.Max(1, targetArea);
            minSide = Mathf.Clamp(minSide, 1, Mathf.Min(gridW, gridD));

            var bestW = 0;
            var bestD = 0;
            var bestArea = int.MaxValue;
            var bestIsStrip = true;
            var bestSkew = int.MaxValue;
            var bestMaxSide = int.MaxValue;

            for (var w = 1; w <= gridW; w++)
            {
                var d = Mathf.CeilToInt((float)targetArea / w);
                if (d < 1 || d > gridD) continue;
                if (w < minSide || d < minSide) continue;

                var area = w * d;
                var isStrip = w == 1 || d == 1;
                var skew = Mathf.Abs(w * gridD - d * gridW);
                var maxSide = Mathf.Max(w, d);

                var better = bestW == 0
                             || area < bestArea
                             || (area == bestArea && bestIsStrip && !isStrip)
                             || (area == bestArea && bestIsStrip == isStrip && skew < bestSkew)
                             || (area == bestArea && bestIsStrip == isStrip && skew == bestSkew &&
                                 maxSide < bestMaxSide);

                if (!better) continue;

                bestArea = area;
                bestIsStrip = isStrip;
                bestSkew = skew;
                bestMaxSide = maxSide;
                bestW = w;
                bestD = d;
            }

            // Nothing satisfied the minimum side: fall back to the unconstrained best, so a room is never
            // dropped for being on a narrow grid. Callers report this through the ledger.
            if (bestW == 0) return BestRectForArea(targetArea, gridW, gridD, minSide: 1);

            return (bestW, bestD);
        }

        /// <summary>
        ///     Flood-fills remaining free cells by assigning each to the adjacent room
        ///     that still has remaining capacity versus its percentage-derived target area.
        ///     Also respects per-room max dimension constraints.
        /// </summary>
        private sealed class RoomFloodFillContext
        {
            internal readonly List<RoomRegion> Regions;
            internal readonly int[] RoomTargets;
            internal readonly bool[,] Occupied;
            internal readonly GenerationRandom Random;
            internal readonly Dictionary<int, int> RoomOfIdx;
            /// <summary>Per-cell room ownership: -1 = unowned, otherwise the region index.</summary>
            internal readonly int[,] RoomAt;

            /// <summary>Cells each region actually owns — NOT its rectangle's area.</summary>
            /// <remarks>
            ///     A region is stored as the bounding box of everything it has claimed, so a room holding
            ///     a non-rectangular set reports an area far larger than it owns. Capacity was tested
            ///     against that box area, which cut rooms off early — a LivingRoom could measure "full" at
            ///     one cell — and left the remainder to the orphan pass. This count is the honest size.
            /// </remarks>
            internal readonly int[] RoomCells;

            internal int GridW => _gridSize.w;
            internal int GridD => _gridSize.d;
            private readonly (int w, int d) _gridSize;

            internal RoomFloodFillContext(
                List<RoomRegion> regions, List<int> placedIndices,
                int[] roomTargets, bool[,] occupied, (int w, int d) gridSize, GenerationRandom random)
            {
                Regions = regions;
                RoomTargets = roomTargets;
                Occupied = occupied;
                _gridSize = gridSize;
                Random = random;
                RoomOfIdx = new Dictionary<int, int>();
                RoomAt = new int[gridSize.w, gridSize.d];
                for (var ix = 0; ix < gridSize.w; ix++)
                    for (var iz = 0; iz < gridSize.d; iz++)
                        RoomAt[ix, iz] = -1;
                for (var i = 0; i < placedIndices.Count; i++)
                    RoomOfIdx[placedIndices[i]] = i;
                // Fill RoomAt from initial region placements
                for (var ri = 0; ri < regions.Count; ri++)
                {
                    var r = regions[ri];
                    for (var ix = r.Ix0; ix < r.Ix1; ix++)
                        for (var iz = r.Iz0; iz < r.Iz1; iz++)
                            if (ix < gridSize.w && iz < gridSize.d)
                                RoomAt[ix, iz] = ri;
                }

                // Cell counts are derived from RoomAt so the two can never disagree.
                RoomCells = new int[regions.Count];
                for (var ix = 0; ix < gridSize.w; ix++)
                    for (var iz = 0; iz < gridSize.d; iz++)
                    {
                        var owner = RoomAt[ix, iz];
                        if (owner >= 0 && owner < RoomCells.Length)
                            RoomCells[owner]++;
                    }
            }
        }

        private static void FloodFillRemaining(RoomFloodFillContext ctx)
        {
            var changed = true;
            var maxIterations = ctx.GridW * ctx.GridD * 2;
            var iterations = 0;
            while (changed && iterations++ < maxIterations)
            {
                changed = false;
                for (var ix = 0; ix < ctx.GridW; ix++)
                {
                    for (var iz = 0; iz < ctx.GridD; iz++)
                    {
                        if (TryFloodFillCell(ctx, ix, iz))
                            changed = true;
                    }
                }
            }
        }

        private static bool TryFloodFillCell(RoomFloodFillContext ctx, int ix, int iz)
        {
            if (ctx.Occupied[ix, iz]) return false;

            var neighbors = FindNeighboringRooms(ctx, ix, iz);
            if (neighbors.Count == 0) return false;

            var bestRi = PickBestNeighbor(ctx, neighbors);
            if (bestRi < 0) return false;

            return TryExpandRoom(ctx, ix, iz, bestRi);
        }

        private static List<int> FindNeighboringRooms(RoomFloodFillContext ctx, int ix, int iz)
        {
            var neighbors = new List<int>();
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var nx = ix + dx;
                var nz = iz + dz;
                if (nx < 0 || nx >= ctx.GridW || nz < 0 || nz >= ctx.GridD) continue;
                if (!ctx.Occupied[nx, nz]) continue;
                // The cell's real owner. Bounding boxes overlap once rooms have grown, and picking by box splits rooms.
                var ri = ctx.RoomAt[nx, nz];
                if (ri >= 0 && !neighbors.Contains(ri))
                    neighbors.Add(ri);
            }
            return neighbors;
        }

        private static int PickBestNeighbor(RoomFloodFillContext ctx, List<int> neighbors)
        {
            var bestRi = -1;
            var bestCap = -1;
            Shuffle(neighbors, ctx.Random);
            foreach (var ri in neighbors)
            {
                var slotIdx = ResolveSlotIndex(ctx, ri);
                if (slotIdx < 0) continue;

                var r = ctx.Regions[ri];
                var curArea = ctx.RoomCells[ri];
                var cap = ctx.RoomTargets[slotIdx] - curArea;
                if (cap > bestCap)
                {
                    bestCap = cap;
                    bestRi = ri;
                }
            }
            return bestCap > 0 ? bestRi : -1;
        }

        private static int ResolveSlotIndex(RoomFloodFillContext ctx, int regionIndex)
        {
            foreach (var kv in ctx.RoomOfIdx)
                if (kv.Value == regionIndex)
                    return kv.Key;
            return -1;
        }

        private static bool TryExpandRoom(RoomFloodFillContext ctx, int ix, int iz, int bestRi)
        {
            var bestR = ctx.Regions[bestRi];
            var newIx0 = Mathf.Max(0, Mathf.Min(bestR.Ix0, ix));
            var newIz0 = Mathf.Max(0, Mathf.Min(bestR.Iz0, iz));
            var newIx1 = Mathf.Min(ctx.GridW, Mathf.Max(bestR.Ix1, ix + 1));
            var newIz1 = Mathf.Min(ctx.GridD, Mathf.Max(bestR.Iz1, iz + 1));

            ctx.Regions[bestRi] = new RoomRegion(newIx0, newIz0, newIx1, newIz1, bestR.Name, bestR.RoomType);
            ctx.Occupied[ix, iz] = true;
            ctx.RoomAt[ix, iz] = bestRi;
            ctx.RoomCells[bestRi]++;
            return true;
        }

        /// <summary>
        ///     Iteratively flood-fills remaining free cells using adjacency only (no long-distance jumps).
        ///     Ignores capacity limits — every cell gets claimed. Keeps rooms contiguous.
        /// </summary>
        private static void FillOrphanedCells(RoomFloodFillContext ctx)
        {
            var changed = true;
            var maxIterations = ctx.GridW * ctx.GridD * 2;
            var iterations = 0;
            while (changed && iterations++ < maxIterations)
                changed = FillOrphanPass(ctx);

            ForceClaimRemainingCells(ctx);
        }

        private static bool FillOrphanPass(RoomFloodFillContext ctx)
        {
            var changed = false;
            for (var ix = 0; ix < ctx.GridW; ix++)
                for (var iz = 0; iz < ctx.GridD; iz++)
                    if (TryClaimOrphanedCell(ctx, ix, iz))
                        changed = true;
            return changed;
        }

        private static bool TryClaimOrphanedCell(RoomFloodFillContext ctx, int ix, int iz)
        {
            if (ctx.Occupied[ix, iz]) return false;
            var ri = FindAdjacentRoom(ix, iz, ctx);
            if (ri < 0) return false;
            ctx.Occupied[ix, iz] = true;
            ctx.RoomAt[ix, iz] = ri;
            ctx.RoomCells[ri]++;
            return true;
        }

        /// <summary>
        ///     Claims any cell the flood fill left behind, giving it to the best ADJACENT room.
        /// </summary>
        /// <remarks>
        ///     This used to hand every leftover cell to room index 0 regardless of type, adjacency or
        ///     capacity — so one arbitrary room absorbed whatever the fill could not place, which is how a
        ///     hallway ends up larger than the living room it should be smaller than. Adjacency is tried
        ///     first, repeatedly, because a cell whose only neighbours are also unclaimed becomes
        ///     claimable once one of them is taken. Room 0 survives only as the last resort for a cell
        ///     with no owned neighbour anywhere.
        /// </remarks>
        private static void ForceClaimRemainingCells(RoomFloodFillContext ctx)
        {
            if (ctx.Regions.Count == 0) return;

            var guard = ctx.GridW * ctx.GridD;
            while (guard-- > 0 && ClaimAdjacentOrphans(ctx))
            {
                // keep sweeping while each pass still places something
            }

            ClaimUnreachableCells(ctx);
        }

        /// <summary>One sweep: every orphan with an owned neighbour goes to that neighbour.</summary>
        private static bool ClaimAdjacentOrphans(RoomFloodFillContext ctx)
        {
            var changed = false;
            for (var ix = 0; ix < ctx.GridW; ix++)
                for (var iz = 0; iz < ctx.GridD; iz++)
                {
                    if (ctx.Occupied[ix, iz]) continue;
                    var ri = FindAdjacentRoom(ix, iz, ctx);
                    if (ri < 0) continue;

                    ctx.Occupied[ix, iz] = true;
                    ctx.RoomAt[ix, iz] = ri;
                    ctx.RoomCells[ri]++;
                    changed = true;
                }

            return changed;
        }

        /// <summary>Last resort: a cell with no owned neighbour anywhere in the grid.</summary>
        private static void ClaimUnreachableCells(RoomFloodFillContext ctx)
        {
            for (var ix = 0; ix < ctx.GridW; ix++)
                for (var iz = 0; iz < ctx.GridD; iz++)
                {
                    if (ctx.Occupied[ix, iz]) continue;
                    ctx.Occupied[ix, iz] = true;
                    ctx.RoomAt[ix, iz] = 0;
                    ctx.RoomCells[0]++;
                }
        }

        /// <summary>
        ///     Finds the room adjacent to (ix,iz) that has the most remaining capacity.
        ///     Only considers the four cardinal neighbours.
        /// </summary>
        private static int FindAdjacentRoom(int ix, int iz, RoomFloodFillContext ctx)
        {
            var bestRi = -1;
            var bestCap = int.MinValue;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var nx = ix + dx;
                var nz = iz + dz;
                if (nx < 0 || nx >= ctx.GridW || nz < 0 || nz >= ctx.GridD) continue;
                if (!ctx.Occupied[nx, nz]) continue;
                var ri = ctx.RoomAt[nx, nz];
                if (ri < 0) continue;

                // A region that cannot be mapped back to a slot has no target, so it can never be over
                // or under one. Treating its capacity as int.MaxValue made it win EVERY orphan cell
                // ahead of every real room — a runaway that surfaced as one room absorbing a third of
                // the floor (measured: Kitchen 12 of 30 on a 6x5). Skip it, exactly as PickBestNeighbor
                // does; orphans whose only neighbours are unresolvable fall through to the last resort.
                var slotIdx = ResolveSlotIndex(ctx, ri);
                if (slotIdx < 0) continue;

                // Prefer expanding smaller rooms first to balance. Size is the CELL COUNT: the region's
                // rectangle is a bounding box and overstates any room that is not a clean rectangle.
                var remaining = ctx.RoomTargets[slotIdx] - ctx.RoomCells[ri];
                if (remaining > bestCap || (remaining == bestCap && ctx.Random.RangeExclusive(0, 2) == 0))
                {
                    bestCap = remaining;
                    bestRi = ri;
                }
            }
            return bestRi;
        }

        /// <summary>
        ///     Rebuilds <see cref="RoomFloodFillContext.Regions"/> bounding boxes from the per-cell
        ///     ownership grid so room shapes match actual cell assignments.
        /// </summary>
        private static void RebuildRegionsFromCells(RoomFloodFillContext ctx)
        {
            for (var ri = 0; ri < ctx.Regions.Count; ri++)
                RebuildSingleRegion(ctx, ri);
        }

        private static void RebuildSingleRegion(RoomFloodFillContext ctx, int ri)
        {
            var r = ctx.Regions[ri];
            var ix0 = ctx.GridW; var iz0 = ctx.GridD;
            var ix1 = 0; var iz1 = 0;
            var any = false;
            for (var ix = 0; ix < ctx.GridW; ix++)
                for (var iz = 0; iz < ctx.GridD; iz++)
                {
                    if (ctx.RoomAt[ix, iz] != ri) continue;
                    any = true;
                    ix0 = Mathf.Min(ix0, ix);
                    iz0 = Mathf.Min(iz0, iz);
                    ix1 = Mathf.Max(ix1, ix + 1);
                    iz1 = Mathf.Max(iz1, iz + 1);
                }
            if (any)
                ctx.Regions[ri] = new RoomRegion(ix0, iz0, ix1, iz1, r.Name, r.RoomType);
        }

        /// <summary>
        ///     Tries to find a free rectangle of size w×d in the occupancy grid.
        /// </summary>
        private static bool TryPlaceRect(bool[,] occupied, int gridW, int gridD,
            int w, int d, out int px, out int pz)
        {
            px = 0;
            pz = 0;
            if (w <= 0 || d <= 0 || w > gridW || d > gridD)
                return false;

            for (var ix = 0; ix <= gridW - w; ix++)
            {
                for (var iz = 0; iz <= gridD - d; iz++)
                {
                    if (IsRectFree(occupied, ix, iz, w, d, gridW, gridD))
                    {
                        MarkRectOccupied(occupied, ix, iz, w, d);
                        px = ix;
                        pz = iz;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        ///     Greedily expands each placed room into adjacent free cells, respecting
        ///     the per-room max dimension limits.
        /// </summary>
        /// <summary>
        ///     Returns true if the rectangle [ix0,ix0+w) × [iz0,iz0+d) is entirely within
        ///     the grid bounds and has no occupied cells.
        /// </summary>
        private static void MarkRectOccupied(bool[,] occupied, int ix0, int iz0, int w, int d)
        {
            for (var rx = ix0; rx < ix0 + w; rx++)
            {
                for (var rz = iz0; rz < iz0 + d; rz++)
                    occupied[rx, rz] = true;
            }
        }

        private static bool IsRectFree(bool[,] occupied, int ix0, int iz0, int w, int d, int gridW, int gridD)
        {
            if (ix0 < 0 || iz0 < 0 || ix0 + w > gridW || iz0 + d > gridD)
                return false;
            for (var x = ix0; x < ix0 + w; x++)
            {
                for (var z = iz0; z < iz0 + d; z++)
                {
                    if (occupied[x, z])
                        return false;
                }
            }
            return true;
        }

        private static List<RoomRegion> PartitionIntoRooms(int width, int depth, int targetCount,
            GenerationRandom random)
        {
            var regions = new List<RoomRegion>();
            var names = new Queue<string>(s_DefaultRoomNames);
            var clampedTargetCount = Mathf.Clamp(targetCount, 1, width * depth);
            BSPSplitRooms(new BspSplitContext((0, 0), (width, depth), clampedTargetCount, random, regions, names));
            // Square-only: clamp each BSP region to its smaller dimension. Restored after removing it
            // changed every room's shape and made the reported results worse. See FinishFloorRoomPlans
            // for the check that now guards the invariant this crop can break.
            MakeRegionsSquare(regions, width, depth);
            return regions;
        }

        private readonly struct BspSplitContext
        {
            public readonly (int x, int z) Min, Max;
            public int Ix0 => Min.x; public int Iz0 => Min.z;
            public int Ix1 => Max.x; public int Iz1 => Max.z;
            public readonly int Count;
            public readonly GenerationRandom Random;
            public readonly List<RoomRegion> Regions;
            public readonly Queue<string> Names;

            public BspSplitContext((int x, int z) min, (int x, int z) max, int count,
                GenerationRandom random, List<RoomRegion> regions, Queue<string> names)
            {
                Min = min; Max = max;
                Count = count; Random = random; Regions = regions; Names = names;
            }

            public BspSplitContext With(int ix0, int iz0, int ix1, int iz1, int count) =>
                new((ix0, iz0), (ix1, iz1), count, Random, Regions, Names);
        }

        private static void BSPSplitRooms(BspSplitContext ctx)
        {
            var w = ctx.Ix1 - ctx.Ix0;
            var d = ctx.Iz1 - ctx.Iz0;
            if (ctx.Count <= 1 || (w < 2 && d < 2))
            {
                var name = ctx.Names.Count > 0 ? ctx.Names.Dequeue() : $"Room_{ctx.Regions.Count + 1}";

                // Pass the type through. The 5-argument constructor defaults to LivingRoom, which is how
                // every BSP room ended up typed LivingRoom regardless of its name.
                ctx.Regions.Add(new RoomRegion(ctx.Ix0, ctx.Iz0, ctx.Ix1, ctx.Iz1, name,
                    ResolveRoomTypeForName(name)));
                return;
            }

            if (w > 1 && (d <= 1 || w >= d))
            {
                var split = ctx.Ix0 + ctx.Random.RangeExclusive(1, w);
                var leftCount = Mathf.Max(1, ctx.Count / 2);
                BSPSplitRooms(ctx.With(ctx.Ix0, ctx.Iz0, split, ctx.Iz1, leftCount));
                BSPSplitRooms(ctx.With(split, ctx.Iz0, ctx.Ix1, ctx.Iz1, ctx.Count - leftCount));
            }
            else
            {
                var split = ctx.Iz0 + ctx.Random.RangeExclusive(1, d);
                var bottomCount = Mathf.Max(1, ctx.Count / 2);
                BSPSplitRooms(ctx.With(ctx.Ix0, ctx.Iz0, ctx.Ix1, split, bottomCount));
                BSPSplitRooms(ctx.With(ctx.Ix0, split, ctx.Ix1, ctx.Iz1, ctx.Count - bottomCount));
            }
        }

        /// <summary>
        ///     Plans the interior walls for one floor and, when the template is open plan, converts the
        ///     open-plan boundaries into arch spans.
        /// </summary>
        /// <remarks>
        ///     The arch pass lives HERE rather than at each call site so that the ledger records the plan
        ///     the building is actually made from — walls dropped for arches are gone before anything is
        ///     placed, and a ledger written before this pass would attribute an arch boundary to the
        ///     doorway rule. Both call sites (template and legacy) get identical behaviour for free.
        /// </remarks>
        private static List<PlannedInteriorWallSegment> PlanInteriorWalls(
            List<RoomRegion> rooms, int[,] roomAt, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells, bool canUseDoorwayPrefab, GenerationRandom random,
            GenerationContext context = null, bool openPlan = false,
            List<ArchSpan> archSpansOut = null, List<PlannedInteriorWallSegment> archRemovedOut = null,
            int level = -1)
        {
            var cellRoom = BuildCellRoomLookup(rooms, roomAt, width, depth);
            var boundaries = DiscoverRoomBoundaries(cellRoom, width, depth, blockedDoorwayCells);

            // Arch-gate notes belong to this floor, not the previous one.
            HousePlanLedger.ClearNotes();

            // Cells carrying a doorway, recorded as the boundary is assigned. Taken from the PLAN rather
            // than re-derived from placed pieces, which are pulled and butted off their own seam.
            var doorCells = new HashSet<(int ix, int iz)>();
            var archSpans = new List<ArchSpan>();
            var archRemoved = new List<PlannedInteriorWallSegment>();
            var planned = context != null && UsesBankProgram(context.ActiveTemplate)
                ? PlanBankInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                    archSpans, archRemoved) // bank dispatch
                : context != null && UsesGasStationProgram(context.ActiveTemplate)
                ? PlanGasStationInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                    archSpans, archRemoved) // gas-station dispatch
                : context != null && UsesPharmacyProgram(context.ActiveTemplate)
                    ? PlanPharmacyInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // pharmacy dispatch
                : context != null && UsesRestaurantProgram(context.ActiveTemplate)
                    ? PlanRestaurantInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // restaurant dispatch
                : context != null && UsesPostOfficeProgram(context.ActiveTemplate)
                    ? PlanPostOfficeInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // post-office dispatch
                : context != null && UsesSupermarketProgram(context.ActiveTemplate)
                    ? PlanSupermarketInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // supermarket dispatch
                : context != null && UsesGymProgram(context.ActiveTemplate)
                    ? PlanGymInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // gym dispatch
                : context != null && UsesMallProgram(context.ActiveTemplate)
                    ? PlanMallInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // shopping-mall dispatch
                : context != null && UsesGunStoreProgram(context.ActiveTemplate)
                    ? PlanGunStoreInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // gun-store dispatch
                : context != null && UsesHardwareStoreProgram(context.ActiveTemplate)
                    ? PlanHardwareStoreInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // hardware-store dispatch
                : context != null && UsesLibraryProgram(context.ActiveTemplate)
                    ? PlanLibraryInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // library dispatch
                : context != null && UsesChurchProgram(context.ActiveTemplate)
                    ? PlanChurchInteriorWalls(boundaries, rooms, roomAt, width, depth, doorCells,
                        archSpans, archRemoved) // church dispatch
                    : AssignDoorwaysToBoundaries(boundaries, canUseDoorwayPrefab, random, doorCells,
                        rooms, context?.Settings?.RoomSettings);
            if (context != null && UsesLargeProgram(context.ActiveTemplate))
            {
                ApplyLargeProgramDoors(context, level, rooms, roomAt, planned, doorCells); // large-program dispatch
                context.Plan.LargeFixtures[level] = PlaceLargeProgramFixtures(context, level, rooms, roomAt); // large-program dispatch
                context.Plan.LargeLootTags[level] = LargeRoomLootTags(context, level, rooms); // large-program dispatch
            }

            // Record what the planner actually produced — position and axis per piece — so a wall found on
            // the wrong seam in the built prefab can be traced to the plan entry that placed it.
            if (context != null)
                foreach (var kv in boundaries)
                    HousePlanLedger.NoteWallSegments(kv.Key.Item1, kv.Key.Item2, planned);

            var archTilesByPair = new Dictionary<(int a, int b), int>();

            if (openPlan && context != null)
                BuildArchSpans(context, planned, rooms, roomAt, width, depth,
                    context.Settings.RoomSettings, archSpans, archRemoved, archTilesByPair);

            // The arch pass REMOVES walls. Anything it removed that no span actually replaced leaves a hole
            // in a boundary, so put that piece back.
            RestoreWallsNoSpanCovered(planned, archRemoved, archSpans, width, depth);

            // ...and anything that ended up on an edge an arch already spans has to go.
            DropPiecesUnderArches(planned, archSpans, roomAt, width, depth);

            if (archSpansOut != null) archSpansOut.AddRange(archSpans);
            if (archRemovedOut != null) archRemovedOut.AddRange(archRemoved);

            EnsureEveryRoomIsReachable(context, rooms, roomAt, planned, width, depth, random,
                doorCells, canUseDoorwayPrefab, archSpans, level, blockedDoorwayCells);

            Debug.Log("[FinalDiag] " + DescribeFinalPlan(rooms, roomAt, planned, archSpans, width, depth));
            DescribeArchVsWalls(planned, archSpans, width, depth);

            if (context != null)
                HousePlanLedger.RecordFloorPlan(context, rooms, roomAt, width, depth,
                    doorCells, archTilesByPair, planned, archRemoved, archSpans);

            // Cross-check the finished plan against the room grid: every cell edge between two rooms must end
            // up carrying a piece or a span. Enumerated in the GRID's own coordinates, inside the planner that
            // already knows them, so no prefab-to-grid conversion is involved.
            if (context != null)
                HousePlanLedger.NoteUnplannedEdges(rooms, roomAt, width, depth, planned, archSpans);

            // And the same check PER EDGE rather than per room pair. A boundary row reports a count, so a
            // pair with four edges and three pieces reads as healthy while one edge carries nothing — which
            // is how a Bedroom with a missing side survived every check the ledger already ran.
            if (context != null)
                NoteEdgeAccounting(rooms, roomAt, width, depth, planned, archSpans);

            return planned;
        }

        private static Dictionary<Vector2Int, int> BuildCellRoomLookup(List<RoomRegion> rooms,
            int[,] roomAt, int width, int depth)
        {
            var cellRoom = new Dictionary<Vector2Int, int>(width * depth);
            if (roomAt != null && roomAt.GetLength(0) == width && roomAt.GetLength(1) == depth)
                FillCellRoomFromGrid(cellRoom, rooms, roomAt, width, depth);
            else
                FillCellRoomFromBoundingBoxes(cellRoom, rooms);
            return cellRoom;
        }

        private static void FillCellRoomFromGrid(
            Dictionary<Vector2Int, int> cellRoom,
            List<RoomRegion> rooms,
            int[,] roomAt,
            int width,
            int depth)
        {
            for (var ix = 0; ix < width; ix++)
                for (var iz = 0; iz < depth; iz++)
                {
                    var ri = roomAt[ix, iz];
                    if (ri >= 0 && ri < rooms.Count)
                        cellRoom[new Vector2Int(ix, iz)] = ri;
                }
        }

        private static void FillCellRoomFromBoundingBoxes(
            Dictionary<Vector2Int, int> cellRoom,
            List<RoomRegion> rooms)
        {
            for (var r = 0; r < rooms.Count; r++)
                for (var ix = rooms[r].Ix0; ix < rooms[r].Ix1; ix++)
                    for (var iz = rooms[r].Iz0; iz < rooms[r].Iz1; iz++)
                        cellRoom[new Vector2Int(ix, iz)] = r;
        }

        private static Dictionary<(int, int), List<InteriorWallSegment>> DiscoverRoomBoundaries(
            Dictionary<Vector2Int, int> cellRoom,
            int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var boundaries = new Dictionary<(int, int), List<InteriorWallSegment>>();
            for (var ix = 0; ix < width; ix++)
            {
                for (var iz = 0; iz < depth; iz++)
                {
                    if (!cellRoom.TryGetValue(new Vector2Int(ix, iz), out var rA))
                        continue;

                    TryAddEastBoundary(boundaries, cellRoom, ix, iz, rA, width, blockedDoorwayCells);
                    TryAddNorthBoundary(boundaries, cellRoom, ix, iz, rA, depth, blockedDoorwayCells);
                }
            }
            return boundaries;
        }

        private static void TryAddEastBoundary(
            Dictionary<(int, int), List<InteriorWallSegment>> boundaries,
            Dictionary<Vector2Int, int> cellRoom,
            int ix, int iz, int rA, int width,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            if (ix + 1 >= width || !cellRoom.TryGetValue(new Vector2Int(ix + 1, iz), out var rB) || rA == rB)
                return;

            var key = rA < rB ? (rA, rB) : (rB, rA);
            if (!boundaries.TryGetValue(key, out var list))
                boundaries[key] = list = new List<InteriorWallSegment>();

            var allowDoorway = CanPlaceDoorwayBetweenCells(
                new Vector2Int(ix, iz), new Vector2Int(ix + 1, iz), blockedDoorwayCells);

            list.Add(new InteriorWallSegment(
                new WallSegment(
                    new Vector3(ix * CellSize + CellSize * 0.5f, 0f, iz * CellSize),
                    Quaternion.Euler(0f, -90f, 0f)),
                allowDoorway));
        }

        private static void TryAddNorthBoundary(
            Dictionary<(int, int), List<InteriorWallSegment>> boundaries,
            Dictionary<Vector2Int, int> cellRoom,
            int ix, int iz, int rA, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            if (iz + 1 >= depth || !cellRoom.TryGetValue(new Vector2Int(ix, iz + 1), out var rC) || rA == rC)
                return;

            var key = rA < rC ? (rA, rC) : (rC, rA);
            if (!boundaries.TryGetValue(key, out var list))
                boundaries[key] = list = new List<InteriorWallSegment>();

            var allowDoorway = CanPlaceDoorwayBetweenCells(
                new Vector2Int(ix, iz), new Vector2Int(ix, iz + 1), blockedDoorwayCells);

            list.Add(new InteriorWallSegment(
                new WallSegment(
                    new Vector3(ix * CellSize, 0f, iz * CellSize + CellSize * 0.5f),
                    Quaternion.identity),
                allowDoorway));
        }

        /// <summary>
        ///     Puts back any wall the arch pass removed that no arch span actually replaced.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY. The arch pass deletes walls from a boundary, then records a span for the run of tiles it
        ///     covers. When those two disagree — a wall removed with no span over its own cell edge — the edge
        ///     is left carrying NOTHING, so two rooms are joined by a hole. MEASURED on a hand-corrected 5x3,
        ///     whose only difference from the generated one was a single wall the user had inserted by hand and
        ///     named "wall i needed to add", at <c>pos(7.450, 0.000)</c> between rows 0 and 1 in column 2.
        ///     </para>
        ///     <para>
        ///     DRIVEN BY THE REMOVED LIST, not by the surviving walls. An earlier version of this pass walked
        ///     the SURVIVING walls and re-added every one whose cell pair no span covered, which duplicated
        ///     walls on boundaries the arch pass had never touched — it put five extra walls into a 4x4 and was
        ///     reverted for it. A wall that is still in the list is not a hole; only a REMOVED wall can be.
        ///     </para>
        /// </remarks>
        private static void RestoreWallsNoSpanCovered(
            List<PlannedInteriorWallSegment> walls,
            List<PlannedInteriorWallSegment> removedWalls,
            List<ArchSpan> spans,
            int width,
            int depth)
        {
            if (walls == null || removedWalls == null || removedWalls.Count == 0) return;

            var covered = CoveredCellEdges(spans);
            if (covered.Count == 0)
            {
                // No spans at all, so everything the arch pass took was taken for nothing.
                walls.AddRange(removedWalls);
                HousePlanLedger.NoteRuleGaveWay("wallRestoredNoSpan", removedWalls.Count + " wall(s)");
                return;
            }

            var restored = 0;
            foreach (var wall in removedWalls)
            {
                if (!TryWallCellPair(width, depth, wall, out var a, out var b)) continue;
                if (covered.Contains(Order(a, b))) continue;

                walls.Add(new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoorway: wall.IsDoorway));
                restored++;
            }

            if (restored > 0)
                HousePlanLedger.NoteRuleGaveWay("wallRestoredNoSpan", restored + " wall(s)");
        }

        /// <summary>
        ///     Drops any planned piece standing on a cell edge an arch span already covers.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE EDGE, ONE OPENING. An arch and a doorway claim the same square metre of opening, so a door
        ///     placed under an arch is a door leaf standing inside the arch that replaced it — it reads as an
        ///     unnecessary door in a wall that is otherwise an opening. MEASURED on a generated 5x6, whose
        ///     Hallway|Kitchen boundary carried <c>arch x1</c> AND <c>door#9</c> on edge (2,2)|(3,2), putting
        ///     the kit doorway inside the arch span so the wall read arch / door / arch.
        ///     </para>
        ///     <para>
        ///     IT IS A WALL, NOT A DOOR, THAT MATTERS LEAST HERE. The same edge carrying a wall panel under an
        ///     arch is equally wrong, so this drops either — an arch already provides the opening, and the
        ///     user's stated rule is that the piece should be an arch or a wall ONLY where no arch covers it.
        ///     The arch wins because it is the wider opening and because its span is what the boundary was
        ///     planned around.
        ///     </para>
        ///     <para>
        ///     Driven by <c>CoveredCellEdges</c>, the same set the restore pass uses, so the two passes agree
        ///     on what an arch covers instead of each deciding for itself.
        ///     </para>
        /// </remarks>
        private static void DropPiecesUnderArches(
            List<PlannedInteriorWallSegment> walls,
            List<ArchSpan> spans,
            int[,] roomAt,
            int width,
            int depth)
        {
            if (walls == null || walls.Count == 0 || spans == null || spans.Count == 0) return;

            var covered = CoveredCellEdges(spans);

            var removed = 0;
            var dropped = new List<PlannedInteriorWallSegment>();
            for (var i = walls.Count - 1; i >= 0; i--)
            {
                if (!WallBelongsToAnySpan(walls[i], spans, roomAt, width, depth)) continue;

                dropped.Add(walls[i]);
                walls.RemoveAt(i);
                removed++;
            }

            // A DROPPED DOOR IS NOT A SEALED ROOM.
            //
            // This pass exists so one opening is not claimed twice, which is right. What was wrong is that it
            // could take a room's ONLY opening: MEASURED on a generated 5x5 it removed `1->4 DOOR` on edge
            // (2,1)-(3,1) — Hallway to Bathroom — and on a 6x5 it removed `3->4 DOOR` and `1->2 DOOR`, leaving
            // those rooms with no way in. That is the "bathroom has no door" report.
            //
            // The repair is deliberately local: the drop already happened, so put a DOOR back on the exact edge
            // it came from. A WALL is never put back — a solid panel must not share an edge with the arch that
            // replaced it, and an absent panel is a hole, not a wall.
            var restored = 0;
            foreach (var piece in dropped)
            {
                if (!piece.IsDoorway) continue;
                var sealedA = RoomWouldBeSealed(walls, piece.RoomA, covered, width, depth);
                var sealedB = RoomWouldBeSealed(walls, piece.RoomB, covered, width, depth);
                if (!sealedA && !sealedB) continue;

                Debug.Log("[SpanDrop] RESTORED door " + piece.RoomA + "->" + piece.RoomB
                          + " pos=(" + piece.Segment.Position.x.ToString("0.##") + ","
                          + piece.Segment.Position.z.ToString("0.##") + ")"
                          + " sealedA=" + sealedA + " sealedB=" + sealedB);

                walls.Add(piece);
                restored++;
            }

            if (removed == 0) return;

            Debug.Log("[SpanDrop] removed=" + removed + " restored=" + restored
                      + " grid=" + width + "x" + depth);

            if (restored > 0)
                HousePlanLedger.NoteRuleGaveWay("doorRestoredUnderArch",
                    restored + " door(s) kept for access");

            HousePlanLedger.NoteRuleGaveWay("pieceDroppedUnderArch",
                (removed - restored) + " piece(s)");
        }

        /// <summary>True when the arch covers one of the edges this piece sits on.</summary>
        /// <summary>
        ///     True when a piece stands on the footprint of an arch span — i.e. the arch already occupies that
        ///     opening.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     MATCHED SPATIALLY, and that is the point. The previous version compared integer CELL EDGES: the
        ///     span was reduced to an edge by <c>CoveredCellEdges</c> and the piece by <c>TryWallCellPair</c>.
        ///     Those two do not describe the same thing — a span's origin is often a cell CORNER where four
        ///     cells meet, while a wall sits on a SEAM between two — so no choice of rounding made them agree,
        ///     and every conversion tried (round-to-centre, half-cell snap, floor-with-offset) merely moved
        ///     which pieces failed to match.
        ///     </para>
        ///     <para>
        ///     Distance is unambiguous: a span runs <c>Tiles * CellSize</c> from its origin along its own
        ///     forward axis, so a piece is under it when its offset along that axis falls inside the run and
        ///     its offset across the axis is within the wall's thickness. MEASURED failing case — a generated
        ///     5x4 shipped `frame, DOOR, wall, ARCH, ARCH, ARCH` between LivingRoom and Kitchen, and the same
        ///     between Hallway and LivingRoom: a doorway and an arch claiming one opening.
        ///     </para>
        ///     <para>
        ///     THIS TEST ALONE MUST NOT DECIDE A DROP. It sees a position, not a boundary: the tolerances below
        ///     admit pieces standing on a NEIGHBOURING boundary, and a solid wall dropped that way is never
        ///     repaired. Callers go through <c>WallBelongsToAnySpan</c>, which settles the room pair first.
        ///     MEASURED on the shipped <c>Residential_1_Bedroom_3x3</c>: the Kitchen|Bedroom pieces at (4.5,3)
        ///     and (4.5,0) both returned <c>inside=True</c> against the LivingRoom|Kitchen span at (1.5,0).
        ///     </para>
        /// </remarks>
        private static bool IsInsideAnySpan(Vector3 position, ArchSpan span)
        {
            // Forward is the span's own +X in local terms; `Toward` is its across-axis direction.
            const float alongTol = CellSize * 0.35f;
            const float acrossTol = CellSize * 0.25f;

            var forward = span.Rotation * Vector3.right;
            var delta = position - span.Position;

            var along = Vector3.Dot(delta, forward);
            var across = Vector3.Dot(delta, span.Toward);

            var far = (span.Tiles - 1) * CellSize;
            var inside = Mathf.Abs(across) <= acrossTol && along >= -alongTol && along <= far + alongTol;

            Debug.Log("[SpanMatch] piece=(" + position.x.ToString("0.##") + ","
                      + position.z.ToString("0.##") + ") span=(" + span.Position.x.ToString("0.##") + ","
                      + span.Position.z.ToString("0.##") + ") tiles=" + span.Tiles
                      + " along=" + along.ToString("0.##") + " across=" + across.ToString("0.##")
                      + " far=" + far.ToString("0.##") + " inside=" + inside);

            return inside;
        }

        /// <summary>
        ///     True when a piece belongs to an arch span — the piece and the span are on the SAME boundary,
        ///     and the piece stands on the span's footprint.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE ROOM PAIR IS CHECKED FIRST, AND THAT CHECK IS THE POINT. <c>IsInsideAnySpan</c> takes only a
        ///     position, so it cannot tell which boundary a piece belongs to — and its tolerances are wide
        ///     enough that a piece on a NEIGHBOURING boundary falls inside them. MEASURED on the shipped
        ///     <c>Residential_1_Bedroom_3x3</c> (two independent builds, identical signature):
        ///     <code>
        ///     [SpanMatch] piece=(4.5,3) span=(1.5,0) tiles=2 along=3 across=0.15 far=3 inside=True
        ///     [SpanMatch] piece=(4.5,0) span=(1.5,0) tiles=2 along=0 across=0.15 far=3 inside=True
        ///     </code>
        ///     Both pieces belong to Kitchen|Bedroom (pair 2|3). The span that claimed them is
        ///     LivingRoom|Kitchen (pair 0|2). One of the two is the SOLID wall on that boundary.
        ///     </para>
        ///     <para>
        ///     WHY THAT IS A HOLE AND NOT A COSMETIC ERROR. This pass restores only DOORWAYS (see the note in
        ///     <c>DropPiecesUnderArches</c>), so a solid wall dropped by mistake is never put back — the
        ///     boundary is left with a missing panel, which is exactly what the ledger reports as
        ///     <c>unplannedEdge … &lt;== PRIVATE ROOM HAS AN OPEN SIDE</c>. The doorway case is self-healing
        ///     (it gets restored); the wall case is not.
        ///     </para>
        ///     <para>
        ///     TWO INDEPENDENT TESTS, DELIBERATELY. The pair check is done against
        ///     <c>RoomsAcrossSegment</c> — the same grid derivation <c>AppendSpan</c> uses to attribute a
        ///     span's pair — and against the span's stored pair, accepting either order. The spatial test then
        ///     narrows to the span's own footprint. Neither alone is sufficient: the pair check cannot tell
        ///     where along the boundary the piece sits, and the spatial check cannot tell boundaries apart.
        ///     </para>
        ///     <para>
        ///     A REGROUPED SPAN IS EXEMPT. When <c>AppendSpan</c> found that the boundary walk's grouping key
        ///     disagreed with the grid, it overrode the pair and recorded <c>IsRegrouped</c>. For those spans
        ///     the stored pair may still be the one the grid contradicted, so the pair test is skipped rather
        ///     than allowed to reject a piece on the strength of a key already known to be wrong.
        ///     </para>
        /// </remarks>
        private static bool WallBelongsToAnySpan(
            PlannedInteriorWallSegment wall,
            List<ArchSpan> spans,
            int[,] roomAt,
            int width, int depth)
        {
            var derived = RoomsAcrossSegment(wall, roomAt, width, depth);

            foreach (var span in spans)
            {
                if (!span.IsRegrouped)
                {
                    var samePair = derived.a == span.RoomA && derived.b == span.RoomB
                                   || derived.a == span.RoomB && derived.b == span.RoomA;

                    // A pair the grid cannot resolve is not evidence against the span, so it falls through to
                    // the spatial test rather than being rejected here.
                    if (derived.a >= 0 && derived.b >= 0 && !samePair)
                    {
                        // TEMPORARY DIAGNOSTIC — records the case this guard exists to catch, and the case it
                        // might wrongly catch. A piece that the spatial test would have accepted but whose
                        // room pair disagrees with the span's is exactly the disagreement to see.
                        if (IsInsideAnySpan(wall.Segment.Position, span))
                            Debug.Log("[PairGuard] piece pair=" + derived.a + "|" + derived.b
                                      + " pos=(" + wall.Segment.Position.x.ToString("0.##") + ","
                                      + wall.Segment.Position.z.ToString("0.##") + ")"
                                      + " skipped against span pair=" + span.RoomA + "|" + span.RoomB
                                      + " ord=" + span.Ordinal + " tiles=" + span.Tiles
                                      + " regrouped=" + span.IsRegrouped
                                      + " pos=(" + span.Position.x.ToString("0.##") + ","
                                      + span.Position.z.ToString("0.##") + ")"
                                      + " doorway=" + wall.IsDoorway);
                        continue;
                    }
                }

                if (IsInsideAnySpan(wall.Segment.Position, span)) return true;
            }

            return false;
        }

        /// <summary>
        ///     True when <paramref name="room" /> would have no opening at all in the given wall list.
        /// </summary>
        /// <remarks>
        ///     An edge is an opening when a doorway piece sits on it, when an arch covers it, or when NO piece
        ///     sits on it at all — an absent piece is a hole, which is how the arch pass leaves a seam open.
        ///     Only a room whose every bordering edge is a solid wall is sealed.
        /// </remarks>
        private static bool RoomWouldBeSealed(
            List<PlannedInteriorWallSegment> walls, int room,
            HashSet<((int x, int z) a, (int x, int z) b)> archCovered,
            int width, int depth)
        {
            var touchesWall = false;
            foreach (var w in walls)
            {
                if (w.RoomA != room && w.RoomB != room) continue;
                touchesWall = true;
                if (w.IsDoorway) return false;

                if (archCovered != null && TryWallCellPair(width, depth, w, out var a, out var b) &&
                    archCovered.Contains(Order(a, b)))
                    return false;
            }

            // With no walls bordering it at all the room is entirely open plan and cannot be sealed.
            if (!touchesWall) return false;

            // Every bordering edge is a solid wall, so nothing connects this room to anything else.
            return true;
        }

        /// <summary>
        ///     Every cell edge the arch spans cover, one entry per tile of each span.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Walked from each span's own origin and axis, not derived from the pieces: the pieces carry a
        ///     sub-cell thickness pull, and deriving edges from them produced phantom boundaries in every
        ///     earlier attempt.
        ///     </para>
        ///     <para>
        ///     A span's origin is the CENTRE of its first wall, and the pieces in a span sit one per cell at
        ///     cell centres, so the tile cells come straight back out through <c>SeamCellPair</c> — the SAME
        ///     derivation <c>TryWallCellPair</c> uses, with the tile index as the run offset. These two
        ///     drifting apart is what produced a phantom "doorway under an arch" on one building and a
        ///     phantom missing bedroom wall on another in the same run, so they now share one rule rather
        ///     than each carrying a copy.
        ///     </para>
        /// </remarks>
        private static HashSet<((int x, int z) a, (int x, int z) b)> CoveredCellEdges(List<ArchSpan> spans)
        {
            var covered = new HashSet<((int x, int z) a, (int x, int z) b)>();
            if (spans == null) return covered;

            foreach (var span in spans)
            {
                var alongX = AxisOf(span.Rotation) == WallRunAxis.AlongX;

                for (var t = 0; t < span.Tiles; t++)
                {
                    SeamCellPair(span.Position, alongX, t, out var a, out var b);
                    covered.Add(Order(a, b));
                }
            }

            return covered;
        }

        /// <summary>
        ///     Guarantees every room can be entered from the front door, by reopening a doorway on a
        ///     boundary that the single-edge rule had left solid.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY THIS EXISTS. Keeping a one-edge boundary solid stops a doorway from consuming a room's only
        ///     wall — but if that boundary was the room's ONLY connection, the room is sealed instead, which
        ///     is strictly worse. MEASURED on a generated 5x3: <c>UNREACHABLE=Hallway</c>, a room with no way
        ///     in at all.
        ///     </para>
        ///     <para>
        ///     Reachability is the metric that separates the two cases, and no wall count can: a room with no
        ///     wall but a door or an arch is fine, a room with neither is not. So the plan is built first,
        ///     then tested, then repaired only where the test fails — never as a blanket rule.
        ///     </para>
        /// </remarks>
        private static void EnsureEveryRoomIsReachable(
            GenerationContext context,
            List<RoomRegion> rooms,
            int[,] roomAt,
            List<PlannedInteriorWallSegment> walls,
            int width,
            int depth,
            GenerationRandom random,
            HashSet<(int ix, int iz)> doorCells,
            bool canUseDoorwayPrefab,
            List<ArchSpan> archSpans,
            int level,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            if (!canUseDoorwayPrefab || rooms == null || roomAt == null || walls == null) return;

            var start = FrontDoorRoomIndex(context?.Plan, roomAt, width, depth); // cutout: context null for commercial
            var starts = LargeProgramReachSeeds(context, rooms, roomAt, level, width, depth); // large-program dispatch
            if (starts.Count == 0) return;

            // The door-reachability model is built ONCE here and then kept current as repairs are made,
            // instead of being rebuilt from the wall list on every pass. Rebuilding has one hard flaw: a
            // repaired wall is marked a doorway, so it stops counting as a blocker — the flood sees the SAME
            // sealed pocket every iteration, picks the SAME boundary again, and the loop burns its whole
            // budget re-opening one wall. The pass then reported a sealed room only if no straddling boundary
            // existed at all, which is why "roomSealedNoBoundaryToReopen" is so rare while sealed rooms are
            // not. Opening an edge is what this repair does, so opening it must also update the model.
            var blocked = BuildBlockedEdges(walls, width, depth);
            // The stair's own open edge is removed after this pass, so it already counts as passable here.
            OpenStairEdges(context, rooms, roomAt, blocked, level, width, depth);
            var stairCells = StairCellsToAvoid(context, blockedDoorwayCells, level);
            Debug.Log("[ReachDiag] start=" + start + " rooms=" + rooms.Count + " walls=" + walls.Count
                      + " blockedEdges=" + blocked.Count + " grid=" + width + "x" + depth
                      + " doorwayWalls=" + CountDoorwayWalls(walls));
            LogWallPairs(walls, width, depth);

            // An edge an arch spans is already open, so it must never be chosen as the boundary to reopen —
            // opening it would put a doorway inside the arch that replaced it, which is the redundant door
            // this file is here to prevent. Without this the repair re-added exactly that on a 6x6, AFTER the
            // arch pass had correctly dropped it.
            var archCovered = CoveredCellEdges(archSpans);

            // Repair loop, bounded by the boundary count: each pass opens exactly one boundary, so it cannot
            // spin. Opening a boundary only ever ADDS an edge, so reachability is monotonic and this
            // terminates with either every room reached or nothing left to open.
            for (var attempt = 0; attempt <= walls.Count; attempt++)
            {
                var reached = FloodRooms(rooms, roomAt, blocked, width, depth, starts);

                // A door beside a stair opens onto the stair run, so it is the last resort, not the first choice.
                var reachedBoundary = FindBoundaryToReopen(walls, reached, blocked, archCovered, width, depth, stairCells);
                if (reachedBoundary < 0)
                    reachedBoundary = FindBoundaryToReopen(walls, reached, blocked, archCovered, width, depth, null);
                if (reachedBoundary < 0)
                {
                    Debug.Log("[ReachDiag] STOP at attempt " + attempt + " reached=" + reached.Count
                              + "/" + rooms.Count + " start=" + start
                              + " || " + DescribeRooms(rooms, reached));
                    if (reached.Count < rooms.Count)
                    {
                        HousePlanLedger.NoteRuleGaveWay("roomSealedNoBoundaryToReopen",
                            CountUnreached(rooms, reached) + " room(s)");
                        LogSealDiag(rooms, reached, walls, blocked, archCovered, width, depth, start);
                    }
                    return;
                }

                var wall = walls[reachedBoundary];
                walls[reachedBoundary] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA,
                    wall.RoomB, wall.SegmentIndex, isDoorway: true);
                RecordDoorwayCellsFromSegment(wall.Segment, doorCells);
                Debug.Log("[ReachDiag] REOPENED wall[" + reachedBoundary + "] "
                          + wall.RoomA + "->" + wall.RoomB + " seg=" + wall.SegmentIndex);

                if (TryWallCellPair(width, depth, wall, out var oa, out var ob))
                    blocked.Remove(Order(oa, ob));
            }
        }

        /// <summary>
        ///     TEMPORARY DIAGNOSTIC. Prints every wall's segment position, whether TryWallCellPair resolved it,
        ///     and the resulting cell edge — a wall that resolves to nothing never blocks the flood.
        /// </summary>
        private static void LogWallPairs(List<PlannedInteriorWallSegment> walls, int width, int depth)
        {
            var sb = new System.Text.StringBuilder("[WallPairs] grid=");
            sb.Append(width).Append('x').Append(depth);
            for (var i = 0; i < walls.Count; i++)
            {
                var w = walls[i];
                var pos = w.Segment.Position;
                var alongX = AxisOf(w.Segment.Rotation) == WallRunAxis.AlongX;
                var ok = TryWallCellPair(width, depth, w, out var a, out var b);
                sb.Append("\n  wall[").Append(i).Append("] ").Append(w.RoomA).Append("->").Append(w.RoomB)
                  .Append(w.IsDoorway ? " DOOR" : " wall")
                  .Append(" axis=").Append(alongX ? "X" : "Z")
                  .Append(" pos=(").Append(pos.x.ToString("0.##")).Append(',').Append(pos.z.ToString("0.##"))
                  .Append(") pairOk=").Append(ok)
                  .Append(" edge=(").Append(a.x).Append(',').Append(a.z).Append(")-(")
                  .Append(b.x).Append(',').Append(b.z).Append(')');
            }

            Debug.Log(sb.ToString());
        }

        /// <summary>
        ///     TEMPORARY DIAGNOSTIC. Prints every surviving wall's segment position and the cell edge it
        ///     resolves to, then every arch span's covered edges — so a wall left on an arch's edge is visible
        ///     as the same edge appearing in both lists.
        /// </summary>
        private static void DescribeArchVsWalls(
            List<PlannedInteriorWallSegment> walls, List<ArchSpan> spans, int width, int depth)
        {
            var sb = new System.Text.StringBuilder("[ArchVsWalls]");

            sb.Append("\n  surviving pieces:");
            foreach (var w in walls)
            {
                var pos = w.Segment.Position;
                var ok = TryWallCellPair(width, depth, w, out var a, out var b);
                sb.Append("\n    ").Append(w.IsDoorway ? "DOOR " : "WALL ")
                  .Append(w.RoomA).Append("->").Append(w.RoomB)
                  .Append(" pos=(").Append(pos.x.ToString("0.##")).Append(',').Append(pos.z.ToString("0.##"))
                  .Append(") pairOk=").Append(ok);
                if (ok)
                    sb.Append(" edge=(").Append(a.x).Append(',').Append(a.z)
                      .Append(")-(").Append(b.x).Append(',').Append(b.z).Append(')');
            }

            sb.Append("\n  arch-covered edges:");
            foreach (var e in CoveredCellEdges(spans))
                sb.Append(" (").Append(e.Item1.Item1).Append(',').Append(e.Item1.Item2)
                  .Append(")-(").Append(e.Item2.Item1).Append(',').Append(e.Item2.Item2).Append(')');

            sb.Append("\n  arch span geometry:");
            foreach (var span in spans)
                sb.Append(" [a=").Append(span.RoomA).Append(" b=").Append(span.RoomB)
                  .Append(" ord=").Append(span.Ordinal)
                  .Append(" pos=(").Append(span.Position.x.ToString("0.##")).Append(',')
                  .Append(span.Position.z.ToString("0.##")).Append(')')
                  .Append(" tiles=").Append(span.Tiles).Append(']');

            Debug.Log(sb.ToString());
        }

        /// <summary>Renders each room as index=Type with a + when the flood reached it.</summary>
        private static string DescribeRooms(List<RoomRegion> rooms, HashSet<int> reached)
        {
            var parts = new List<string>(rooms.Count);
            for (var ri = 0; ri < rooms.Count; ri++)
                parts.Add(ri + "=" + rooms[ri].RoomType + (reached.Contains(ri) ? "+" : "-"));
            return string.Join(" ", parts);
        }

        /// <summary>
        ///     TEMPORARY DIAGNOSTIC. Renders the FINISHED wall list as cell edges — the set the reachability
        ///     pass reasons about — so it can be compared with the pieces that actually ship.
        /// </summary>
        private static string DescribeFinalPlan(
            List<RoomRegion> rooms, int[,] roomAt, List<PlannedInteriorWallSegment> walls,
            List<ArchSpan> archSpans, int width, int depth)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("grid=").Append(width).Append('x').Append(depth)
              .Append(" walls=").Append(walls.Count)
              .Append(" arches=").Append(archSpans?.Count ?? 0);

            // Every room pair that shares at least one cell edge, and whether that edge is left open.
            var open = new HashSet<((int, int), (int, int))>();
            foreach (var span in archSpans ?? new List<ArchSpan>())
            foreach (var edge in CoveredCellEdges(new List<ArchSpan> { span }))
                open.Add(edge);

            foreach (var w in walls)
            {
                if (!TryWallCellPair(width, depth, w, out var a, out var b)) continue;
                if (w.IsDoorway)
                    open.Add(Order(a, b));
            }

            sb.Append("\n  openEdges:");
            foreach (var e in open)
                sb.Append(" (").Append(e.Item1.Item1).Append(',').Append(e.Item1.Item2)
                  .Append(")-(").Append(e.Item2.Item1).Append(',').Append(e.Item2.Item2).Append(')');

            sb.Append("\n  wallsAsEdges:");
            foreach (var w in walls)
            {
                if (w.IsDoorway) continue;
                if (!TryWallCellPair(width, depth, w, out var a, out var b)) continue;
                sb.Append(" (").Append(a.x).Append(',').Append(a.z)
                  .Append(")-(").Append(b.x).Append(',').Append(b.z).Append(')');
            }

            return sb.ToString();
        }

        /// <summary>Counts wall entries already marked as doorways.</summary>
        private static int CountDoorwayWalls(List<PlannedInteriorWallSegment> walls)
        {
            var n = 0;
            foreach (var w in walls)
                if (w.IsDoorway)
                    n++;
            return n;
        }

        /// <summary>Every cell edge a NON-door wall piece closes. A doorway leaves its edge open.</summary>
        private static HashSet<((int x, int z) a, (int x, int z) b)> BuildBlockedEdges(
            List<PlannedInteriorWallSegment> walls, int width, int depth)
        {
            var blocked = new HashSet<((int x, int z) a, (int x, int z) b)>();
            foreach (var wall in walls)
            {
                if (wall.IsDoorway) continue;
                if (!TryWallCellPair(width, depth, wall, out var a, out var b)) continue;

                blocked.Add(Order(a, b));
            }

            return blocked;
        }

        /// <summary>
        ///     Rooms reachable from <paramref name="start" />, walking the cell grid. A cell edge is OPEN
        ///     unless it appears in <paramref name="blocked" />; an arch leaves no piece and is therefore not
        ///     in that set, so its seam stays open.
        /// </summary>
        private static HashSet<int> FloodRooms(
            List<RoomRegion> rooms,
            int[,] roomAt,
            HashSet<((int x, int z) a, (int x, int z) b)> blocked,
            int width,
            int depth,
            int start)
        {
            var reached = new HashSet<int> { start };
            var queue = new Queue<int>();
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                var room = queue.Dequeue();
                for (var ix = 0; ix < width; ix++)
                for (var iz = 0; iz < depth; iz++)
                {
                    if (roomAt[ix, iz] != room) continue;

                    foreach (var (dx, dz) in s_NeighbourOffsets)
                    {
                        var nx = ix + dx;
                        var nz = iz + dz;
                        if (nx < 0 || nx >= width || nz < 0 || nz >= depth) continue;
                        if (blocked.Contains(Order((ix, iz), (nx, nz)))) continue;

                        var neighbour = roomAt[nx, nz];
                        if (neighbour >= 0 && reached.Add(neighbour)) queue.Enqueue(neighbour);
                    }
                }
            }

            return reached;
        }

        /// <summary>
        ///     Index of the non-door wall piece whose doorway would connect an unreached room to the reached
        ///     set, or -1 when no such boundary exists.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     The boundary has to straddle reached and unreached. Opening a boundary between two unreached
        ///     rooms grows the sealed pocket without connecting it, which is the mistake an earlier version of
        ///     this repair made — it reopened a wall, reported success, and left the room sealed.
        ///     </para>
        ///     <para>
        ///     A boundary whose pair ALREADY has a doorway is skipped outright: that pair is open, so opening
        ///     it again is not what a sealed room needs, and a second doorway would spend the pair's last
        ///     wall. Candidates are still scanned in full, so a straddling boundary further down the list is
        ///     found rather than the pass giving up.
        ///     </para>
        ///     <para>
        ///     AN ARCH-COVERED EDGE IS SKIPPED for the same reason and one more: that edge is already an
        ///     opening, so a doorway there buys no reachability at all, and the arch pass would have to drop
        ///     the door again on the next run. Reachability is judged on the blocked set — which is where the
        ///     arch's openness actually lives — rather than on the presence of a piece.
        ///     </para>
        /// </remarks>
        private static int FindBoundaryToReopen(
            List<PlannedInteriorWallSegment> walls,
            HashSet<int> reached,
            HashSet<((int x, int z) a, (int x, int z) b)> blocked,
            HashSet<((int x, int z) a, (int x, int z) b)> archCovered,
            int width,
            int depth,
            HashSet<(int x, int z)> avoidCells)
        {
            for (var i = 0; i < walls.Count; i++)
            {
                var wall = walls[i];
                if (wall.IsDoorway) continue;

                if (reached.Contains(wall.RoomA) == reached.Contains(wall.RoomB)) continue;

                if (!TryWallCellPair(width, depth, wall, out var a, out var b)) continue;

                var edge = Order(a, b);
                if (!blocked.Contains(edge)) continue;

                if (avoidCells != null && (avoidCells.Contains(a) || avoidCells.Contains(b))) continue;

                // AN ALREADY-PASSABLE EDGE IS NOT A CANDIDATE, and this condition used to be inverted.
                //
                // `blocked` holds the edges a non-door wall CLOSES — the impassable ones — so the boundary
                // worth reopening is exactly an edge that IS in it. The old test skipped every blocked edge and
                // therefore only ever picked edges that were already open: opening one of those buys no
                // reachability and, because the repair loop is bounded by the wall count, it burned the budget
                // and gave up.
                //
                // MEASURED, and this is the defect. On a generated 5x3 whose ledger reads `Bathroom cells=1`
                // at cell (4,0) with `doorwayCells=0`, the Bathroom's only two neighbours are Kitchen (3,0)
                // and Dining (4,1) and BOTH seams ship a solid wall (`IntWall_2_4_00` west, `IntWall_4_5_00`
                // north). The building contained exactly two Door pieces, both on the Kitchen/Bedroom seam.
                // The room was sealed and the ledger still reported `req3=OK`, because this function returned
                // -1 and the loop reported nothing.
                if (archCovered != null && archCovered.Contains(edge)) continue;

                return i;
            }

            return -1;
        }

        /// <summary>Removes from <paramref name="blocked" /> the edge each stairwell on this level opens.</summary>
        private static void OpenStairEdges(
            GenerationContext context, List<RoomRegion> rooms, int[,] roomAt,
            HashSet<((int x, int z) a, (int x, int z) b)> blocked, int level, int width, int depth)
        {
            if (context == null || level < 0) return;

            var openEdges = new HashSet<(int ix, int iz, bool isNorth)>();
            foreach (var tr in context.Plan.StairTransitions)
                AddTransitionOpenEdges(tr, level, width, depth, openEdges);

            foreach (var (ix, iz, isNorth) in openEdges)
            {
                var a = (x: ix, z: iz);
                var b = isNorth ? (x: ix, z: iz + 1) : (x: ix + 1, z: iz);
                if (a.x < 0 || a.z < 0 || b.x >= width || b.z >= depth) continue;
                if (IsStairwellCell(rooms, roomAt, a) || IsStairwellCell(rooms, roomAt, b))
                    blocked.Remove(Order(a, b));
            }
        }

        private static bool IsStairwellCell(List<RoomRegion> rooms, int[,] roomAt, (int x, int z) cell)
        {
            var room = roomAt[cell.x, cell.z];
            return room >= 0 && rooms[room].RoomType == RoomType.Stairwell;
        }

        /// <summary>The cells a repair door should stay away from: blocked cells plus upper-floor stair cells.</summary>
        private static HashSet<(int x, int z)> StairCellsToAvoid(
            GenerationContext context, HashSet<Vector2Int> blockedDoorwayCells, int level)
        {
            var cells = new HashSet<(int x, int z)>();
            if (blockedDoorwayCells != null)
                foreach (var cell in blockedDoorwayCells)
                    cells.Add((cell.x, cell.y));

            if (context == null) return cells;

            foreach (var tr in context.Plan.StairTransitions)
                if (tr.LowerLevel + 1 == level)
                    cells.Add((tr.Ix, tr.Iz));

            return cells;
        }

        /// <summary>
        ///     TEMPORARY DIAGNOSTIC. Reports why the repair could not open a sealed room: the start room, the
        ///     unreached rooms, and every non-door wall that straddles reached / unreached with whether the
        ///     reopen test accepts it.
        /// </summary>
        private static void LogSealDiag(
            List<RoomRegion> rooms, HashSet<int> reached, List<PlannedInteriorWallSegment> walls,
            HashSet<((int x, int z) a, (int x, int z) b)> blocked,
            HashSet<((int x, int z) a, (int x, int z) b)> archCovered,
            int width, int depth, int start)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("[SealDiag] startRoom=").Append(start)
              .Append(" rooms=").Append(rooms.Count)
              .Append(" reached=").Append(reached.Count)
              .Append(" walls=").Append(walls.Count)
              .Append(" blockedEdges=").Append(blocked.Count)
              .Append(" archCovered=").Append(archCovered?.Count ?? -1);

            sb.Append("\n  unreached:");
            for (var ri = 0; ri < rooms.Count; ri++)
                if (!reached.Contains(ri))
                    sb.Append(' ').Append(ri).Append('=').Append(rooms[ri].RoomType);

            sb.Append("\n  straddling non-door walls:");
            for (var i = 0; i < walls.Count; i++)
            {
                var w = walls[i];
                if (w.IsDoorway) continue;
                var aIn = reached.Contains(w.RoomA);
                var bIn = reached.Contains(w.RoomB);
                if (aIn == bIn) continue;

                var pairOk = TryWallCellPair(width, depth, w, out var ca, out var cb);
                var edge = pairOk ? Order(ca, cb) : default;
                sb.Append("\n    wall[").Append(i).Append("] ").Append(w.RoomA).Append("->").Append(w.RoomB)
                  .Append(" seg=").Append(w.SegmentIndex)
                  .Append(" pairOk=").Append(pairOk)
                  .Append(" blocked=").Append(pairOk && blocked.Contains(edge))
                  .Append(" archCovered=").Append(pairOk && archCovered != null && archCovered.Contains(edge));
            }

            Debug.Log(sb.ToString());
        }

        private static int CountUnreached(List<RoomRegion> rooms, HashSet<int> reached)        {
            var count = 0;
            for (var ri = 0; ri < rooms.Count; ri++)
                if (!reached.Contains(ri)) count++;
            return count;
        }

        private static ((int x, int z) a, (int x, int z) b) Order((int x, int z) a, (int x, int z) b) =>
            a.x < b.x || (a.x == b.x && a.z < b.z) ? (a, b) : (b, a);

        private static readonly (int dx, int dz)[] s_NeighbourOffsets = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        /// <summary>The room the primary ground door opens onto, or -1 when it cannot be resolved.</summary>
        private static int FrontDoorRoomIndex(GenerationPlan plan, int[,] roomAt, int width, int depth) // cutout
        {
            foreach (var cell in HousePlanLedger.CandidateFrontDoorCells(plan, width, depth))
            {
                if (cell.ix < 0 || cell.ix >= width || cell.iz < 0 || cell.iz >= depth) continue;

                var ri = roomAt[cell.ix, cell.iz];
                if (ri >= 0) return ri;
            }
            return -1;
        }

        /// <summary>Records a wall segment's two cells as carrying a doorway.</summary>
        private static void RecordDoorwayCellsFromSegment(WallSegment segment, HashSet<(int ix, int iz)> doorCells)
        {
            if (doorCells == null) return;

            var alongX = AxisOf(segment.Rotation) == WallRunAxis.AlongX;
            SeamCellPair(segment.Position, alongX, 0, out var a, out var b);
            AddCell(doorCells, a.x, a.z);
            AddCell(doorCells, b.x, b.z);
        }

        /// <summary>
        ///     The two cells a planned wall piece separates, or false when it is off-grid.
        /// </summary>
        /// <remarks>
        ///     THE ARGUMENT ORDER IS DELIBERATELY DIFFERENT from the <c>WallSegment</c> overload. Given the
        ///     same shape, a <c>PlannedInteriorWallSegment</c> converts to a <c>WallSegment</c> through its
        ///     constructor, so an overload taking the SEGMENT but a <c>PlannedInteriorWallSegment</c> at the
        ///     call site binds to that one and reads the piece at <c>default(WallSegment)</c> — the world
        ///     origin. MEASURED: the ledger's per-edge report then put every single piece at (0,0), which
        ///     presented as one pair of walls stacked on edge (1,0)-(2,0) plus a hole on every other edge.
        ///     Different arity makes that mis-binding impossible rather than unlikely.
        /// </remarks>
        private static bool TryWallCellPair(
            int width, int depth, PlannedInteriorWallSegment wall,
            out (int x, int z) a, out (int x, int z) b) =>
            TryWallCellPair(width, depth, wall.Segment, out a, out b);

        /// <summary>
        ///     The two cells a piece standing on a seam separates, advanced <paramref name="runOffset" />
        ///     cells along the wall: the cell on the seam's LOW side, then the one on its high side.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE ONE DERIVATION. The wall planner, the restore pass, the drop-under-arch pass, the arch
        ///     coverage set, the doorway-cell recorders, the ledger and the diagnostics all call this. A
        ///     second copy is exactly how the wall side and the arch side came to name different pairs for
        ///     the same opening.
        ///     </para>
        ///     <para>
        ///     THE CELL CONVENTION, measured off shipped <c>RoomVolume</c> bounds. Cell (ix, iz) spans
        ///     <c>x[3ix-1.5 .. 3ix+1.5]</c> and <c>z[3iz-1.5 .. 3iz+1.5]</c> — a 3x5 footprint covers
        ///     x[-1.5..7.5] in three columns, so column centres are 0, 3, 6. An interior piece sits on the
        ///     SEAM between two cells, half a cell ABOVE the low cell's centre, so
        ///     <c>RoundToInt((coord - CellSize*0.5f) / CellSize)</c> names the low cell: x = 4.5 is the seam
        ///     between columns 1 and 2 and returns 1; x = 10.5 returns 3. The ±0.05 thickness pull does not
        ///     survive it — 4.45 and 4.55 both return 1, because the pull is far short of the half cell.
        ///     </para>
        ///     <para>
        ///     THE RUN AXIS IS A CELL CENTRE, not a seam: its coordinate is 0, 3, 6 … (or 0.05 off it), so it
        ///     takes <c>RoundToInt(coord / CellSize)</c> with NO half-cell term. The old code applied the
        ///     seam expression on BOTH axes, which collapsed row pairs: z = 0 and z = 3 both became 0, then
        ///     3 and 9 both became 2, so two different rows shared one pair. MEASURED on the shipped
        ///     `Residential_2_Floor_House_6x4_2` save — the seam at x = 10.5 logged edges (2,0)-(3,0) and
        ///     (2,2)-(3,2) for rows 0/1/2/3 instead of (3,0)-(4,0) … (3,3)-(4,3), the reachability flood
        ///     reported 14/14, and the strip the seam walls off shipped sealed.
        ///     </para>
        /// </remarks>
        private static void SeamCellPair(
            Vector3 position, bool alongX, int runOffset,
            out (int x, int z) a, out (int x, int z) b)
        {
            var seamCoord = alongX ? position.z : position.x;
            var runCoord = alongX ? position.x : position.z;
            var axis = alongX ? HouseSeamAxis.AlongX : HouseSeamAxis.AlongZ;

            // The derivation itself lives in HouseSeamCells so the tests can pin its rounding.
            HouseSeamCells.Pair(axis, seamCoord, runCoord + runOffset * CellSize, CellSize, out a, out b);
        }

        /// <summary>
        ///     The two cells a wall segment separates, or false when either is off-grid.
        /// </summary>
        /// <remarks>
        ///     Delegates to <c>SeamCellPair</c> so the wall side, the arch side, the restore pass and the
        ///     ledger cannot drift apart. It takes a <c>WallSegment</c> rather than a
        ///     <c>PlannedInteriorWallSegment</c> so the reporting side can call it without inventing a room
        ///     pair to wrap a segment in.
        /// </remarks>
        private static bool TrySeamCellPair(
            int width, int depth, Vector3 position, bool alongX,
            out (int x, int z) a, out (int x, int z) b)
        {
            SeamCellPair(position, alongX, 0, out a, out b);

            var aOk = a.x >= 0 && a.x < width && a.z >= 0 && a.z < depth;
            var bOk = b.x >= 0 && b.x < width && b.z >= 0 && b.z < depth;
            return aOk && bOk;
        }

        /// <summary>
        ///     The two cells a wall segment separates, or false when it is off-grid.
        /// </summary>
        private static bool TryWallCellPair(
            int width, int depth, WallSegment segment,
            out (int x, int z) a, out (int x, int z) b)
        {
            var alongX = AxisOf(segment.Rotation) == WallRunAxis.AlongX;
            return TrySeamCellPair(width, depth, segment.Position, alongX, out a, out b);
        }

        /// <summary>
        ///     Turns one edge of a room pair into a doorway, but only on a boundary wide enough to keep a wall
        ///     as well.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A boundary one cell edge wide has nothing to spare: the doorway IS that edge, so the pair is
        ///     left with a door leaf and no wall panel. MEASURED on the shipped 4x3 with the whole house in
        ///     front of it — <c>LivingRoom|Kitchen edges=1 doorways=1 archTiles=1 walls=0</c>, and the
        ///     LivingRoom reported <c>walls=0</c> on EVERY footprint from 3x4 to 6x5. A 1x3 LivingRoom strip
        ///     has only single-edge boundaries, so it never kept a wall at any size.
        ///     </para>
        ///     <para>
        ///     The two-edge case works and is already in the same ledger: <c>Bathroom|Dining edges=2
        ///     doorways=1 archTiles=0 walls=1</c>. So the condition is exactly "is there a second edge", and
        ///     a one-edge boundary stays solid instead.
        ///     </para>
        /// </remarks>
        private static List<PlannedInteriorWallSegment> AssignDoorwaysToBoundaries(
            Dictionary<(int, int), List<InteriorWallSegment>> boundaries,
            bool canUseDoorwayPrefab,
            GenerationRandom random,
            HashSet<(int ix, int iz)> doorCells = null,
            List<RoomRegion> rooms = null,
            RoomSettings roomSettings = null)
        {
            var planned = new List<PlannedInteriorWallSegment>();
            var refusedSingleEdge = 0;

            foreach (var kv in boundaries)
            {
                var segments = kv.Value;
                var doorIdx = canUseDoorwayPrefab ? PickDoorwayIndex(segments, random) : -1;

                if (doorIdx >= 0 && segments.Count < 2)
                {
                    doorIdx = -1;
                    refusedSingleEdge++;
                }

                for (var i = 0; i < segments.Count; i++)
                {
                    var interior = segments[i];
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        i == doorIdx));
                }

                if (doorIdx >= 0)
                    RecordDoorwayCell(segments[doorIdx], doorCells);
            }

            if (refusedSingleEdge > 0)
                HousePlanLedger.NoteRuleGaveWay("singleEdgeBoundaryKeptSolid",
                    refusedSingleEdge + " boundary(ies)");

            var opened = EnsureEveryRoomHasAnOpening(planned, rooms, roomSettings, doorCells);
            if (opened > 0)
                HousePlanLedger.NoteRuleGaveWay("openingRestoredForAccess", opened + " room(s)");

            return planned;
        }

        /// <summary>
        ///     Guarantees every room has at least one opening onto a neighbour.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     The single-edge rule above leaves a one-edge boundary solid, which is right on its own terms — a
        ///     doorway IS that edge, so there is no wall panel left. What it cannot know is that a room whose
        ///     EVERY boundary is one edge wide then ends up fully boxed in.
        ///     </para>
        ///     <para>
        ///     MEASURED, and this is the report: a generated 3x3 shipped a one-cell Hallway with four solid
        ///     boundaries and its exterior front door — a closed box you enter from outside and cannot leave,
        ///     which reads as a closet, not an entry. Its Bathroom was correctly doored; the Hallway simply had
        ///     no interior opening at all. Four boundaries were refused by the rule in that one building.
        ///     </para>
        ///     <para>
        ///     AN ARCH IS PREFERRED TO A DOOR, because the stated intent for a Hallway is "an arch on one side
        ///     with a door into the bathroom". So the boundary onto an open-plan neighbour — which the arch pass
        ///     can then span — is ranked first, and a doorway is only the fallback for a room that has no
        ///     open-plan neighbour to arch onto. A private room keeps its doorway, which a Bathroom needs
        ///     anyway.
        ///     </para>
        /// </remarks>
        private static int EnsureEveryRoomHasAnOpening(
            List<PlannedInteriorWallSegment> planned,
            List<RoomRegion> rooms,
            RoomSettings roomSettings,
            HashSet<(int ix, int iz)> doorCells)
        {
            if (planned == null || rooms == null || roomSettings == null) return 0;

            var hasOpening = new bool[rooms.Count];
            foreach (var w in planned)
            {
                if (!w.IsDoorway) continue;
                MarkRoom(hasOpening, w.RoomA);
                MarkRoom(hasOpening, w.RoomB);
            }

            var opened = 0;
            for (var ri = 0; ri < rooms.Count; ri++)
            {
                if (hasOpening[ri]) continue;
                // A stairwell's opening is its stair edge, which RemoveStairwellEntranceWalls removes later.
                if (rooms[ri].RoomType == RoomType.Stairwell) continue;
                if (!OpenOneBoundary(planned, rooms, roomSettings, doorCells, ri)) continue;

                opened++;
                hasOpening[ri] = true;
            }

            return opened;
        }

        private static void MarkRoom(bool[] hasOpening, int room)
        {
            if (room >= 0 && room < hasOpening.Length) hasOpening[room] = true;
        }

        /// <summary>
        ///     Opens one boundary of <paramref name="roomIndex" />, preferring a neighbour that may be open plan
        ///     so the opening can become an arch. Returns false when no boundary may carry an opening.
        /// </summary>
        private static bool OpenOneBoundary(
            List<PlannedInteriorWallSegment> planned,
            List<RoomRegion> rooms,
            RoomSettings roomSettings,
            HashSet<(int ix, int iz)> doorCells,
            int roomIndex)
        {
            var roomType = rooms[roomIndex].RoomType;
            var best = -1;
            var bestRank = -1;

            for (var i = 0; i < planned.Count; i++)
            {
                var candidate = planned[i];
                if (candidate.IsDoorway) continue;
                if (candidate.RoomA != roomIndex && candidate.RoomB != roomIndex) continue;

                var other = candidate.RoomA == roomIndex ? candidate.RoomB : candidate.RoomA;
                if (other < 0 || other >= rooms.Count) continue;

                // Rank 2 — an opening both sides may leave open plan, so the arch pass can span it. This is
                // the "arch on one side" the Hallway wants. Rank 1 — a fallback doorway, for a room with no
                // open-plan neighbour at all.
                var rank = roomSettings.CanBeOpenPlan(roomType) &&
                           roomSettings.CanBeOpenPlan(rooms[other].RoomType)
                    ? 2
                    : 1;

                if (rank <= bestRank) continue;

                best = i;
                bestRank = rank;
                if (rank == 2) break;
            }

            if (best < 0) return false;

            var wall = planned[best];
            planned[best] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                wall.SegmentIndex, isDoorway: true);
            RecordDoorwayCellsFromSegment(wall.Segment, doorCells);
            return true;
        }

        /// <summary>
        ///     Records the grid cells a doorway sits between, for the plan ledger.
        /// </summary>
        /// <remarks>
        ///     Derived from the SEGMENT's own rotation and position — the same convention
        ///     <c>IsSegmentFacingRoom</c> uses — and deliberately not from the placed piece, which is pulled
        ///     0.05 toward the footprint centre and butted against its collinear neighbours, so it measures
        ///     off its own seam. <c>SeamCellPair</c> tolerates that pull on the seam axis and rounds the run
        ///     axis from the cell centre; a seam at 4.5 can arrive as 4.45 or 4.55 and both name the same
        ///     pair.
        /// </remarks>
        private static void RecordDoorwayCell(InteriorWallSegment segment, HashSet<(int ix, int iz)> doorCells)
        {
            if (doorCells == null) return;

            var alongX = AxisOf(segment.Segment.Rotation) == WallRunAxis.AlongX;
            SeamCellPair(segment.Segment.Position, alongX, 0, out var a, out var b);
            AddCell(doorCells, a.x, a.z);
            AddCell(doorCells, b.x, b.z);
        }

        private static void AddCell(HashSet<(int ix, int iz)> cells, int ix, int iz)
        {
            if (ix < 0 || iz < 0) return;
            cells.Add((ix, iz));
        }

        private static int PickDoorwayIndex(List<InteriorWallSegment> segments, GenerationRandom random)
        {
            var doorwayCandidates = new List<int>();
            for (var i = 0; i < segments.Count; i++)
            {
                if (segments[i].AllowDoorway)
                    doorwayCandidates.Add(i);
            }

            if (doorwayCandidates.Count > 0)
                return doorwayCandidates[random.RangeExclusive(0, doorwayCandidates.Count)];

            return -1;
        }

        private static bool CanPlaceDoorwayBetweenCells(Vector2Int a, Vector2Int b,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            if (blockedDoorwayCells == null || blockedDoorwayCells.Count == 0)
                return true;

            return !blockedDoorwayCells.Contains(a) && !blockedDoorwayCells.Contains(b);
        }

        private static HashSet<Vector2Int> CollectDoorwayBlockedCellsForLevel(
            StairTransition[] stairTransitions,
            HashSet<FloorCell> skipUpperLandingFloors,
            int level,
            int width,
            int depth)
        {
            var blocked = new HashSet<Vector2Int>();

            if (stairTransitions != null)
            {
                foreach (var tr in stairTransitions)
                {
                    if (tr.LowerLevel != level)
                        continue;

                    blocked.Add(new Vector2Int(tr.Ix, tr.Iz));
                    if (TryGetForwardNeighborCell(tr.Ix, tr.Iz, tr.RotationY, width, depth, out var fx, out var fz))
                        blocked.Add(new Vector2Int(fx, fz));
                }
            }

            if (skipUpperLandingFloors != null)
            {
                foreach (var cell in skipUpperLandingFloors)
                    if (cell.Level == level)
                        blocked.Add(new Vector2Int(cell.Ix, cell.Iz));
            }

            return blocked;
        }

        /// <summary>
        ///     Square-only: clamps each region to its smaller dimension (width vs depth), centering the
        ///     square within the original bounding box and clamping to grid bounds.
        /// </summary>
        /// <remarks>
        ///     Cropping leaves cells owned by nobody, which costs a 3 m wall segment for each one because
        ///     boundaries are only walled where two cells differ. <see cref="FinishFloorRoomPlans" />
        ///     rebuilds the room rectangles from cell ownership afterwards so the room shapes the visible
        ///     floor quads and labels use agree with the grid the walls are built from.
        /// </remarks>
        private static void MakeRegionsSquare(List<RoomRegion> regions, int gridW, int gridD,
            RoomSettings roomSettings = null, bool useHouseMinima = false)
        {
            for (var i = 0; i < regions.Count; i++)
            {
                var r = regions[i];
                var w = r.Ix1 - r.Ix0;
                var d = r.Iz1 - r.Iz0;
                if (w <= 0 || d <= 0 || w == d)
                    continue;

                var side = Mathf.Min(w, d);
                if (useHouseMinima && WouldUndercutHouseMinimum(r.RoomType, side, roomSettings))
                    continue;
                // Centre the square within the original rectangle, then clamp to grid.
                var cx = (r.Ix0 + r.Ix1) / 2;
                var cz = (r.Iz0 + r.Iz1) / 2;
                var half = side / 2;
                var newIx0 = Mathf.Max(0, cx - half);
                var newIz0 = Mathf.Max(0, cz - half);
                var newIx1 = Mathf.Min(gridW, newIx0 + side);
                var newIz1 = Mathf.Min(gridD, newIz0 + side);

                // Push back if we hit the far boundary.
                if (newIx1 - newIx0 < side)
                    newIx0 = Mathf.Max(0, newIx1 - side);
                if (newIz1 - newIz0 < side)
                    newIz0 = Mathf.Max(0, newIz1 - side);

                regions[i] = new RoomRegion(newIx0, newIz0, newIx1, newIz1, r.Name, r.RoomType);
            }
        }

        private static int PickRoomCountForFloor(int minRooms, int maxRooms, GenerationRandom random)
        {
            if (maxRooms <= 0)
                return 0;

            minRooms = Mathf.Max(0, minRooms);
            maxRooms = Mathf.Max(minRooms, maxRooms);
            if (minRooms == maxRooms)
                return minRooms;

            return random.RangeInclusive(minRooms, maxRooms);
        }

        private static void Shuffle(List<int> list, GenerationRandom random)
        {
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = random.RangeExclusive(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        /// <summary>
        ///     Injects 1×1 <see cref="RoomType.Stairwell"/> rooms into the room list and
        ///     roomAt grid at each stair transition cell. Called after initial room placement
        ///     and before interior wall planning so walls naturally enclose the stairwell.
        /// </summary>
        private static void InjectStairwellRooms(
            GenerationContext context,
            List<RoomRegion> rooms,
            int[,] roomAt,
            int level,
            int levelWidth,
            int levelDepth)
        {
            if (context.Plan.StairTransitions.Length == 0)
                return;

            // Only inject on floors that have stairs (levels where a stair exists as lower or upper level).
            if (!HasStairOnLevel(context, level))
                return;

            foreach (var tr in context.Plan.StairTransitions)
            {
                // Stairwell exists on both the lower and upper level of each transition.
                if (tr.LowerLevel != level && tr.LowerLevel + 1 != level)
                    continue;

                if (tr.Ix < 0 || tr.Ix >= levelWidth || tr.Iz < 0 || tr.Iz >= levelDepth)
                    continue;

                // Check if this cell is already claimed by another room (shouldn't be, but guard).
                if (roomAt != null && roomAt[tr.Ix, tr.Iz] >= 0)
                    continue;
                if (IsCut(context.Plan, level, tr.Ix, tr.Iz)) continue; // cutout

                var name = $"Stairwell_L{tr.LowerLevel}_to_L{tr.LowerLevel + 1}";
                var stairwellRoom = new RoomRegion(tr.Ix, tr.Iz, tr.Ix + 1, tr.Iz + 1, name, RoomType.Stairwell);
                var newIndex = rooms.Count;
                rooms.Add(stairwellRoom);

                if (roomAt != null)
                    roomAt[tr.Ix, tr.Iz] = newIndex;
            }
        }

        /// <summary>
        ///     Hands each blocked cell still unowned after stairwell injection to an adjacent ordinary room, so
        ///     the stair's forward cell is floor of a real room and gets walls like any other cell.
        /// </summary>
        private static void ClaimBlockedCells(
            List<RoomRegion> rooms, int[,] roomAt, HashSet<Vector2Int> blockedCells, int width, int depth,
            RoomSettings roomSettings)
        {
            foreach (var cell in blockedCells)
            {
                if (cell.x < 0 || cell.x >= width || cell.y < 0 || cell.y >= depth) continue;
                if (roomAt[cell.x, cell.y] >= 0) continue;

                var owner = AdjacentOrdinaryRoom(rooms, roomAt, cell, width, depth, roomSettings);
                if (owner >= 0)
                    roomAt[cell.x, cell.y] = owner;
            }
        }

        private static int AdjacentOrdinaryRoom(
            List<RoomRegion> rooms, int[,] roomAt, Vector2Int cell, int width, int depth,
            RoomSettings roomSettings)
        {
            var fallback = -1;
            foreach (var (dx, dz) in s_NeighbourOffsets)
            {
                var nx = cell.x + dx;
                var nz = cell.y + dz;
                if (nx < 0 || nx >= width || nz < 0 || nz >= depth) continue;

                var room = roomAt[nx, nz];
                if (room < 0 || rooms[room].RoomType == RoomType.Stairwell) continue;

                if (!ClaimBreaksAvoidRule(rooms, roomAt, cell, room, width, depth, roomSettings))
                    return room;

                if (fallback < 0)
                    fallback = room;
            }

            return fallback;
        }

        /// <summary>True when giving the cell to this room would make it touch a room an Avoid rule keeps apart.</summary>
        private static bool ClaimBreaksAvoidRule(
            List<RoomRegion> rooms, int[,] roomAt, Vector2Int cell, int room, int width, int depth,
            RoomSettings roomSettings)
        {
            if (roomSettings?.AdjacencyRules == null) return false;

            foreach (var (dx, dz) in s_NeighbourOffsets)
            {
                var nx = cell.x + dx;
                var nz = cell.y + dz;
                if (nx < 0 || nx >= width || nz < 0 || nz >= depth) continue;

                var owner = roomAt[nx, nz];
                if (owner >= 0 && owner != room && IsAvoidPair(rooms[room].RoomType, rooms[owner].RoomType, roomSettings))
                    return true;
            }

            return false;
        }

        private static bool IsAvoidPair(RoomType a, RoomType b, RoomSettings roomSettings)
        {
            foreach (var rule in roomSettings.AdjacencyRules)
                if (rule.Adjacency == AdjacencyType.Avoid && OtherEndOf(rule, a) == b)
                    return true;

            return false;
        }

        private static bool HasStairOnLevel(GenerationContext context, int level)
        {
            foreach (var tr in context.Plan.StairTransitions)
            {
                if (tr.LowerLevel == level || tr.LowerLevel + 1 == level)
                    return true;
            }
            return false;
        }

        /// <summary>
        ///     Removes interior walls on the stair entrance (lower level) and exit (upper level)
        ///     sides of stairwell rooms so the stairway is accessible from the adjacent room.
        /// </summary>
        private static void RemoveStairwellEntranceWalls(
            GenerationContext context,
            List<PlannedInteriorWallSegment> interiorWalls,
            List<RoomRegion> rooms,
            int levelWidth,
            int levelDepth,
            int level)
        {
            if (context.Plan.StairTransitions.Length == 0 || interiorWalls.Count == 0)
                return;

            // Find stairwell room indices on this level.
            var stairwellRoomIndices = CollectStairwellRoomIndices(rooms);
            if (stairwellRoomIndices.Count == 0)
                return;

            // For each stair transition, determine the open side based on stair direction.
            // Open side on lower level = entrance (stair faces this way).
            // Open side on upper level = exit (opposite direction).
            var openEdges = new HashSet<(int ix, int iz, bool isNorth)>();
            foreach (var tr in context.Plan.StairTransitions)
                AddTransitionOpenEdges(tr, level, levelWidth, levelDepth, openEdges);

            if (openEdges.Count == 0)
                return;

            // Remove interior walls that sit on open edges and involve a stairwell room.
            for (var i = interiorWalls.Count - 1; i >= 0; i--)
            {
                if (TryRemoveWallOnOpenEdge(interiorWalls[i], stairwellRoomIndices, openEdges))
                    interiorWalls.RemoveAt(i);
            }
        }

        private static HashSet<int> CollectStairwellRoomIndices(List<RoomRegion> rooms)
        {
            var indices = new HashSet<int>();
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].RoomType == RoomType.Stairwell)
                    indices.Add(i);
            return indices;
        }

        private static void AddTransitionOpenEdges(
            StairTransition tr, int level, int levelWidth, int levelDepth,
            HashSet<(int ix, int iz, bool isNorth)> openEdges)
        {
            if (tr.Ix < 0 || tr.Ix >= levelWidth || tr.Iz < 0 || tr.Iz >= levelDepth)
                return;

            var rot = NormalizeRotationY(tr.RotationY);

            // Each floor opens only its own side of the stair.
            if (tr.LowerLevel == level)
                AddOpenEdge(tr.Ix, tr.Iz, rot, isLower: true, openEdges);

            if (tr.LowerLevel + 1 == level)
                AddOpenEdge(tr.Ix, tr.Iz, rot, isLower: false, openEdges);
        }

        private static int NormalizeRotationY(float rotationY)
        {
            var rot = Mathf.RoundToInt(rotationY / 90f) * 90;
            return ((rot % 360) + 360) % 360; // Normalize to [0, 270].
        }

        private static bool TryRemoveWallOnOpenEdge(
            PlannedInteriorWallSegment wall,
            HashSet<int> stairwellRoomIndices,
            HashSet<(int ix, int iz, bool isNorth)> openEdges)
        {
            if (!stairwellRoomIndices.Contains(wall.RoomA) && !stairwellRoomIndices.Contains(wall.RoomB))
                return false;

            // The open-edge key is the seam's low cell plus its axis, the same mapping as SeamCellPair.
            var alongX = AxisOf(wall.Segment.Rotation) == WallRunAxis.AlongX;
            SeamCellPair(wall.Segment.Position, alongX, 0, out var low, out _);
            return openEdges.Contains((low.x, low.z, alongX));
        }

        private static void AddOpenEdge(int ix, int iz, int stairRot, bool isLower,
            HashSet<(int ix, int iz, bool isNorth)> openEdges)
        {
            // Entrance (lower level): open on the side the stair faces.
            // Exit (upper level): open on the opposite side.
            var dir = isLower ? stairRot : (stairRot + 180) % 360;
            switch (dir)
            {
                case 0:   openEdges.Add((ix, iz, true)); break;   // +Z edge
                case 180: openEdges.Add((ix, iz - 1, true)); break; // -Z edge (cell to south)
                case 90:  openEdges.Add((ix, iz, false)); break;   // +X edge
                case 270: openEdges.Add((ix - 1, iz, false)); break; // -X edge (cell to west)
            }
        }

    }
}
#endif
