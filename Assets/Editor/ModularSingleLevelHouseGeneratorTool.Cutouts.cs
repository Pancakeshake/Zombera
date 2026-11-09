#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The plan the stair picker is currently filtering against (stair planning has no plan arg).</summary>
        private static GenerationPlan s_StairCutoutPlan;

        private static bool s_roofCutoutWarningLogged;

        /// <summary>Fills the per-level mask once, before stair planning; later passes only read it.</summary>
        private static void FillCutouts(GenerationContext context)
        {
            var plan = context.Plan;
            plan.FootprintCutoutOverride = context.Settings.FootprintCutoutOverride;
            s_StairCutoutPlan = plan;
            s_roofCutoutWarningLogged = false;

            plan.CutoutsByLevel = new List<RectInt>[plan.FloorCount];
            for (var level = 0; level < plan.FloorCount; level++)
            {
                var rects = new List<RectInt>();
                foreach (var rect in LargeFootprintCutouts(plan, context.ActiveTemplate, level))
                {
                    var clamped = ClampCutout(rect, plan, level);
                    if (clamped.width > 0 && clamped.height > 0)
                        rects.Add(clamped);
                }

                plan.CutoutsByLevel[level] = rects;
            }
        }

        private static RectInt ClampCutout(RectInt rect, GenerationPlan plan, int level)
        {
            var (width, depth) = LevelSize(plan, level);
            var x0 = Mathf.Clamp(rect.x, 0, width);
            var z0 = Mathf.Clamp(rect.y, 0, depth);
            var x1 = Mathf.Clamp(rect.x + rect.width, x0, width);
            var z1 = Mathf.Clamp(rect.y + rect.height, z0, depth);
            return new RectInt(x0, z0, x1 - x0, z1 - z0);
        }

        private static (int width, int depth) LevelSize(GenerationPlan plan, int level)
        {
            if (!plan.SkyscraperMode || plan.FloorWidths == null || level >= plan.FloorWidths.Length)
                return (plan.Width, plan.Depth);
            return (plan.FloorWidths[level], plan.FloorDepths[level]);
        }

        private static bool HasCuts(GenerationPlan plan, int level) =>
            plan?.CutoutsByLevel != null && level >= 0 && level < plan.CutoutsByLevel.Length &&
            plan.CutoutsByLevel[level] != null && plan.CutoutsByLevel[level].Count > 0;

        private static bool IsCut(GenerationPlan plan, int level, int x, int z)
        {
            if (plan?.CutoutsByLevel == null || level < 0 || level >= plan.CutoutsByLevel.Length)
                return false;
            var rects = plan.CutoutsByLevel[level];
            if (rects == null)
                return false;
            foreach (var rect in rects)
                if (x >= rect.x && x < rect.x + rect.width && z >= rect.y && z < rect.y + rect.height)
                    return true;
            return false;
        }

        /// <summary>A flight occupies both its levels, so a hole on either one rejects the cell.</summary>
        private static bool IsCutOnFlight(int lowerLevel, int x, int z)
        {
            var plan = s_StairCutoutPlan;
            if (plan == null) return false;
            return IsCut(plan, lowerLevel, x, z) || IsCut(plan, lowerLevel + 1, x, z);
        }

        /// <summary>A fixed core cannot dodge a cut, so the cut is dropped and logged rather than moving it.</summary>
        private static void DropCutoutsCoveringStairs(GenerationContext context)
        {
            var plan = context.Plan;
            if (plan.CutoutsByLevel == null) return;

            for (var level = 0; level < plan.CutoutsByLevel.Length; level++)
            {
                var rects = plan.CutoutsByLevel[level];
                if (rects == null || rects.Count == 0) continue;

                var (width, depth) = LevelSize(plan, level);
                for (var i = rects.Count - 1; i >= 0; i--)
                {
                    var rect = rects[i];
                    if (!CoversStair(plan, rect, level, width, depth)) continue;
                    Debug.LogWarning("[Cutouts] dropped L" + level + " cut " + rect.x + "," + rect.y + " "
                                     + rect.width + "x" + rect.height
                                     + ": it covers a stair cell, foot or landing.");
                    rects.RemoveAt(i);
                }
            }
        }

        private static bool CoversStair(GenerationPlan plan, RectInt rect, int level, int width, int depth)
        {
            foreach (var transition in plan.StairTransitions)
            {
                if (transition.LowerLevel != level && transition.LowerLevel + 1 != level)
                    continue;
                if (Covers(rect, transition.Ix, transition.Iz))
                    return true;
                if (!TryGetForwardNeighborCell(transition.Ix, transition.Iz, transition.RotationY, width, depth,
                        out var fx, out var fz))
                    continue;
                if (Covers(rect, fx, fz))
                    return true;
                // The landing is the cell behind the flight, opposite its facing.
                if (Covers(rect, transition.Ix - (fx - transition.Ix), transition.Iz - (fz - transition.Iz)))
                    return true;
            }

            return false;
        }

        private static bool Covers(RectInt rect, int x, int z) =>
            x >= rect.x && x < rect.x + rect.width && z >= rect.y && z < rect.y + rect.height;

        /// <summary>Template placement seeds cut cells as occupied so the orphan pass never hands them out.</summary>
        private static int SeedCutoutCells(GenerationPlan plan, int level, bool[,] occupied, int width, int depth)
        {
            if (!HasCuts(plan, level)) return 0;

            var seeded = 0;
            foreach (var rect in plan.CutoutsByLevel[level])
                for (var x = rect.x; x < rect.x + rect.width; x++)
                for (var z = rect.y; z < rect.y + rect.height; z++)
                {
                    if (x < 0 || x >= width || z < 0 || z >= depth || occupied[x, z]) continue;
                    occupied[x, z] = true;
                    seeded++;
                }

            return seeded;
        }

        /// <summary>Large-program claim loops write through owned cells; clear cuts afterwards and clip rects.</summary>
        private static void ClipLargeRoomsToCutouts(GenerationPlan plan, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            if (!HasCuts(plan, level)) return;

            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                if (IsCut(plan, level, x, z))
                    roomAt[x, z] = -1;

            for (var i = 0; i < rooms.Count; i++)
                ClipRoomToOwnedCells(rooms, i, roomAt, width, depth);
        }

        private static void ClipRoomToOwnedCells(List<RoomRegion> rooms, int index, int[,] roomAt, int width, int depth)
        {
            var ix0 = width; var iz0 = depth; var ix1 = -1; var iz1 = -1;
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
            {
                if (roomAt[x, z] != index) continue;
                if (x < ix0) ix0 = x;
                if (z < iz0) iz0 = z;
                if (x > ix1) ix1 = x;
                if (z > iz1) iz1 = z;
            }

            // A room whose every cell was cut keeps its rect: it still owns no cell, but its index stays valid.
            if (ix1 < 0) return;
            var room = rooms[index];
            rooms[index] = new RoomRegion(ix0, iz0, ix1 + 1, iz1 + 1, room.Name, room.RoomType);
        }

        private static void RingCellIndex(int index, int width, int depth, out int ix, out int iz)
        {
            if (index < width) { ix = index; iz = 0; return; }
            if (index < 2 * width) { ix = index - width; iz = depth - 1; return; }
            if (index < 2 * width + depth) { ix = 0; iz = index - 2 * width; return; }
            ix = width - 1; iz = index - 2 * width - depth;
        }

        /// <summary>Suppresses cut-facing ring pieces (draws already spent) and adds the owned/cut seam walls.</summary>
        private static void ApplyCutoutsToLevelWalls(GenerationContext context, LevelWallPlan levelPlan,
            int width, int depth, HashSet<(Vector2Int owned, Vector2Int outside)> vehicleDoors,
            HashSet<(Vector2Int owned, Vector2Int outside)> openEdges)
        {
            var plan = context.Plan;
            var level = levelPlan.Level;
            if (!HasCuts(plan, level)) return;

            for (var i = 0; i < levelPlan.Segments.Count; i++)
            {
                var segment = levelPlan.Segments[i];
                RingCellIndex(i, width, depth, out var ix, out var iz);
                if (!IsCut(plan, level, ix, iz)) continue;
                levelPlan.Segments[i] = new PlannedPerimeterSegment(segment.Segment, segment.SegmentIndex,
                    false, false, isNoWall: true);
            }

            AppendCutSeams(context, levelPlan, width, depth, vehicleDoors, openEdges);
        }

        private static void AppendCutSeams(GenerationContext context, LevelWallPlan levelPlan, int width, int depth,
            HashSet<(Vector2Int owned, Vector2Int outside)> vehicleDoors,
            HashSet<(Vector2Int owned, Vector2Int outside)> openEdges)
        {
            var plan = context.Plan;
            var level = levelPlan.Level;
            var wallY = levelPlan.WallY;
            var pendingDoors = new HashSet<(Vector2Int owned, Vector2Int cut)>();
            foreach (var (owned, cut) in LargeCutoutDoors(plan, context.ActiveTemplate, level))
                pendingDoors.Add((owned, cut));
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
            {
                if (x + 1 < width) AddCutSeamIfNeeded(context, levelPlan, level, wallY, x, z, x + 1, z, pendingDoors, vehicleDoors, openEdges);
                if (z + 1 < depth) AddCutSeamIfNeeded(context, levelPlan, level, wallY, x, z, x, z + 1, pendingDoors, vehicleDoors, openEdges);
            }

            foreach (var (owned, cut) in pendingDoors)
                Debug.LogWarning("[Cutouts] dropped L" + level + " cut door " + owned.x + "," + owned.y
                                 + " -> " + cut.x + "," + cut.y + ": not an owned/cut edge on that level.");
        }

        private static void AddCutSeamIfNeeded(GenerationContext context, LevelWallPlan levelPlan, int level,
            float wallY, int ax, int az, int bx, int bz,
            HashSet<(Vector2Int owned, Vector2Int cut)> pendingDoors,
            HashSet<(Vector2Int owned, Vector2Int outside)> vehicleDoors,
            HashSet<(Vector2Int owned, Vector2Int outside)> openEdges)
        {
            var plan = context.Plan;
            var aCut = IsCut(plan, level, ax, az);
            var bCut = IsCut(plan, level, bx, bz);
            if (aCut == bCut) return;

            var owned = aCut ? (bx, bz) : (ax, az);
            var cut = aCut ? (ax, az) : (bx, bz);
            var seamWindow = UsesLargeProgram(context.ActiveTemplate)
                ? LargeCutSeamWindow(context, level, new Vector2Int(owned.Item1, owned.Item2),
                    new Vector2Int(cut.Item1, cut.Item2))
                : null; // large-program dispatch
            var isWindow = UsesRestaurantProgram(context.ActiveTemplate)
                ? context.Prefabs.Window != null &&
                  RestaurantCutWindow(level, owned, cut) // restaurant dispatch
                : UsesLibraryProgram(context.ActiveTemplate)
                ? context.Prefabs.Window != null &&
                  IsLibraryWindowEdge(new Vector2Int(owned.Item1, owned.Item2),
                      new Vector2Int(cut.Item1, cut.Item2)) // library dispatch
                : context.Prefabs.Window != null
                  && (seamWindow ?? (context.Settings.WindowChance > 0f
                                     && (!IsCommercialSnapType(context) || owned.Item2 != cut.Item2)
                                     && context.Random.Value01() < context.Settings.WindowChance));
            var isDoor = pendingDoors.Remove((new Vector2Int(owned.Item1, owned.Item2),
                new Vector2Int(cut.Item1, cut.Item2)));
            var isVehicleDoor = false;
            var isOpenEdge = false;
            if (isDoor)
            {
                isWindow = false;
                if (level == 0)
                    context.Settings.GroundDoorCount++;
                isVehicleDoor = vehicleDoors.Remove((new Vector2Int(owned.Item1, owned.Item2),
                    new Vector2Int(cut.Item1, cut.Item2)));
            }
            else
                isOpenEdge = openEdges.Remove((new Vector2Int(owned.Item1, owned.Item2),
                    new Vector2Int(cut.Item1, cut.Item2)));

            levelPlan.CutSegments.Add(new PlannedCutSegment(
                BuildCutWall(owned, cut, wallY), owned, cut, isOpenEdge ? false : isWindow, isDoor,
                isVehicleDoor, isOpenEdge));
        }

        /// <summary>Seam wall positioned and faced like a ring wall: forward points into the owned cell.</summary>
        private static WallSegment BuildCutWall((int ix, int iz) owned, (int ix, int iz) cut, float wallY)
        {
            var ox = owned.ix * CellSize;
            var oz = owned.iz * CellSize;
            if (cut.ix > owned.ix)
                return new WallSegment(new Vector3(ox + CellSize * 0.5f - WallInset, wallY, oz),
                    Quaternion.Euler(0f, -90f, 0f));
            if (cut.ix < owned.ix)
                return new WallSegment(new Vector3(ox - CellSize * 0.5f + WallInset, wallY, oz),
                    Quaternion.Euler(0f, 90f, 0f));
            if (cut.iz > owned.iz)
                return new WallSegment(new Vector3(ox, wallY, oz + CellSize * 0.5f - WallInset),
                    Quaternion.Euler(0f, 180f, 0f));
            return new WallSegment(new Vector3(ox, wallY, oz - CellSize * 0.5f + WallInset),
                Quaternion.identity);
        }

        /// <summary>Drops ground-door picks that face a cut cell and keeps the declared count truthful.</summary>
        private static void RemoveCutFacingDoors(GenerationPlan plan, GeneratorSettings settings, int level,
            int width, int depth, HashSet<int> doors)
        {
            if (!HasCuts(plan, level)) return;

            var removed = RemoveCutFacingSegments(plan, level, width, depth, doors);
            if (removed > 0 && settings != null)
                settings.GroundDoorCount = Mathf.Max(0, settings.GroundDoorCount - removed);
        }

        private static int RemoveCutFacingSegments(GenerationPlan plan, int level, int width, int depth,
            HashSet<int> segments)
        {
            if (!HasCuts(plan, level)) return 0;

            var removed = 0;
            foreach (var index in new List<int>(segments))
            {
                RingCellIndex(index, width, depth, out var ix, out var iz);
                if (!IsCut(plan, level, ix, iz)) continue;
                segments.Remove(index);
                removed++;
            }

            return removed;
        }

        /// <summary>Nulls the lookup cell a cut-facing segment opens onto; the pickers already skip nulls.</summary>
        private static void HideCutCells(GenerationPlan plan, int level, RoomType?[,] roomTypeAtCell)
        {
            if (!HasCuts(plan, level)) return;

            var width = roomTypeAtCell.GetLength(0);
            var depth = roomTypeAtCell.GetLength(1);
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                if (IsCut(plan, level, x, z))
                    roomTypeAtCell[x, z] = null;
        }

        /// <summary>The last-resort door pick, with cut-facing ring segments removed from its pool.</summary>
        private static HashSet<int> PickUniqueDoorIndicesExcludingCut(GenerationPlan plan, int totalSegments,
            int width, int depth, int doorCount, GenerationRandom random)
        {
            if (!HasCuts(plan, 0))
                return PickUniqueIndices(totalSegments, doorCount, random);

            var pool = new HashSet<int>();
            for (var i = 0; i < totalSegments; i++)
            {
                RingCellIndex(i, width, depth, out var ix, out var iz);
                if (!IsCut(plan, 0, ix, iz))
                    pool.Add(i);
            }

            return PickUniqueIndicesFromSet(pool, Mathf.Min(doorCount, pool.Count), random);
        }

        /// <summary>Single-assembly roofs cannot follow a notch; say so once rather than silently.</summary>
        private static void LogRoofCutoutsIgnored(GenerationPlan plan)
        {
            if (s_roofCutoutWarningLogged || !HasCuts(plan, plan.FloorCount - 1)) return;
            s_roofCutoutWarningLogged = true;
            Debug.LogWarning("[Cutouts] cut-outs are ignored for the roof: this style is one scaled roof assembly.");
        }

        /// <summary>An owned/cut cell seam wall. Cells are carried so the lab needs no geometry guess.</summary>
        private readonly struct PlannedCutSegment
        {
            public readonly WallSegment Segment;
            public readonly (int ix, int iz) Owned;
            public readonly (int ix, int iz) Cut;
            public readonly bool IsWindow;
            public readonly bool IsDoor;
            /// <summary>An existing cut door marked as a vehicle door; the door count and draw are unchanged.</summary>
            public readonly bool IsVehicleDoor;
            /// <summary>No solid wall on this owned/cut edge; the seam and its draw are unchanged.</summary>
            public readonly bool IsOpenEdge;

            public PlannedCutSegment(WallSegment segment, (int ix, int iz) owned, (int ix, int iz) cut,
                bool isWindow, bool isDoor, bool isVehicleDoor = false, bool isOpenEdge = false)
            {
                Segment = segment;
                Owned = owned;
                Cut = cut;
                IsWindow = isWindow;
                IsDoor = isDoor;
                IsVehicleDoor = isVehicleDoor;
                IsOpenEdge = isOpenEdge;
            }
        }
    }

    /// <summary>See ModularSingleLevelHouseGeneratorTool.Regenerate.cs.</summary>
    public sealed partial class GeneratorSettings
    {
        /// <summary>
        ///     Lab-only per-level footprint holes. Production never sets it; the lab maps --cutout here so a
        ///     synthetic notch can exercise the mask before a real lot type returns one.
        /// </summary>
        internal List<(int Level, RectInt Rect)> FootprintCutoutOverride;
    }
}
#endif
