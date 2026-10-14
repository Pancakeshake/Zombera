#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The JOINT GEOMETRY of the modular sofa kit: where a socket sits on a piece, which wall a lounge backs
    ///     onto, and which prefab fills a given position in the run.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A SOCKET IS AUTHORED AT THE PIECE'S OWN MEASURED EXTREME, so this file never loads a prefab. The
    ///     authoring tool put Left at <c>(min along run, floor, max depth)</c>, Right at <c>(max along run, floor,
    ///     max depth)</c> and the front pair on the front plane, and the palette already carries every one of
    ///     those numbers. Deriving them keeps the placer a pure function of the catalog — no AssetDatabase in the
    ///     packing path — and the derivation is checked against the real prefabs separately, because a placer
    ///     that agrees with itself is not evidence.
    ///     </para>
    ///     <para>
    ///     THE FLOOR IS <c>-BelowPivot</c> IN ROOT-LOCAL SPACE, which is why the yaw-only rotation used
    ///     everywhere else in the placer still lands a run level: every socket on a piece shares one floor datum,
    ///     so mating two of them puts both pieces' floors on the same plane without either being measured.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>Where a joint sits on a piece.</summary>
        private enum Joint
        {
            Left,
            Right,
            Back,
            FrontLeft,
            FrontRight,
        }

        /// <summary>A joint's position and rotation INSIDE its piece's root.</summary>
        /// <remarks>
        ///     THE PREFAB IS ASKED FIRST AND THE MEASUREMENT IS THE FALLBACK — see
        ///     <c>RoomPropPlacer.ModularSockets.cs</c>. Deriving a joint from the bounds was verified equal to the
        ///     authored socket to 0.000 mm, and that equality stopped holding the moment the White range's
        ///     Left/Right sockets were swapped: the bounds did not move, the sockets did, and every White joint
        ///     was then built a run-width out. A derivation that is right by coincidence is a derivation that will
        ///     eventually be wrong by measurement.
        /// </remarks>
        private static bool TryJointLocal(Joint joint, in RoomPropModule module,
            out Vector3 position, out Quaternion rotation)
        {
            if (TryPrefabJoint(module.Guid, joint, out position, out rotation))
                return true;

            return TryDerivedJoint(joint, module, out position, out rotation);
        }

        /// <summary>
        ///     Rebuilds a joint from the palette's measured bounds, for a prefab that cannot be loaded.
        /// </summary>
        /// <remarks>
        ///     LEFT SITS AT THE MAXIMUM END AND FACES +X. That is the opposite of the textbook reading of the
        ///     names, and it is what the assets actually hold: the White and Orange ranges had their Left/Right
        ///     sockets EXCHANGED, so on all eleven kit pieces the socket called LEFT is the one at the larger X
        ///     facing +X, and RIGHT is the one at the smaller X facing -X. The front pair follows the same sides.
        ///     This used to derive the textbook version, which put every derived joint one run width — 0.59 to
        ///     0.82 m — from the socket on the prefab. The prefab is read first now, so that showed up only as a
        ///     permanently red joint audit; a caller that ever falls back here would have got a broken sofa.
        /// </remarks>
        private static bool TryDerivedJoint(Joint joint, in RoomPropModule module,
            out Vector3 position, out Quaternion rotation)
        {
            var floor = -module.BelowPivot;
            var up = Vector3.up;

            switch (joint)
            {
                case Joint.Left:
                    position = new Vector3(module.MaxAlongRun, floor, module.MaxDepth);
                    rotation = Quaternion.LookRotation(Vector3.right, up);
                    return true;

                case Joint.Right:
                    position = new Vector3(module.MinAlongRun, floor, module.MaxDepth);
                    rotation = Quaternion.LookRotation(Vector3.left, up);
                    return true;

                case Joint.Back:
                    position = new Vector3((module.MinAlongRun + module.MaxAlongRun) * 0.5f, floor, module.MaxDepth);
                    rotation = Quaternion.LookRotation(Vector3.forward, up);
                    return true;

                case Joint.FrontLeft:
                    position = new Vector3(module.MaxAlongRun, floor, module.MinDepth);
                    rotation = Quaternion.LookRotation(Vector3.back, up);
                    return true;

                case Joint.FrontRight:
                    position = new Vector3(module.MinAlongRun, floor, module.MinDepth);
                    rotation = Quaternion.LookRotation(Vector3.back, up);
                    return true;

                default:
                    position = Vector3.zero;
                    rotation = Quaternion.identity;
                    return false;
            }
        }

        /// <summary>Where a joint of a PLACED piece sits in the room.</summary>
        private static bool TryJointPose(in RoomPropModule module, in RoomPropPlacement placement, Joint joint,
            out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            if (!TryJointLocal(joint, module, out var localPosition, out var localRotation))
                return false;

            var yaw = Quaternion.Euler(0f, placement.Yaw, 0f);
            position = placement.Pivot + yaw * localPosition;
            rotation = yaw * localRotation;
            return true;
        }

        /// <summary>True when a wall runs along X, which walls 0 and 2 do and 1 and 3 do not.</summary>
        private static bool RunsAlongX(in WallRun run) => Mathf.Abs(run.InwardNormal.y) > 0.5f;

        /// <summary>A point on a wall's face, at a coordinate along its own run axis.</summary>
        private static Vector3 PointOnWall(in WallRun run, float along) =>
            RunsAlongX(run)
                ? new Vector3(along, 0f, run.WallCoord)
                : new Vector3(run.WallCoord, 0f, along);

        /// <summary>A point's coordinate along a wall's run axis.</summary>
        private static float AlongOf(in WallRun run, Vector2 point) => RunsAlongX(run) ? point.x : point.y;

        /// <summary>
        ///     The wall a lounge backs onto: the one facing the screen, so the sofa looks at the television.
        /// </summary>
        /// <remarks>
        ///     FOUND BY THE INWARD NORMAL RATHER THAN BY WALL ID, because the screen's wall is a fact about where
        ///     the table was placed and not about which wall of the room it happens to be. The threshold rejects
        ///     a room whose only free wall is beside the screen rather than opposite it — a lounge along a side
        ///     wall is not looking at anything.
        /// </remarks>
        private static bool TryFindBackWall(in RoomPlacementRequest request, Vector3 forward, out WallRun wall)
        {
            wall = default;

            var runs = BuildWallRuns(request.Interior);
            var best = float.MaxValue;

            for (var i = 0; i < runs.Count; i++)
            {
                if (IsWallReserved(request.BlockedWalls, runs[i].Id))
                    continue;

                var normal = runs[i].InwardNormal;
                var dot = normal.x * forward.x + normal.y * forward.z;
                if (dot >= best)
                    continue;

                best = dot;
                wall = runs[i];
            }

            return best < -0.5f;
        }

        /// <summary>
        ///     How far a point on the floor is from a wall's face, measured along the wall's inward normal.
        /// </summary>
        /// <remarks>
        ///     PERPENDICULAR DISTANCE, not distance to the nearest point of the wall: the question is how deep the
        ///     room is in front of the television, which is what decides whether a run against that wall is still
        ///     a lounge or a seat at the wrong end of the room.
        /// </remarks>
        private static float WallDistance(in Rect interior, in WallRun run, Vector2 from)
        {
            var normal = run.InwardNormal;
            var signed = RunsAlongX(run)
                ? (from.y - run.WallCoord) * normal.y
                : (from.x - run.WallCoord) * normal.x;

            return Mathf.Max(0f, signed);
        }

        /// <summary>
        ///     Slides a point along a run direction until a span of <paramref name="half" /> either side of it
        ///     fits inside the room.
        /// </summary>
        /// <remarks>
        ///     A ROOM TOO NARROW FOR THE SPAN CENTRES IT RATHER THAN REFUSING OUTRIGHT. Clamping to an inverted
        ///     interval would either throw the piece outside or fail the shape, and a lounge one piece too long
        ///     for its floor is better shortened than missing — the caller has already trimmed the piece count by
        ///     this point, so getting here means the run is down to its ends.
        /// </remarks>
        private static Vector3 ClampSpanInside(Vector3 point, Vector3 direction, float half, in Rect interior)
        {
            if (Mathf.Abs(direction.x) > 0.5f)
            {
                point.x = ClampAxis(point.x, interior.xMin, interior.xMax, half);
                return point;
            }

            point.z = ClampAxis(point.z, interior.yMin, interior.yMax, half);
            return point;
        }

        private static float ClampAxis(float value, float min, float max, float half)
        {
            var lo = min + half;
            var hi = max - half;
            return lo > hi ? (min + max) * 0.5f : Mathf.Clamp(value, lo, hi);
        }

        /// <summary>Which way the run grows along the wall, once the head is turned to face the room.</summary>
        /// <remarks>
        ///     READ OFF THE HEAD'S OWN RIGHT SOCKET, NOT OFF THE PIECE'S ORIGIN. A run is built by mating each new
        ///     piece's LEFT onto the host's RIGHT, so it grows toward wherever RIGHT actually sits — and after the
        ///     White and Orange ranges had their Left/Right sockets EXCHANGED, RIGHT is no longer on the +X side of
        ///     every piece. Taking the sign from the origin assumed it always was, and TryPlanRun then clamped
        ///     <c>along</c> for a run growing the opposite way to the one it got: measured, a 5.8 m room anchored
        ///     its head at x 0.43 and put the closing end at x[-0.39, 0.44], 0.4 m outside a floor starting at x 0.
        ///     That is the whole of the "piece reaches outside the room" refusal.
        /// </remarks>
        private static float RunSign(in WallRun run, in RoomPropModule head)
        {
            // The piece's run axis is its local X, so a Right socket with no local-X offset says nothing about
            // which way the run goes; fall back to the origin rather than returning a sign from noise.
            if (!TryJointLocal(Joint.Right, head, out var socket, out _) || Mathf.Abs(socket.x) < 1e-4f)
                socket = Vector3.right;

            var right = Quaternion.Euler(0f, head.FacingYaw(run.Yaw), 0f) * socket;
            var along = RunsAlongX(run) ? right.x : right.z;
            return along >= 0f ? 1f : -1f;
        }

        /// <summary>
        ///     The world direction a run grows out of this head — toward its RIGHT socket, because that is the
        ///     socket the next piece's LEFT mates onto. Same fix, and same reason, as <see cref="RunSign" />.
        /// </summary>
        private static Vector3 RunGrowth(in RoomPropModule head, float yaw)
        {
            var right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;

            if (!TryJointLocal(Joint.Right, head, out var socket, out _) || Mathf.Abs(socket.x) < 1e-4f)
                return right;

            return socket.x >= 0f ? right : -right;
        }

        /// <summary>Seats a piece's BACK plane on the wall at a coordinate along it, and floors it.</summary>
        private static bool AnchorOnWall(in WallRun run, in RoomPropModule module, float along,
            out Vector3 pivot, out float yaw)
        {
            pivot = Vector3.zero;
            yaw = module.FacingYaw(run.Yaw);

            if (!TryJointLocal(Joint.Back, module, out var offset, out _))
                return false;

            pivot = PointOnWall(run, along) - Quaternion.Euler(0f, yaw, 0f) * offset;
            return true;
        }

        /// <summary>Centres a piece's FOOTPRINT on a floor point, at a given yaw, and floors it.</summary>
        /// <remarks>
        ///     THE FOOTPRINT'S CENTRE, NOT THE PIVOT. These prefabs put their origin on a face rather than in the
        ///     middle — the corners are pivoted on an X face and the ends 15 mm off centre — so centring the
        ///     pivot would stand a free-standing island half a module off where it was asked to go.
        /// </remarks>
        private static bool AnchorFree(in RoomPropModule module, Vector3 centre, float yaw, out Vector3 pivot)
        {
            var localCentre = new Vector3(
                (module.MinAlongRun + module.MaxAlongRun) * 0.5f, -module.BelowPivot,
                (module.MinDepth + module.MaxDepth) * 0.5f);

            var worldCentre = Quaternion.Euler(0f, yaw, 0f) * localCentre;
            pivot = new Vector3(centre.x - worldCentre.x, module.BelowPivot, centre.z - worldCentre.z);
            return true;
        }

        /// <summary>
        ///     The module for one position in the run, chosen by the prefix its KIND is named with and kept
        ///     inside the lounge's own FAMILY.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     IT PREFERS A PIECE THE LOUNGE HAS NOT USED YET, so one sofa does not come out as four copies of the
        ///     same middle. When every candidate is already in the run it falls back to the whole set rather than
        ///     failing, because a repeated middle piece is a far better sofa than a short one.
        ///     </para>
        ///     <para>
        ///     THE FAMILY FILTER GIVES WAY BEFORE THE SHAPE DOES. A kind with nothing in the chosen colour and
        ///     range falls back to its whole set — an end that does not match is a blemish, an end that is missing
        ///     is a sofa with a hole in it.
        ///     </para>
        /// </remarks>
        private static RoomPropModule PickKind(
            IReadOnlyList<RoomPropModule> catalog, string prefix, int seeds, int salt, List<string> used,
            in PropFamily family)
        {
            var matches = new List<RoomPropModule>(4);
            var matching = new List<RoomPropModule>(4);

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid || module.Role != RoomPropRole.Seating ||
                    !module.Prefab.StartsWith(prefix, System.StringComparison.Ordinal))
                    continue;

                matches.Add(module);
                if (SameFamily(family, module.Prefab))
                    matching.Add(module);
            }

            var pool = matching.Count > 0 ? matching : matches;
            if (pool.Count == 0)
                return default;

            pool.Sort((a, b) => string.CompareOrdinal(a.Prefab, b.Prefab));

            var fresh = new List<RoomPropModule>(pool.Count);
            for (var i = 0; i < pool.Count; i++)
                if (!used.Contains(pool[i].Prefab))
                    fresh.Add(pool[i]);

            var use = fresh.Count > 0 ? fresh : pool;
            var pick = use[PickIndex(seeds, salt * 7919 + use.Count, use.Count)];
            used.Add(pick.Prefab);
            return pick;
        }

        /// <summary>The width of a typical middle piece, for estimating a run's length before any is chosen.</summary>
        private static float TypicalRun(IReadOnlyList<RoomPropModule> catalog)
        {
            var total = 0f;
            var count = 0;

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid || module.Role != RoomPropRole.Seating)
                    continue;

                if (!module.Prefab.StartsWith(RunPrefix, System.StringComparison.Ordinal))
                    continue;

                total += module.AxisFootprint;
                count++;
            }

            return count > 0 ? total / count : 0.65f;
        }
    }
}
#endif
