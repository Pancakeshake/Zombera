// Camera ray, terrain Y, grid/socket snapping and the nearby-socket cache. Header: PlayerPlacementHost.cs.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.Systems;

namespace Zombera.World.Placement
{
    public sealed partial class PlayerPlacementHost
    {
        /// <summary>Slack on the "a seated piece may not end up under its host" rule.</summary>
        private const float SnapSeatToleranceMeters = 0.01f;

        /// <summary>Reused ray buffer; only the nearest hit is used.</summary>
        private readonly RaycastHit[] _rayHits = new RaycastHit[8];

        /// <summary>Reused socket-neighbour buffer; walls are 3 m so a handful of pieces is normal.</summary>
        private readonly Collider[] _socketHits = new Collider[16];

        /// <summary>Placed-piece sockets, computed once per root: pieces do not move, so this never goes stale.</summary>
        private readonly Dictionary<int, PlacedSocketCache> _placedSocketCache = new();

        private SocketModel _candidateSockets;

        /// <summary>Camera ray against terrain + structure layers; falls back to a horizontal plane on a miss.</summary>
        private bool TryResolvePointerGroundPoint(out Vector3 point, out Collider groundCollider)
        {
            point = default;
            groundCollider = null;
            if (_worldCamera == null)
            {
                return false;
            }

            if (!CursorService.TryGetGameplayPointerScreenPosition(out var screenPosition))
            {
                return false;
            }

            var ray = _worldCamera.ScreenPointToRay(screenPosition);
            if (TryNearestRayHit(ray, out var hit))
            {
                point = hit.point;
                groundCollider = hit.collider;
                return true;
            }

            var plane = new Plane(Vector3.up, new Vector3(0f, _fallbackGroundPlaneY, 0f));
            if (!plane.Raycast(ray, out var distance))
            {
                return false;
            }

            point = ray.GetPoint(distance);
            return true;
        }

        private bool TryNearestRayHit(Ray ray, out RaycastHit nearest)
        {
            nearest = default;
            var count = Physics.RaycastNonAlloc(
                ray,
                _rayHits,
                _maxRayDistanceMeters,
                _groundMask,
                QueryTriggerInteraction.Ignore);
            var best = float.PositiveInfinity;
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _rayHits[i];
                if (hit.collider == null || hit.distance >= best)
                {
                    continue;
                }

                best = hit.distance;
                nearest = hit;
                found = true;
            }

            return found;
        }

        /// <summary>Socket mate first (when the row is a Socket piece), grid fallback otherwise - never both.</summary>
        private PiecePose ResolvePose(Vector3 groundPoint)
        {
            var candidate = new PiecePose(groundPoint.ToVec3(), _yawDegrees);
            if (_selectedDef.SnapKind == SnapKind.Socket
                && _candidateSockets != null
                && TryFindSocketPair(candidate, out var pair))
            {
                var resolved = PlacementSnapper.Resolve(
                    _selectedDef,
                    candidate,
                    PlacementGrid.Default,
                    _candidateSockets,
                    pair.CandidateSocket,
                    pair.PlacedSockets,
                    pair.PlacedSocket,
                    pair.PlacedRootPose);
                if (resolved.UsedSocket)
                {
                    return resolved.Pose;
                }
            }

            var grid = PlacementSnapper.GridOnly(_selectedDef, candidate, PlacementGrid.Default).Pose;
            var y = _placementWorld.WorldHeightAt(grid.Position.X, grid.Position.Z, grid.Position.Y);
            return new PiecePose(new Vec3(grid.Position.X, y, grid.Position.Z), grid.YawDegrees);
        }

        private void BuildCandidateSockets()
        {
            _candidateSockets = _ghostInstance != null ? BuildSocketModel(_ghostInstance.transform) : null;
        }

        /// <summary>
        /// Finds the closest placed piece whose socket mates one of this row's sockets. Search is a
        /// NonAlloc sphere around the candidate; the pair chosen is the one nearest the cursor.
        /// </summary>
        private bool TryFindSocketPair(in PiecePose candidate, out SocketPair pair)
        {
            pair = default;
            if (_selectedDef.Sockets.Length == 0)
            {
                return false;
            }

            var center = candidate.Position.ToVector3();
            var count = Physics.OverlapSphereNonAlloc(
                center,
                _socketSearchRadiusMeters,
                _socketHits,
                _blockingMask,
                QueryTriggerInteraction.Ignore);

            var best = float.PositiveInfinity;
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _socketHits[i];
                _socketHits[i] = null;
                if (hit == null)
                {
                    continue;
                }

                var root = FindSocketRoot(hit.transform);
                if (root == null || IsGhostTransform(root) || !TryGetPlacedSockets(root, out var sockets, out var rootPose))
                {
                    continue;
                }

                if (TryPickSocketPair(sockets, rootPose, candidate, ref best, ref pair))
                {
                    found = true;
                }
            }

            return found;
        }

        /// <summary>Best socket pairing against ONE placed piece; returns true when it beat the running best.</summary>
        private bool TryPickSocketPair(
            SocketModel placedSockets,
            in PiecePose placedRootPose,
            in PiecePose candidate,
            ref float bestDistance,
            ref SocketPair bestPair)
        {
            var improved = false;
            var names = _selectedDef.Sockets;
            for (var i = 0; i < names.Length; i++)
            {
                var candidateSocket = names[i];
                var placedSocket = MatingSocketName(candidateSocket);
                if (!placedSockets.TryGetSocket(placedSocket, out _))
                {
                    continue;
                }

                if (!TryComputeMatePose(candidateSocket, placedSockets, placedSocket, placedRootPose, out var matePose))
                {
                    continue;
                }

                var distance = (matePose.Position - candidate.Position).LengthXZ;
                if (distance >= bestDistance)
                {
                    continue;
                }

                bestDistance = distance;
                bestPair = new SocketPair(candidateSocket, placedSockets, placedSocket, placedRootPose);
                improved = true;
            }

            return improved;
        }

        /// <summary>
        /// The candidate root for one socket pair. Run sockets mate forwards (TryMateTo); a registration
        /// socket (Top/Base, Sink, Seat) is SEATED, because its forwards are vertical/non-opposing and mating
        /// them would spin the piece (PropSnapSockets' own note on the registration pairs).
        /// </summary>
        private bool TryComputeMatePose(
            string candidateSocket,
            SocketModel placedSockets,
            string placedSocket,
            in PiecePose placedRootPose,
            out PiecePose matePose)
        {
            if (IsRunPair(candidateSocket))
            {
                return PlacementSnapper.TryMateToSocket(
                    _candidateSockets,
                    candidateSocket,
                    placedSockets,
                    placedSocket,
                    placedRootPose,
                    out matePose);
            }

            if (!TrySeatRegistration(candidateSocket, placedSockets, placedSocket, placedRootPose, out matePose))
            {
                return false;
            }

            // A seated piece must not end up UNDER its host: Top/Base is symmetric by name, but a floor
            // belongs on a foundation, never the other way round.
            return matePose.Position.Y >= placedRootPose.Position.Y - SnapSeatToleranceMeters;
        }

        /// <summary>
        /// Registration seat: coincide the candidate's socket with the host's socket and keep the host's
        /// yaw, which is what <see cref="SocketModel.TryPlaceSocketAt"/> needs its target yaw set up for.
        /// </summary>
        private bool TrySeatRegistration(
            string candidateSocket,
            SocketModel placedSockets,
            string placedSocket,
            in PiecePose placedRootPose,
            out PiecePose matePose)
        {
            matePose = default;
            if (!_candidateSockets.TryGetSocket(candidateSocket, out var mover)
                || !placedSockets.TryGetSocket(placedSocket, out var host)
                || !SocketModel.TryComputeSocketWorldPose(placedRootPose, host, out var hostWorld))
            {
                return false;
            }

            var seatYaw = PlacementGrid.NormalizeYaw(placedRootPose.YawDegrees + mover.LocalYawDegrees);
            return _candidateSockets.TryPlaceSocketAt(
                candidateSocket,
                new PiecePose(hostWorld.Position, seatYaw),
                out matePose);
        }

        /// <summary>
        /// The socket on the placed piece that this candidate socket joins. Run/wall/front pairs join their
        /// MIRROR (Left with Right); the vertical registration pair joins its opposite (Base with Top); every
        /// other name joins itself.
        /// </summary>
        private static string MatingSocketName(string socketName)
        {
            if (IsRunPair(socketName))
            {
                return RunPairMirror(socketName);
            }

            if (string.Equals(socketName, SocketNaming.Base, System.StringComparison.Ordinal))
            {
                return SocketNaming.Top;
            }

            if (string.Equals(socketName, SocketNaming.Top, System.StringComparison.Ordinal))
            {
                return SocketNaming.Base;
            }

            return socketName;
        }

        private static bool IsRunPair(string socketName) =>
            string.Equals(socketName, SocketNaming.Left, System.StringComparison.Ordinal)
            || string.Equals(socketName, SocketNaming.Right, System.StringComparison.Ordinal)
            || string.Equals(socketName, SocketNaming.WallLeft, System.StringComparison.Ordinal)
            || string.Equals(socketName, SocketNaming.WallRight, System.StringComparison.Ordinal)
            || string.Equals(socketName, SocketNaming.FrontLeft, System.StringComparison.Ordinal)
            || string.Equals(socketName, SocketNaming.FrontRight, System.StringComparison.Ordinal);

        private static string RunPairMirror(string socketName)
        {
            switch (socketName)
            {
                case SocketNaming.Left:
                    return SocketNaming.Right;
                case SocketNaming.Right:
                    return SocketNaming.Left;
                case SocketNaming.WallLeft:
                    return SocketNaming.WallRight;
                case SocketNaming.WallRight:
                    return SocketNaming.WallLeft;
                case SocketNaming.FrontLeft:
                    return SocketNaming.FrontRight;
                case SocketNaming.FrontRight:
                    return SocketNaming.FrontLeft;
                default:
                    return socketName;
            }
        }

        /// <summary>
        /// Ascends from a hit collider to the highest ancestor that carries a <c>SnapSocket_*</c> child. The
        /// piece root is wherever the sockets are authored, never guessed from the collider itself.
        /// </summary>
        private static Transform FindSocketRoot(Transform from)
        {
            Transform best = null;
            var current = from;
            while (current != null)
            {
                if (HasSocketChild(current))
                {
                    best = current;
                }

                current = current.parent;
            }

            return best;
        }

        private static bool HasSocketChild(Transform transform)
        {
            for (var i = 0; i < transform.childCount; i++)
            {
                if (SocketNaming.HasPrefix(transform.GetChild(i).name, SocketNaming.Prefix))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryGetPlacedSockets(Transform root, out SocketModel sockets, out PiecePose rootPose)
        {
            var id = root.GetInstanceID();
            if (_placedSocketCache.TryGetValue(id, out var cached) && cached.Root == root)
            {
                sockets = cached.Sockets;
                rootPose = cached.Pose;
                return sockets != null;
            }

            sockets = BuildSocketModel(root);
            rootPose = new PiecePose(root.position.ToVec3(), PlacementGrid.NormalizeYaw(root.eulerAngles.y));
            if (_placedSocketCache.Count > 256)
            {
                _placedSocketCache.Clear();
            }

            _placedSocketCache[id] = new PlacedSocketCache(root, sockets, rootPose);
            return sockets != null;
        }

        /// <summary>
        /// Reads <c>SnapSocket_*</c> children into root-local pure data. Allocates once per piece root (the
        /// transform array), never per frame, which is why the result is cached.
        /// </summary>
        private static SocketModel BuildSocketModel(Transform root)
        {
            if (root == null)
            {
                return null;
            }

            var transforms = root.GetComponentsInChildren<Transform>(true);
            var found = new List<SnapSocket>(8);
            var inverse = Quaternion.Inverse(root.rotation);
            for (var i = 0; i < transforms.Length; i++)
            {
                var child = transforms[i];
                if (!SocketNaming.HasPrefix(child.name, SocketNaming.Prefix))
                {
                    continue;
                }

                var localPosition = root.InverseTransformPoint(child.position);
                var localRotation = inverse * child.rotation;
                found.Add(new SnapSocket(
                    child.name,
                    localPosition.ToVec3(),
                    PlacementGrid.NormalizeYaw(localRotation.eulerAngles.y)));
            }

            return found.Count == 0 ? null : new SocketModel(found.ToArray());
        }

        private bool IsGhostTransform(Transform candidate)
        {
            if (_ghostInstance == null)
            {
                return false;
            }

            return candidate == _ghostInstance.transform || candidate.IsChildOf(_ghostInstance.transform);
        }

        private readonly struct PlacedSocketCache
        {
            public readonly Transform Root;
            public readonly SocketModel Sockets;
            public readonly PiecePose Pose;

            public PlacedSocketCache(Transform root, SocketModel sockets, PiecePose pose)
            {
                Root = root;
                Sockets = sockets;
                Pose = pose;
            }
        }

        private readonly struct SocketPair
        {
            public readonly string CandidateSocket;
            public readonly SocketModel PlacedSockets;
            public readonly string PlacedSocket;
            public readonly PiecePose PlacedRootPose;

            public SocketPair(string candidateSocket, SocketModel placedSockets, string placedSocket, PiecePose placedRootPose)
            {
                CandidateSocket = candidateSocket;
                PlacedSockets = placedSockets;
                PlacedSocket = placedSocket;
                PlacedRootPose = placedRootPose;
            }
        }
    }
}
