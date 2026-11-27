// Plans shaped runs and assembles the kitchen in the room.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     The SHAPED-KITCHEN builder: a corner unit seated from the room, an arm chained outward from it along
    ///     each wall, and the wall cupboards hung over each arm.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     GATED BY <see cref="RoomPlacementRequest.RandomiseLayout"/>. With the flag off this file is unreachable
    ///     and every room still gets the single-wall run it got before; see the branch at the top of
    ///     <c>PlaceFittedRun</c>.
    ///     </para>
    ///     <para>
    ///     THE CORNER UNIT IS THE ONLY PIECE WHOSE POSITION COMES FROM THE ROOM RATHER THAN FROM A NEIGHBOUR, and
    ///     it is placed by TWO SOCKETS rather than by arithmetic on measured bounds. Seat its back socket on the
    ///     back wall's plane and its wall-side socket on the perpendicular wall's plane and the piece is fixed:
    ///     two independent constraints, one axis of freedom removed each. The arithmetic alternative was tried
    ///     first, in the reference test, and seated the corner 0.7805 m outside the room — because the corner
    ///     cabinet's pivot sits on a different corner of its box from a straight cabinet's.
    ///     </para>
    ///     <para>
    ///     EVERY ARM THEN CHAINS OUTWARD FROM THAT CORNER, and the arms chain in OPPOSITE socket directions. A
    ///     cabinet's facing and its run direction are tied together — put the back on a wall and the cabinet's
    ///     local +X maps to that wall's run direction — so a Left-onto-Right chain advances one way and a
    ///     Right-onto-Left chain advances the other. The back-wall arm mates <c>SnapSocket_Right</c> onto the
    ///     corner's <c>SnapSocket_Left</c>; the arm on the perpendicular wall mates <c>SnapSocket_Left</c> onto the
    ///     corner's <c>SnapSocket_FrontRight</c>. That is not a workaround, it is what makes the turn come out of
    ///     the sockets — measured at 89.99998 degrees in <c>artifacts/kitchen-l-turn.txt</c> rather than from a
    ///     hardcoded 90.
    ///     </para>
    ///     <para>
    ///     NOTHING HERE IS CORRECTED AFTERWARDS. The straight path chains from a nominal point and then slides and
    ///     clamps the whole run into the room, which is safe because there is nothing for it to line up with. An
    ///     arm has a corner unit at one end and a doorway at the other, so it is measured instead: every gap is
    ///     reported in world coordinates after the fact, and a builder that had to move an arm would be a builder
    ///     whose chain is wrong.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacementTool
    {
        /// <summary>Plans and builds a straight, L-shaped or U-shaped kitchen for one room.</summary>
        private static PlacementResult PlaceShapedKitchen(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette,
            RoomPlacementRequest request, List<RoomPropModule> modules, int seed)
        {
            var result = new PlacementResult();

            // SALT 0: THE SEED ALONE DRIVES THE SHAPE. The request already carries the seed the caller chose, and
            // passing it here as well mixed it into its own hash — a layout that varied with the seed twice over,
            // for no gain and one more thing to reason about when a room did not reproduce.
            var plan = RoomPropPlacer.PlanAccessibleKitchen(request, modules, palette.jointOverlap,
                palette.runDepth, IndexOfRole(modules, RoomPropRole.Island), 0);

            Debug.Log($"[PropPlacement] {room.Label}: {plan.Note}");
            if (plan.IslandReason != null)
                Debug.Log($"[PropPlacement] {room.Label}: no island — {plan.IslandReason}");

            if (!plan.Ok)
            {
                result.Reason = $"no shaped kitchen: {plan.Note}";
                Debug.LogWarning($"[PropPlacement] {room.Label} left EMPTY: {result.Reason}.");
                return result;
            }

            var container = ReplaceContainer(session, room);
            var root = session.Root.transform;
            var runs = RoomPropPlacer.BuildWallRuns(request);
            var seams = new List<string>(64);

            var built = new List<GameObject>(32);
            var uppers = new List<GameObject>(32);
            var upperPrefabs = new List<string>(32);
            var armUnits = new List<List<GameObject>>(plan.Arms.Count);
            var worstSeam = 0f;

            // ── 1. THE CORNER UNIT, seated from the room ─────────────────────────────────────────────────────
            var corner = plan.Kind == RoomPropPlacer.LayoutKind.Straight
                ? null
                : SeatCornerUnit(container.transform, palette, modules, plan.CornerModuleIndex,
                    plan.Corner, runs, room, root, true, seams, "corner");

            if (plan.Kind != RoomPropPlacer.LayoutKind.Straight && corner == null)
            {
                result.Reason = "the corner unit could not be seated, so the shape was not built";
                Debug.LogWarning($"[PropPlacement] {room.Label}: {result.Reason}");
                return result;
            }

            // ── 2. ONE ARM PER WALL, chained outward from the corner ─────────────────────────────────────────
            for (var i = 0; i < plan.Arms.Count; i++)
            {
                var units = ChainArm(container.transform, palette, modules, plan.Arms[i], runs, room, root,
                    corner, seams, ref worstSeam);

                if (units.Count == 0)
                {
                    result.Reason = $"arm {i} on wall {plan.Arms[i].WallId} built nothing";
                    Debug.LogWarning($"[PropPlacement] {room.Label}: {result.Reason}");
                    return result;
                }

                armUnits.Add(units);
                built.AddRange(units);
            }

            // ── 3. THE WALL CUPBOARDS, one row per arm, hung off the base run beneath it ──────────────────────
            var counterY = WorktopOf(built);
            var undersideY = counterY + Splashback;

            if (corner != null)
            {
                var wallCorner = SeatWallCornerUnit(container.transform, palette, modules, plan, runs, room, root,
                    undersideY, corner.transform.rotation, seams);
                if (wallCorner != null)
                {
                    uppers.Add(wallCorner);
                    upperPrefabs.Add(modules[plan.WallCornerModuleIndex].Prefab);
                }
            }

            for (var i = 0; i < plan.Arms.Count; i++)
            {
                var arm = plan.Arms[i];
                var wallRun = WallRunById(runs, arm.WallId);
                var wallPoint = room.ToWorld(root, PointOnWall(arm.WallId, 0f, arm.WallCoord));
                var before = uppers.Count;

                var hung = PlaceFittedUppers(container.transform, palette, modules, arm.WallId, arm.WallCoord,
                    arm.Pieces, plan.Family, room, root, armUnits[i][0].transform.rotation, wallPoint, counterY,
                    undersideY, wallRun, seams, upperPrefabs);

                uppers.AddRange(hung);
                var armAxis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);
                AlignUppersToCorner(uppers, before, armUnits[i], corner, armAxis, seams);
                TrimUppersPastArm(uppers, before, arm, runs, room, root, seams);
            }

            // ── 4. THE HOB AND ITS HOOD, on the arm with the most worktop to straddle ─────────────────────────
            GameObject hob = null;
            if (plan.HobArmIndex >= 0 && plan.HobArmIndex < armUnits.Count)
            {
                var arm = plan.Arms[plan.HobArmIndex];
                var wallRun = WallRunById(runs, arm.WallId);
                var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);
                var inward = new Vector3(wallRun.InwardNormal.x, 0f, wallRun.InwardNormal.y);
                var row = armUnits[plan.HobArmIndex];

                var hobSlot = PickHobSeam(row, axis);
                hob = PlaceHobOnCabinet(container.transform, palette, modules, row, hobSlot, axis, seed, seams);

                if (hob != null && hobSlot >= 0 && hobSlot + 1 < row.Count)
                    HangHoodOverHob(container.transform, palette, modules, row, hobSlot, hob, axis, inward,
                        row[0].transform.rotation, seed, seams, uppers, upperPrefabs);
            }

            // ── 5. THE BASIN AND THE FREE-STANDING PIECES ────────────────────────────────────────────────────
            var basin = PlaceBasinInSink(container.transform, palette, modules, built, seed, seams);

            var freestanding = PlaceFittedFreestanding(container.transform, palette, modules, plan.Freestanding,
                plan.StorageWallId, request, room, root);

            // ── 5b. THE ISLAND, on the longest arm's wall, when the draw and the room both allow it ──────────
            var island = new List<GameObject>(8);
            if (TryPlanIslandOnLongestArm(request, palette, modules, plan, seed, seams, out var islandPlan))
                island = PlaceIsland(container.transform, palette, modules, islandPlan, request, room, root, seed,
                    seams);

            // ── 6. WHAT WAS ACTUALLY BUILT, measured ─────────────────────────────────────────────────────────
            var placed = built.Count + uppers.Count + freestanding.Count + island.Count + (hob != null ? 1 : 0) +
                         (basin != null ? 1 : 0);
            result.Placements = new List<RoomPropPlacement>(0);
            result.Placed = placed;
            result.Ok = placed > 0;
            result.Reason = result.Ok
                ? $"{plan.Kind} kitchen: {built.Count} base + {uppers.Count} wall + " +
                  $"{(hob != null ? 1 : 0)} hob + {(basin != null ? 1 : 0)} basin + " +
                  $"{island.Count} island + {freestanding.Count} free-standing = {placed} prop(s), " +
                  $"style {plan.Family ?? "mixed"}, worst joint {worstSeam * Mm:F3} mm"
                : "the plan produced nothing";

            Debug.Log($"[PropPlacement] {result.Reason} (seed={seed}, shape={plan.Kind}, " +
                      $"arms={plan.Arms.Count}, run={plan.TotalRun:F2} m)");

            WriteShapedReport(room, plan, built, armUnits, uppers, freestanding, corner, hob, basin, seams,
                worstSeam);
            return result;
        }

        /// <summary>
        ///     Plans an island against the wall of the kitchen's longest arm, and says why when it will not.
        /// </summary>
        /// <remarks>
        ///     THE LONGEST ARM, because the island is centred on the stretch of wall the kitchen uses and a bar
        ///     opposite a 1 m stub would hang off the end of it. The island runs parallel to that wall, in the
        ///     middle of the free space between the run's front and the wall behind the seating.
        /// </remarks>
        private static bool TryPlanIslandOnLongestArm(
            in RoomPlacementRequest request, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.ShapedKitchenPlan plan, int seed, List<string> seams,
            out RoomPropPlacer.PlannedIsland islandPlan)
        {
            islandPlan = default;

            var best = -1;
            var longest = 0f;
            for (var i = 0; i < plan.Arms.Count; i++)
                if (plan.Arms[i].Length > longest)
                {
                    longest = plan.Arms[i].Length;
                    best = i;
                }

            if (best < 0)
                return false;

            var arm = plan.Arms[best];
            var runs = RoomPropPlacer.BuildWallRuns(request);
            var wallRun = WallRunById(runs, arm.WallId);
            if (wallRun.Id != arm.WallId)
                return false;

            if (!RoomPropPlacer.TryPlanIsland(request, modules, plan.Family, wallRun, arm.From, arm.To,
                    palette.runDepth, seed, out islandPlan, out var reason))
            {
                seams.Add($"  no island — {reason}");
                return false;
            }

            if (!RoomPropPlacer.HasKitchenIslandAccess(request, modules, plan, palette.runDepth, islandPlan))
            {
                seams.Add("  no island — insufficient access around the island and stools");
                return false;
            }

            seams.Add($"  {islandPlan.Note}");
            return true;
        }

    }
}
#endif
