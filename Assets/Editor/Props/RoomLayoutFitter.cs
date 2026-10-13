#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Pure geometry for stamping a hand-authored <see cref="RoomLayoutSet"/> into a generated room.
    ///     No instantiation, no Unity lifecycle and no asset access, so every rule here is unit-testable.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     All work happens in the BUILDING's local space, which is the space
    ///     <see cref="RoomVolume.boundsMin"/> / <c>boundsMax</c> are authored in. The placer converts
    ///     the resulting pose to world space once, at instantiation.
    ///     </para>
    ///     <para>
    ///     WHY THE ROOM RECTANGLE COMES FROM <see cref="RoomVolume"/> RATHER THAN
    ///     <c>RoomRegion.Ix0/Ix1</c>: a region rectangle is the planner's INTENT and is never reconciled
    ///     with the grid. <c>BuildRoomAtGrid</c> gives each cell to the first room claiming it, so a room
    ///     that lost an overlap keeps a rectangle describing cells it does not own. That mismatch already
    ///     produced the shipped "some ground has no material" defect on the floor-material pass, which was
    ///     fixed by reading grid ownership instead. <see cref="RoomVolume"/> is written from that same
    ///     grid-derived decomposition, so reading it here makes the layout and the walls agree by
    ///     construction.
    ///     </para>
    /// </remarks>
    internal static class RoomLayoutFitter
    {
        /// <summary>How far a room's interior may deviate from square and still be rotated onto a wall.</summary>
        private const float SquareToleranceMeters = 0.01f;

        /// <summary>
        ///     How close a doorway must be to a wall to be considered to lie IN that wall. A doorway is
        ///     authored on the wall line, so this only has to absorb float error and slab thickness.
        /// </summary>
        private const float DoorWallBandMeters = 0.6f;

        /// <summary>
        ///     Reads the interior rectangle and floor height of a room from its <see cref="RoomVolume"/>.
        ///     Returns false when the volume is unset or degenerate.
        /// </summary>
        internal static bool TryResolveRoomRect(RoomVolume volume, out Rect interior, out float floorY)
        {
            interior = default;
            floorY = 0f;

            if (volume == null)
                return false;

            var min = volume.boundsMin;
            var max = volume.boundsMax;

            // boundsMax is stored as the inclusive far edge, so the rectangle is min..max directly.
            var width = max.x - min.x;
            var depth = max.z - min.z;
            if (width <= 0f || depth <= 0f)
                return false;

            interior = Rect.MinMaxRect(min.x, min.z, max.x, max.z);
            floorY = min.y;
            return true;
        }

        /// <summary>
        ///     True when the rectangle's footprint is square to within <see cref="SquareToleranceMeters"/>,
        ///     which is the precondition for satisfying a layout by rotation alone.
        /// </summary>
        internal static bool IsRotationSafe(in Rect interior)
        {
            return Mathf.Abs(interior.width - interior.height) <= SquareToleranceMeters;
        }

        /// <summary>
        ///     The outward yaw of a wall, in degrees, measured counter-clockwise from +Z.
        /// </summary>
        /// <remarks>
        ///     Unity rotates from +Z toward +X for positive Y rotation, so +Z is 0, +X is 90, -Z is 180
        ///     and -X is 270. "Outward" is the direction pointing AWAY from the room, which is what must
        ///     line up with the wall the doorway is in.
        /// </remarks>
        internal static float ResolveWallOutwardYaw(DoorWall wall)
        {
            switch (wall)
            {
                case DoorWall.MaxZ: return 0f;
                case DoorWall.MaxX: return 90f;
                case DoorWall.MinZ: return 180f;
                case DoorWall.MinX: return 270f;
                default: return 0f;
            }
        }

        /// <summary>
        ///     The Y rotation that swings a layout authored against <paramref name="authored"/> onto the
        ///     room's real <paramref name="actual"/> door wall. Returns 0 when they already agree.
        /// </summary>
        internal static float ResolveStampYaw(DoorWall authored, DoorWall actual)
        {
            var yaw = ResolveWallOutwardYaw(actual) - ResolveWallOutwardYaw(authored);
            return Mathf.Repeat(yaw, 360f);
        }

        /// <summary>
        ///     The wall a layout authored against <paramref name="authored"/> is seated on when the caller
        ///     wants it against the wall OPPOSITE the room's doorway.
        /// </summary>
        /// <remarks>
        ///     WHY A KITCHEN NEEDS THIS AND A BATHROOM DOES NOT. A counter run belongs on the far side of
        ///     the room from the door — put it on the door wall and the run either blocks the opening or is
        ///     cut short by the doorway clearance radius, which on a 6 m kitchen removes most of the only
        ///     wall long enough to hold it. A bathroom's fixtures are the opposite case: they are arranged
        ///     around the door wall deliberately, so they keep <see cref="ResolveStampYaw"/> unchanged.
        ///     <para>
        ///     The opposite wall is derived by ROTATING the door wall 180 degrees rather than by a lookup
        ///     table, so the four-way symmetry is stated once and cannot drift out of step with
        ///     <see cref="ResolveWallOutwardYaw"/>.
        ///     </para>
        /// </remarks>
        internal static float ResolveStampYawOppositeDoorWall(DoorWall authored, DoorWall actual)
        {
            var opposite = OppositeWall(actual);
            return ResolveStampYaw(authored, opposite);
        }

        /// <summary>The wall facing <paramref name="wall"/> across the room.</summary>
        internal static DoorWall OppositeWall(DoorWall wall)
        {
            switch (wall)
            {
                case DoorWall.MinX: return DoorWall.MaxX;
                case DoorWall.MaxX: return DoorWall.MinX;
                case DoorWall.MinZ: return DoorWall.MaxZ;
                case DoorWall.MaxZ: return DoorWall.MinZ;
                default: return wall;
            }
        }

        /// <summary>
        ///     Finds which wall of the room the nearest interior doorway lies in. Returns false when no
        ///     doorway is close enough to any wall to identify one.
        /// </summary>
        /// <remarks>
        ///     Interior doorways ONLY. An exterior door opens to the outside world and a bathroom layout
        ///     should not be rotated to face it — the room's circulation is between rooms.
        /// </remarks>
        internal static bool TryResolveDoorWall(
            in Rect interior, float floorY, IReadOnlyList<Vector3> interiorDoorPositions, out DoorWall wall)
        {
            wall = DoorWall.MinZ;

            if (interiorDoorPositions == null || interiorDoorPositions.Count == 0)
                return false;

            var bestDistance = float.MaxValue;
            var found = false;

            for (var i = 0; i < interiorDoorPositions.Count; i++)
            {
                var d = interiorDoorPositions[i];
                var x = d.x;
                var z = d.z;

                // Only doors on this floor's plane can describe this room's wall.
                if (Mathf.Abs(d.y - floorY) > 2f)
                    continue;

                var insideX = x >= interior.xMin - DoorWallBandMeters && x <= interior.xMax + DoorWallBandMeters;
                var insideZ = z >= interior.yMin - DoorWallBandMeters && z <= interior.yMax + DoorWallBandMeters;
                if (!insideX || !insideZ)
                    continue;

                var toMinX = x - interior.xMin;
                var toMaxX = interior.xMax - x;
                var toMinZ = z - interior.yMin;
                var toMaxZ = interior.yMax - z;

                // Walls near the rectangle's actual CORNERS are excluded: a doorway there would
                // describe two walls at once and the pick would be arbitrary.
                var nearXWall = Mathf.Min(toMinX, toMaxX) <= DoorWallBandMeters;
                var nearZWall = Mathf.Min(toMinZ, toMaxZ) <= DoorWallBandMeters;
                if (nearXWall == nearZWall)
                    continue;

                DoorWall candidate;
                float distance;

                if (nearXWall)
                {
                    candidate = toMinX < toMaxX ? DoorWall.MinX : DoorWall.MaxX;
                    distance = Mathf.Min(toMinX, toMaxX);
                }
                else
                {
                    candidate = toMinZ < toMaxZ ? DoorWall.MinZ : DoorWall.MaxZ;
                    distance = Mathf.Min(toMinZ, toMaxZ);
                }

                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                wall = candidate;
                found = true;
            }

            return found;
        }

        /// <summary>
        ///     The building-local pose for a layout stamp: the rectangle's centroid at floor level, with
        ///     the layout's authored door wall rotated onto the room's real one.
        /// </summary>
        /// <remarks>
        ///     The anchor is the CENTROID, not a corner, because the stamp is rotated afterwards and a
        ///     corner anchor would swing the layout out of the room. For a square room the centroid is a
        ///     fixed point under that rotation, so the furniture stays inside by construction.
        /// </remarks>
        internal static void ResolveStampPose(in Rect interior, float floorY, float yawDegrees,
            out Vector3 localPosition, out Quaternion localRotation)
        {
            localPosition = new Vector3(interior.center.x, floorY, interior.center.y);
            localRotation = Quaternion.Euler(0f, yawDegrees, 0f);
        }

        /// <summary>
        ///     Collects every layout in <paramref name="layouts"/> that the room can host.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     TWO ways to fit, and they are not interchangeable:
        ///     </para>
        ///     <list type="bullet">
        ///     <item><description>
        ///     EXACT footprint match. Placed unrotated. This is the only way a NON-SQUARE layout can ever be
        ///     used, and it is how the common 1x2-cell (3x6 m) bathroom gets dressed — measured as the most
        ///     frequent bathroom shape this generator produces.
        ///     </description></item>
        ///     <item><description>
        ///     SQUARE layout fitting inside a SQUARE room. May then be rotated onto the room's door wall,
        ///     because rotating a square preserves its footprint.
        ///     </description></item>
        ///     </list>
        ///     <para>
        ///     A square layout is deliberately NOT offered for a rectangular room. It would have to be
        ///     rotated onto a wall, and rotating a square into a 1x2 room leaves most of the floor bare and
        ///     can push the stamp through a wall.
        ///     </para>
        /// </remarks>
        internal static void CollectFittingLayouts(
            IReadOnlyList<RoomLayoutSet> layouts, in Rect interior, float cellSize, List<RoomLayoutSet> into)
        {
            if (into == null)
                return;

            into.Clear();
            if (layouts == null || layouts.Count == 0)
                return;

            var roomIsSquare = IsRotationSafe(interior);

            for (var i = 0; i < layouts.Count; i++)
            {
                var candidate = layouts[i];
                if (candidate == null)
                    continue;

                var needX = candidate.cellsX * cellSize;
                var needZ = candidate.cellsZ * cellSize;

                // 1. Exact footprint match — usable unrotated whatever its shape.
                if (Mathf.Abs(interior.width - needX) <= SquareToleranceMeters &&
                    Mathf.Abs(interior.height - needZ) <= SquareToleranceMeters)
                {
                    into.Add(candidate);
                    continue;
                }

                // 2. Rotation-onto-the-door-wall, which only preserves the footprint when both are square.
                if (candidate.IsSquare && roomIsSquare &&
                    interior.width + SquareToleranceMeters >= needX &&
                    interior.height + SquareToleranceMeters >= needZ)
                {
                    into.Add(candidate);
                }
            }
        }

        /// <summary>
        ///     Narrows a candidate list to those occupying the largest floor area, so a 2x2 room does not
        ///     take a 1x1 layout and leave most of its floor bare. Mutates <paramref name="candidates"/>.
        /// </summary>
        /// <remarks>
        ///     Compared by AREA rather than by one side: with rectangular layouts in play a 1x2 and a 2x1
        ///     both report <c>cellsX</c> of 1 or 2, so a single-axis comparison would keep the wrong set.
        /// </remarks>
        internal static void KeepLargestFootprint(List<RoomLayoutSet> candidates)
        {
            if (candidates == null || candidates.Count <= 1)
                return;

            var best = 0;
            for (var i = 0; i < candidates.Count; i++)
                best = Mathf.Max(best, candidates[i].cellsX * candidates[i].cellsZ);

            for (var i = candidates.Count - 1; i >= 0; i--)
                if (candidates[i].cellsX * candidates[i].cellsZ != best)
                    candidates.RemoveAt(i);
        }
    }
}
#endif
