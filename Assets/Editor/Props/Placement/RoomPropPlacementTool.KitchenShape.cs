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
            var plan = RoomPropPlacer.TryPlanShapedKitchen(request, modules, palette.jointOverlap,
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
            var runs = RoomPropPlacer.BuildWallRuns(request.Interior);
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
            var runs = RoomPropPlacer.BuildWallRuns(request.Interior);
            var wallRun = WallRunById(runs, arm.WallId);
            if (wallRun.Id != arm.WallId)
                return false;

            if (RoomPropPlacer.TryPlanIsland(request, modules, plan.Family, wallRun, arm.From, arm.To,
                    palette.runDepth, seed, out islandPlan, out var reason))
            {
                seams.Add($"  {islandPlan.Note}");
                return true;
            }

            seams.Add($"  no island — {reason}");
            return false;
        }

        /// <summary>
        ///     Seats a corner cabinet in its corner from the two wall planes, and returns it or null.
        /// </summary>
        /// <remarks>
        ///     THE WALL-SIDE SOCKET IS CHOSEN BY MEASUREMENT, NOT BY NAME. The pack carries <c>WallLeft</c> and
        ///     <c>WallRight</c> because which of a corner cabinet's two X faces is the wall side depends on which
        ///     way the L turns; the forced rotation decides it, so exactly one of them belongs on the wall. Both are
        ///     tried and the one that leaves the carcass INSIDE THE ROOM is kept — the other seats a socket
        ///     perfectly on the plane and stands the whole piece in the next room, which every joint measurement
        ///     would report as zero error.
        /// </remarks>
        private static GameObject SeatCornerUnit(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules, int moduleIndex,
            in RoomPropPlacer.PlannedCorner corner, List<WallRun> runs, RoomScan.RoomCandidate room, Transform root,
            bool seatOnFloor, List<string> seams, string label)
        {
            if (moduleIndex < 0 || moduleIndex >= modules.Count)
            {
                seams.Add($"  !! no {label} unit in the palette");
                return null;
            }

            var zWallId = corner.BackOn == RoomPropPlacer.CornerBackWall.AlongZ
                ? corner.BackWallId
                : corner.OtherWallId;
            var xWallId = corner.BackOn == RoomPropPlacer.CornerBackWall.AlongZ
                ? corner.OtherWallId
                : corner.BackWallId;

            var zRun = WallRunById(runs, zWallId);
            var xRun = WallRunById(runs, xWallId);
            if (zRun.Id != zWallId || xRun.Id != xWallId)
            {
                seams.Add($"  !! corner walls {zWallId}/{xWallId} are not this room's");
                return null;
            }

            // THE SAME ROTATION THE PLANNER ACCEPTED, rebuilt from the two runs rather than carried, so the piece
            // and the decision that admitted it cannot disagree.
            if (!RoomPropPlacer.CornerUnitRotation(zRun.InwardNormal, xRun.InwardNormal, out var rotation, out _))
            {
                seams.Add($"  !! no rotation seats a {label} unit in this corner");
                return null;
            }

            if (!RoomPropPlacer.NotchFacesIntoRoom(rotation, zRun.InwardNormal, xRun.InwardNormal))
            {
                seams.Add($"  !! the {label} unit's notch would face the plaster");
                return null;
            }

            var backRun = WallRunById(runs, corner.BackWallId);
            var otherRun = WallRunById(runs, corner.OtherWallId);
            var backInward = new Vector3(backRun.InwardNormal.x, 0f, backRun.InwardNormal.y);
            var otherInward = new Vector3(otherRun.InwardNormal.x, 0f, otherRun.InwardNormal.y);

            var backPoint = room.ToWorld(root,
                CornerWallPoint(corner.BackWallId, corner.CornerPoint, backRun.WallCoord));
            var otherPoint = room.ToWorld(root,
                CornerWallPoint(corner.OtherWallId, corner.CornerPoint, otherRun.WallCoord));

            var instance = InstantiateProp(container, palette, modules[moduleIndex]);
            if (instance == null)
                return null;

            if (!PropSnapSockets.TrySeatSocketOnPlane(instance.transform, PropSnapSockets.SocketBack, backPoint,
                    backInward, rotation))
            {
                seams.Add($"  !! '{modules[moduleIndex].Prefab}' has no {PropSnapSockets.SocketBack}");
                Object.DestroyImmediate(instance);
                return null;
            }

            var seatedOnBack = instance.transform.position;
            var picked = (string)null;
            var bestInside = float.NegativeInfinity;
            var bestPosition = Vector3.zero;

            foreach (var socket in new[] { PropSnapSockets.SocketWallRight, PropSnapSockets.SocketWallLeft })
            {
                instance.transform.position = seatedOnBack;
                if (!PropSnapSockets.TrySeatSocketOnPlane(instance.transform, socket, otherPoint, otherInward,
                        rotation))
                    continue;

                // HOW FAR THE CARCASS ENDS UP ON THE ROOM'S SIDE OF THE OTHER WALL. The correct socket leaves the
                // body a whole 0.78 m inside it; the wrong one leaves it a whole 0.78 m outside.
                var inside = Vector3.Dot(BoundsOf(instance).center - otherPoint, otherInward);
                if (inside <= bestInside)
                    continue;

                bestInside = inside;
                picked = socket;

                // THE POSE IS REMEMBERED, NOT JUST THE SOCKET. The loop leaves the transform wherever the LAST
                // candidate put it, which is the rejected one — so recording only the winner's name reported a
                // corner correctly seated on `WallRight` while the object itself stood 0.78 m outside the room,
                // and every arm then chained outward from there. Measured on the 4x3 kitchen: the corner box came
                // out at x 10.50..11.28 against a wall face at 10.50.
                bestPosition = instance.transform.position;
            }

            if (picked == null)
            {
                seams.Add($"  !! '{modules[moduleIndex].Prefab}' has neither wall socket");
                Object.DestroyImmediate(instance);
                return null;
            }

            instance.transform.position = bestPosition;

            // THE CORNER UNIT'S HEIGHT COMES FROM THE FLOOR, and everything chained onto it inherits that. The two
            // seating calls above move it along HORIZONTAL normals only, so without this the whole kitchen keeps
            // whatever height the container happened to hold — measured, every base unit 0.10 m low, worktop at
            // 1.02 against the 1.1168 the design calls for.
            if (seatOnFloor && !PropSnapSockets.TrySetSocketHeight(instance.transform, PropSnapSockets.SocketBack,
                    room.FloorY))
                seams.Add("  !! the corner unit has no back socket to take its floor height from");

            var placed = BoundsOf(instance);
            seams.Add($"  {label} '{modules[moduleIndex].Prefab}' seated on the corner of walls " +
                      $"{corner.BackWallId}/{corner.OtherWallId} at yaw {rotation.eulerAngles.y:F1}, " +
                      $"wall socket {picked}, carcass {bestInside * Mm:F1} mm inside the other wall");

            // THE BOX AND THE ROOM TEST ARE ONLY MEANINGFUL ONCE THE HEIGHT IS SET, so the wall corner reports them
            // from `SeatWallCornerUnit` after `TrySetSocketHeight` instead of printing a pre-height box here that
            // reads as a piece 2 m below the floor.
            if (seatOnFloor)
                ReportCornerBox(placed, room, seams, label);

            return instance;
        }

        /// <summary>States where a corner unit's box landed and whether that is inside the room.</summary>
        private static void ReportCornerBox(Bounds placed, RoomScan.RoomCandidate room, List<string> seams,
            string label)
        {
            seams.Add($"  {label} at x {placed.min.x:F3}..{placed.max.x:F3} " +
                      $"z {placed.min.z:F3}..{placed.max.z:F3} y {placed.min.y:F3}..{placed.max.y:F3}, " +
                      $"room x {room.Interior.xMin:F2}..{room.Interior.xMax:F2} " +
                      $"z {room.Interior.yMin:F2}..{room.Interior.yMax:F2} (room-local coordinates)");

            if (placed.min.x < room.Interior.xMin - 0.01f || placed.max.x > room.Interior.xMax + 0.01f ||
                placed.min.z < room.Interior.yMin - 0.01f || placed.max.z > room.Interior.yMax + 0.01f)
                seams.Add($"  !! the {label} unit stands OUTSIDE the room");
            else
                seams.Add($"  {label} unit is inside the room on both axes");
        }

        /// <summary>Hangs the wall-layer corner cabinet above the base one, at the cupboard underside.</summary>
        private static GameObject SeatWallCornerUnit(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.ShapedKitchenPlan plan, List<WallRun> runs, RoomScan.RoomCandidate room,
            Transform root, float undersideY, Quaternion baseRotation, List<string> seams)
        {
            var hung = SeatCornerUnit(container, palette, modules, plan.WallCornerModuleIndex, plan.Corner, runs,
                room, root, false, seams, "wall corner");

            if (hung == null)
            {
                seams.Add("  no wall corner unit, so the upper rows stop either side of the corner");
                return null;
            }

            // THE TWO LAYERS ARE TURNED AS ONE. A wall corner is the same L-shaped carcass as the base one, so it
            // is seated by the same two sockets — and then forced to the base corner's own rotation, because a
            // second derivation of the same yaw is a second chance to disagree about it.
            hung.transform.rotation = baseRotation;

            if (!PropSnapSockets.TrySetSocketHeight(hung.transform, PropSnapSockets.SocketBack, undersideY))
            {
                seams.Add("  !! the wall corner unit has no back socket to take its height from");
                return hung;
            }

            var box = BoundsOf(hung);
            seams.Add($"  wall corner underside set to y {undersideY:F4}, so the carcass is " +
                      $"y {box.min.y:F3}..{box.max.y:F3}");
            ReportCornerBox(box, room, seams, "wall corner");
            return hung;
        }

        /// <summary>
        ///     Chains one arm's base pieces outward from the corner unit, and returns them.
        /// </summary>
        /// <remarks>
        ///     THE MATE DIRECTION IS PER ARM AND IS NOT ARBITRARY. <paramref name="mateSocket" /> is the socket the
        ///     new piece offers to the run and <paramref name="handoffSocket" /> is the one it offers to its
        ///     successor; which is which follows from the direction the arm grows, and the two arms of an L grow in
        ///     opposite directions because their walls are perpendicular.
        /// </remarks>
        private static List<GameObject> ChainArm(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.ShapedArmPlan arm, List<WallRun> runs, RoomScan.RoomCandidate room, Transform root,
            GameObject corner, List<string> seams, ref float worstSeam)
        {
            var units = new List<GameObject>(16);
            var wallRun = WallRunById(runs, arm.WallId);
            var wallPoint = room.ToWorld(root, PointOnWall(arm.WallId, 0f, arm.WallCoord));
            var inward = new Vector3(wallRun.InwardNormal.x, 0f, wallRun.InwardNormal.y);

            // THE BACK-WALL ARM AND THE OTHER-WALL ARM CHAIN IN OPPOSITE SOCKET DIRECTIONS. See the class remarks:
            // this is a property of how a cabinet's facing ties to its run direction, not a preference.
            var matFromCorner = arm.IsBack ? PropSnapSockets.SocketLeft : PropSnapSockets.SocketFrontRight;
            var mateSocket = arm.IsBack ? PropSnapSockets.SocketRight : PropSnapSockets.SocketLeft;
            var handoffSocket = arm.IsBack ? PropSnapSockets.SocketLeft : PropSnapSockets.SocketRight;

            var cursor = corner != null
                ? PropSnapSockets.FindSocket(corner.transform, matFromCorner)
                : null;

            // A STRAIGHT RUN HAS NO CORNER TO CHAIN FROM, so its first piece is placed by its own Left socket at
            // the arm's start and every later piece mates onto that — the same chain the single-wall path uses.
            if (cursor == null)
                return ChainArmFromStart(container, palette, modules, arm, wallRun, room, root, wallPoint, inward,
                    seams, ref worstSeam);

            for (var i = 0; i < arm.Pieces.Count; i++)
            {
                var module = modules[arm.Pieces[i].ModuleIndex];
                var instance = InstantiateProp(container, palette, module);
                if (instance == null)
                {
                    seams.Add($"  !! could not resolve '{module.Prefab}'");
                    continue;
                }

                if (!PropSnapSockets.TryMateTo(instance.transform, mateSocket, cursor))
                {
                    seams.Add($"  !! could not mate '{module.Prefab}' on wall {arm.WallId}");
                    Object.DestroyImmediate(instance);
                    continue;
                }

                // AN APPLIANCE GETS THE SECOND CONSTRAINT, because it is deeper than a cabinet and would otherwise
                // stand its back through the plaster. The normal is the piece's OWN FORWARD, which is outward by
                // definition, so this stays correct whatever the front convention turns out to be.
                if (IsAppliance(module))
                    PropSnapSockets.TrySeatSocketOnPlane(instance.transform, PropSnapSockets.SocketBack, wallPoint,
                        instance.transform.forward, instance.transform.rotation);

                if (units.Count > 0)
                {
                    var from = PropSnapSockets.FindSocket(units[units.Count - 1].transform, handoffSocket);
                    var to = PropSnapSockets.FindSocket(instance.transform, mateSocket);
                    if (from != null && to != null)
                        worstSeam = Mathf.Max(worstSeam, Vector3.Distance(from.position, to.position));
                }

                units.Add(instance);
                cursor = PropSnapSockets.FindSocket(instance.transform, handoffSocket);

                if (cursor == null)
                {
                    seams.Add($"  !! '{module.Prefab}' has no {handoffSocket}, so the arm stops here");
                    break;
                }
            }

            var shift = SeatRunAgainstWall(units, wallPoint, inward);
            seams.Add(ArmVerdict(arm, units, wallRun, room, root) +
                      $"wall seat {shift * Mm:F1} mm");
            return units;
        }

        /// <summary>
        ///     Where an arm actually landed, against where it was planned, in the wall's own coordinates.
        /// </summary>
        /// <remarks>
        ///     THE MEASUREMENT THAT CATCHES AN ARM CHAINED FROM THE WRONG PLACE. Every joint in a socket-chained run
        ///     comes out at 0.002 mm, so a run that is internally perfect and standing half a metre outside the room
        ///     reports nothing wrong at all — which is exactly what happened when the corner unit was left at the
        ///     rejected seating pose and both arms were built outward from it. The planned interval and the built
        ///     one are two independent numbers, and printing both makes the difference visible.
        /// </remarks>
        private static string ArmVerdict(
            in RoomPropPlacer.ShapedArmPlan arm, List<GameObject> units, in WallRun wallRun,
            RoomScan.RoomCandidate room, Transform root)
        {
            var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);
            var measured = Span(units, axis);
            var from = Along(room.ToWorld(root, PointOnWall(arm.WallId, arm.From, arm.WallCoord)), axis);
            var to = Along(room.ToWorld(root, PointOnWall(arm.WallId, arm.To, arm.WallCoord)), axis);
            var lo = Mathf.Min(from, to);
            var hi = Mathf.Max(from, to);

            var outside = measured.x < lo - 0.02f || measured.y > hi + 0.02f;
            return $"  arm wall {arm.WallId} ({(arm.IsBack ? "back" : "other")}, " +
                   $"{(arm.CornerAtRunStart ? "+" : "-")}along): {units.Count} piece(s), " +
                   $"planned {lo:F3}..{hi:F3} ({hi - lo:F3} m), built {measured.x:F3}..{measured.y:F3} " +
                   $"({measured.y - measured.x:F3} m)" +
                   (outside ? "  !! OUTSIDE ITS OWN ARM" : ", within the arm") + ", ";
        }

        /// <summary>
        ///     Chains an arm that has no corner unit to start from — a straight run — from its own first piece.
        /// </summary>
        /// <remarks>
        ///     THE FIRST PIECE IS ALONG THE RUN FIRST AND ON THE WALL SECOND, in that order, because each call
        ///     moves the whole piece and the second must be free to correct the first. The chain preserves the back
        ///     plane, so seating the first piece fixes the depth for all of them; placing only the run axis would
        ///     leave the depth wherever the prefab's pivot happened to be.
        /// </remarks>
        private static List<GameObject> ChainArmFromStart(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.ShapedArmPlan arm, in WallRun wallRun, RoomScan.RoomCandidate room, Transform root,
            Vector3 wallPoint, Vector3 inward, List<string> seams, ref float worstSeam)
        {
            var units = new List<GameObject>(16);
            var previous = (GameObject)null;

            for (var i = 0; i < arm.Pieces.Count; i++)
            {
                var piece = arm.Pieces[i];
                var module = modules[piece.ModuleIndex];
                var instance = InstantiateProp(container, palette, module);
                if (instance == null)
                {
                    seams.Add($"  !! could not resolve '{module.Prefab}'");
                    continue;
                }

                // THE CURSOR IS THE PIECE'S OWN LEADING EDGE, and the wall's own yaw plus the pack's half-turn
                // gives a piece that faces into the room — the same correction the single-wall path applies and for
                // the same measured reason (every kitchen module reports frontIsNegativeZ = 0).
                var rotation = root.rotation * Quaternion.Euler(0f, module.FacingYaw(wallRun.Yaw), 0f) *
                               Quaternion.Euler(0f, FacingFlipDegrees, 0f);
                var at = room.ToWorld(root, PointOnWall(arm.WallId, piece.Cursor, arm.WallCoord));

                if (previous == null)
                {
                    if (!PropSnapSockets.TryPlaceSocketAt(instance.transform, PropSnapSockets.SocketLeft, at,
                            rotation))
                    {
                        seams.Add("  !! the first piece has no Left socket");
                        Object.DestroyImmediate(instance);
                        continue;
                    }

                    if (!PropSnapSockets.TrySeatSocketOnPlane(instance.transform, PropSnapSockets.SocketBack,
                            wallPoint, inward, instance.transform.rotation))
                        seams.Add("  !! the first piece has no Back socket to seat on the wall");
                }
                else
                {
                    var target = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft);
                    if (target == null ||
                        !PropSnapSockets.TryMateTo(instance.transform, PropSnapSockets.SocketRight, target))
                    {
                        seams.Add($"  !! could not mate '{module.Prefab}'");
                        Object.DestroyImmediate(instance);
                        continue;
                    }
                }

                if (IsAppliance(module))
                    PropSnapSockets.TrySeatSocketOnPlane(instance.transform, PropSnapSockets.SocketBack, wallPoint,
                        instance.transform.forward, instance.transform.rotation);

                if (previous != null)
                {
                    var from = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft);
                    var to = PropSnapSockets.FindSocket(instance.transform, PropSnapSockets.SocketRight);
                    if (from != null && to != null)
                        worstSeam = Mathf.Max(worstSeam, Vector3.Distance(from.position, to.position));
                }

                units.Add(instance);
                previous = instance;
            }

            var shift = SeatRunAgainstWall(units, wallPoint, inward);
            var outer = ClampRunToArm(units, arm, wallRun, room, root);
            seams.Add(ArmVerdict(arm, units, wallRun, room, root) +
                      $"wall seat {shift * Mm:F1} mm, along-wall {outer * Mm:F1} mm");
            return units;
        }

        /// <summary>
        ///     Slides a chained run along its wall until it lies inside THE ARM IT WAS PLANNED FOR.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     NOT THE ROOM. The chain places its first piece at the arm's start and grows BACKWARD from it, so the
        ///     run arrives hanging off the low end and has to be moved. Clamping it to the room's own extent is what
        ///     the single-wall path does, and it is wrong the moment the arm is a SUB-RANGE of the wall — which is
        ///     exactly what a door-free interval is. The run lands inside the room and inside a doorway.
        ///     </para>
        ///     <para>
        ///     MEASURED on <c>Residential_1_Bedroom_4x6_2</c>, whose 5.90 m kitchen has 29 doorways: an oven at
        ///     x 4.500..4.935 on a wall whose doorway blocks 3.883..5.283, and a fridge 4.500..5.300 in the same
        ///     doorway. Every joint measured 0.001 mm and the whole run was inside the room, so nothing in the
        ///     builder's own report could see it. The arm is the authority on where the run may be, because the arm
        ///     is what the doorway analysis produced.
        ///     </para>
        /// </remarks>
        private static float ClampRunToArm(
            List<GameObject> units, in RoomPropPlacer.ShapedArmPlan arm, in WallRun wallRun,
            RoomScan.RoomCandidate room, Transform root)
        {
            if (units.Count == 0)
                return 0f;

            var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);
            var measured = Span(units, axis);
            var from = Along(room.ToWorld(root, PointOnWall(arm.WallId, arm.From, arm.WallCoord)), axis);
            var to = Along(room.ToWorld(root, PointOnWall(arm.WallId, arm.To, arm.WallCoord)), axis);
            var lo = Mathf.Min(from, to);
            var hi = Mathf.Max(from, to);

            var shift = 0f;
            if (measured.x < lo)
                shift = lo - measured.x;
            else if (measured.y > hi)
                shift = hi - measured.y;

            if (Mathf.Abs(shift) < 1e-4f)
                return 0f;

            foreach (var piece in units)
                piece.transform.position += axis * shift;

            return shift;
        }

        /// <summary>
        ///     Slides this arm's upper row along its wall until it meets the corner unit.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE UPPER ROW IS LAID FROM NOMINAL SPANS AND THE BASE ROW IS LAID BY SOCKETS, so the two do not
        ///     start in the same place. A base arm grows from the corner unit by mating sockets, whose 5 mm inset
        ///     compounds at every joint; the stack is told where each base piece nominally begins, which is its
        ///     pitch less that inset. Measured on an L's short arm: the cupboards at z 5.20..6.63 and the wall
        ///     cupboards at 5.18..6.44, a 20 mm overhang at one end and 190 mm of bare wall at the other.
        ///     </para>
        ///     <para>
        ///     THE END THAT MATTERS IS THE CORNER END. A wall corner unit is fixed by the room, so the cupboards
        ///     have to meet IT; measured before this existed, the last cupboard on a 5.22 m arm stopped at x 9.04
        ///     with the wall corner unit standing at 9.72 — a 0.68 m hole in the upper row exactly where the eye
        ///     goes at a corner. Aligning the far end instead would have held that hole open and moved the other
        ///     one.
        ///     </para>
        ///     <para>
        ///     THE CORNER END IS FOUND BY MEASUREMENT, not from `CornerAtRunStart`: it is whichever end of each
        ///     row is nearer the corner unit's own pivot, so it stays right if an arm ever grows the other way.
        ///     </para>
        /// </remarks>
        private static void AlignUppersToCorner(
            List<GameObject> uppers, int fromIndex, List<GameObject> baseUnits, GameObject corner, Vector3 axis,
            List<string> seams)
        {
            if (corner == null || baseUnits == null || baseUnits.Count == 0 || uppers.Count <= fromIndex)
                return;

            var row = uppers.GetRange(fromIndex, uppers.Count - fromIndex);
            var cornerAlong = Along(corner.transform.position, axis);
            var baseSpan = Span(baseUnits, axis);
            var upperSpan = Span(row, axis);

            if (Mathf.Approximately(baseSpan.x, baseSpan.y) || Mathf.Approximately(upperSpan.x, upperSpan.y))
                return;

            var baseEnd = Mathf.Abs(baseSpan.x - cornerAlong) <= Mathf.Abs(baseSpan.y - cornerAlong)
                ? baseSpan.x
                : baseSpan.y;
            var upperEnd = Mathf.Abs(upperSpan.x - cornerAlong) <= Mathf.Abs(upperSpan.y - cornerAlong)
                ? upperSpan.x
                : upperSpan.y;

            var shift = baseEnd - upperEnd;
            if (Mathf.Abs(shift) < 1e-3f)
                return;

            foreach (var piece in row)
                piece.transform.position += axis * shift;

            seams.Add($"  upper row moved {shift * Mm:F1} mm along the wall to meet the corner unit");
        }

        /// <summary>
        ///     Removes the wall cupboards this arm hung past its own end, so an upper row cannot cross a doorway the
        ///     arm itself stopped short of.
        /// </summary>
        /// <remarks>
        ///     THE UPPER ROW IS LAID AT ITS OWN WIDTHS, not the base row's — a wall cupboard is 0.42 m and a sink
        ///     cabinet is 0.84 — so its far end does not coincide with the arm's by construction. Removing whole
        ///     pieces from the end leaves the row gapless; leaving them in would put a cupboard through a door.
        /// </remarks>
        private static void TrimUppersPastArm(
            List<GameObject> uppers, int fromIndex, in RoomPropPlacer.ShapedArmPlan arm, List<WallRun> runs,
            RoomScan.RoomCandidate room, Transform root, List<string> seams)
        {
            var wallRun = WallRunById(runs, arm.WallId);
            var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);
            var lo = Along(room.ToWorld(root, PointOnWall(arm.WallId, arm.From, arm.WallCoord)), axis);
            var hi = Along(room.ToWorld(root, PointOnWall(arm.WallId, arm.To, arm.WallCoord)), axis);
            var low = Mathf.Min(lo, hi) - 0.02f;
            var high = Mathf.Max(lo, hi) + 0.02f;

            for (var i = uppers.Count - 1; i >= fromIndex; i--)
            {
                var span = AlongSpan(BoundsOf(uppers[i]), axis);
                if (span.Lo >= low && span.Hi <= high)
                    continue;

                seams.Add($"  !  dropped upper '{uppers[i].name}' at {span.Lo:F3}..{span.Hi:F3}: " +
                          $"past the arm's {low:F3}..{high:F3}");
                Object.DestroyImmediate(uppers[i]);
                uppers.RemoveAt(i);
            }
        }

        /// <summary>A room-local point on a wall, at the along-wall coordinate of a room corner.</summary>
        private static Vector3 CornerWallPoint(int wallId, Vector2 cornerPoint, float wallCoord)
        {
            var runsAlongX = wallId == 0 || wallId == 2;
            return PointOnWall(wallId, runsAlongX ? cornerPoint.x : cornerPoint.y, wallCoord);
        }

        /// <summary>
        ///     A room-local point from an ALONG coordinate and an ACROSS one, where across is measured from the
        ///     wall's own plane rather than being the wall's coordinate.
        /// </summary>
        /// <remarks>
        ///     <see cref="PointOnWall"/> takes the wall's own plane coordinate, which is only the same thing as a
        ///     distance from it for a wall sitting at zero. An island stands at a measured distance INTO the room,
        ///     so it needs this rather than that.
        /// </remarks>
        private static Vector3 AcrossPoint(in WallRun run, float along, float across)
        {
            var runsAlongX = run.Id == 0 || run.Id == 2;
            return runsAlongX ? new Vector3(along, 0f, across) : new Vector3(across, 0f, along);
        }

        private static WallRun WallRunById(List<WallRun> runs, int wallId)
        {
            for (var i = 0; i < runs.Count; i++)
                if (runs[i].Id == wallId)
                    return runs[i];

            return default;
        }

        /// <summary>Index of the first module offering a role, or -1.</summary>
        private static int IndexOfRole(List<RoomPropModule> modules, RoomPropRole role)
        {
            for (var i = 0; i < modules.Count; i++)
                if (modules[i].IsValid && modules[i].Role == role)
                    return i;

            return -1;
        }

        /// <summary>
        ///     Writes the shaped kitchen's geometry: every arm's measured span, the wall seating per arm, and the
        ///     gaps the planner could not close.
        /// </summary>
        private static void WriteShapedReport(
            RoomScan.RoomCandidate room, in RoomPropPlacer.ShapedKitchenPlan plan, List<GameObject> built,
            List<List<GameObject>> armUnits, List<GameObject> uppers, List<GameObject> freestanding,
            GameObject corner, GameObject hob, GameObject basin, List<string> seams, float worstSeam)
        {
            var sb = new System.Text.StringBuilder(8192);
            sb.AppendLine($"== SHAPED KITCHEN — {room.Label} ==");
            sb.AppendLine($"   shape {plan.Kind}, {plan.Arms.Count} arm(s), total run {plan.TotalRun:F3} m");
            sb.AppendLine($"   style family {plan.Family ?? "(none)"} — base, wall and corner units share it");
            sb.AppendLine($"   corner unit {(plan.CornerModuleIndex >= 0 ? "yes" : "no")}, " +
                          $"wall corner {(plan.WallCornerModuleIndex >= 0 ? "yes" : "no")}, " +
                          $"hob arm {plan.HobArmIndex}");
            sb.AppendLine($"   plan: {plan.Note}");
            sb.AppendLine($"   worst joint = {worstSeam * Mm:F4} mm over {built.Count + uppers.Count} piece(s)");
            sb.AppendLine();

            for (var i = 0; i < plan.Arms.Count; i++)
            {
                var arm = plan.Arms[i];
                sb.AppendLine($"── ARM {i}: wall {arm.WallId} ({(arm.IsBack ? "back" : "other")}, " +
                              $"{(arm.CornerAtRunStart ? "+" : "-")}along) " +
                              $"{arm.From:F3}..{arm.To:F3} ({arm.Length:F3} m), " +
                              $"{(i < armUnits.Count ? armUnits[i].Count : 0)} piece(s) ──");
                if (i < armUnits.Count)
                    Append(sb, $"base on wall {arm.WallId}", armUnits[i], room);
            }

            if (corner != null)
                Append(sb, "CORNER UNIT", new List<GameObject> { corner }, room);
            if (hob != null)
                Append(sb, "HOB (on its joint)", new List<GameObject> { hob }, room);
            if (basin != null)
                Append(sb, "BASIN (in the sink cutout)", new List<GameObject> { basin }, room);

            Append(sb, "WALL (all arms)", uppers, room);
            Append(sb, "FREE", freestanding, room);

            sb.AppendLine("── NOTES ──");
            foreach (var s in seams)
                sb.AppendLine(s);

            System.IO.Directory.CreateDirectory("artifacts");
            System.IO.File.WriteAllText("artifacts/kitchen-shaped.txt", sb.ToString());
        }
    }
}
#endif
