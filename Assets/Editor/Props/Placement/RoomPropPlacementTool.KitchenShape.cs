// Seats the corner cabinets against the measured room walls.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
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

    }
}
#endif
