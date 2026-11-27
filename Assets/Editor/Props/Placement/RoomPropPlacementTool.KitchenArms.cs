// Chains base units and places upper cabinets on the shaped run.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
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
