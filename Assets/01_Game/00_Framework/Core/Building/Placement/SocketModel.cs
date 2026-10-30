// Pure port of PropSnapSockets' naming and yaw-only mating math (PLAN §5.1).
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>
    /// The sockets authored on one piece, plus the transform maths that mates a candidate piece onto a
    /// placed piece's socket. The Unity-only API of <c>PropSnapSockets</c> is replaced by read-only data
    /// and static arithmetic; nothing here touches a Transform or a Quaternion.
    /// </summary>
    /// <remarks>
    /// Mating convention, ported from <c>PropSnapSockets.TryMate</c>: sockets face OUT of their piece,
    /// so a mated pair must face each other. The candidate root yaw is therefore
    /// <c>targetSocketYaw + 180° - moverSocketLocalYaw</c>, and its position puts the mover socket exactly
    /// on the target socket. Only yaw is representable, which is the contract of a
    /// <see cref="PiecePose"/>.
    /// </remarks>
    public sealed class SocketModel
    {
        public const float MinRunPitchMeters = 0.0001f;
        public const float DefaultFitSlackMeters = 0.001f;

        private readonly SnapSocket[] _sockets;

        public SocketModel(SnapSocket[] sockets)
        {
            if (sockets == null)
            {
                throw new ArgumentNullException(nameof(sockets));
            }

            _sockets = new SnapSocket[sockets.Length];
            Array.Copy(sockets, _sockets, sockets.Length);
        }

        public int Count => _sockets.Length;

        public IReadOnlyList<SnapSocket> Sockets => _sockets;

        /// <summary>Finds a socket by exact ordinal name.</summary>
        public bool TryGetSocket(string name, out SnapSocket socket)
        {
            if (!string.IsNullOrEmpty(name))
            {
                for (var i = 0; i < _sockets.Length; i++)
                {
                    if (_sockets[i].IsNamed(name))
                    {
                        socket = _sockets[i];
                        return true;
                    }
                }
            }

            socket = default;
            return false;
        }

        /// <summary>
        /// Every socket whose name starts with <paramref name="prefix"/>, sorted by name so
        /// <c>SnapSocket_Seat_01..04</c> keep a stable order regardless of authoring order.
        /// </summary>
        public SnapSocket[] FindByPrefix(string prefix)
        {
            if (string.IsNullOrEmpty(prefix))
            {
                return Array.Empty<SnapSocket>();
            }

            var found = new List<SnapSocket>();
            for (var i = 0; i < _sockets.Length; i++)
            {
                if (SocketNaming.HasPrefix(_sockets[i].Name, prefix))
                {
                    found.Add(_sockets[i]);
                }
            }

            found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return found.ToArray();
        }

        /// <summary>Mates the named socket onto a world socket pose.</summary>
        public bool TryMate(string moverSocketName, PiecePose targetSocketWorld, out PiecePose candidateRoot)
        {
            if (!TryGetSocket(moverSocketName, out var moverSocket))
            {
                candidateRoot = default;
                return false;
            }

            return TryMate(moverSocket, targetSocketWorld, out candidateRoot);
        }

        /// <summary>
        /// The pure mating arithmetic: given the candidate's socket (root-local) and the placed piece's
        /// socket (world), returns the candidate ROOT pose that coincides the sockets facing each other.
        /// </summary>
        public static bool TryMate(SnapSocket moverSocket, PiecePose targetSocketWorld, out PiecePose candidateRoot)
        {
            if (!IsFinite(moverSocket.LocalPosition)
                || !IsFinite(moverSocket.LocalYawDegrees)
                || !IsFinite(targetSocketWorld.Position)
                || !IsFinite(targetSocketWorld.YawDegrees))
            {
                candidateRoot = default;
                return false;
            }

            var yaw = PlacementGrid.NormalizeYaw(
                targetSocketWorld.YawDegrees + 180f - moverSocket.LocalYawDegrees);
            var socketOffset = RotateYaw(moverSocket.LocalPosition, yaw);
            candidateRoot = new PiecePose(targetSocketWorld.Position - socketOffset, yaw);
            return true;
        }

        /// <summary>Mates this piece's named socket onto another piece's named socket.</summary>
        public bool TryMateTo(
            string moverSocketName,
            SocketModel targetSockets,
            string targetSocketName,
            PiecePose targetRoot,
            out PiecePose candidateRoot)
        {
            candidateRoot = default;
            if (targetSockets == null
                || !TryGetSocket(moverSocketName, out var moverSocket)
                || !targetSockets.TryGetSocket(targetSocketName, out var targetSocket)
                || !TryComputeSocketWorldPose(targetRoot, targetSocket, out var targetWorld))
            {
                return false;
            }

            return TryMate(moverSocket, targetWorld, out candidateRoot);
        }

        /// <summary>Root pose + socket local pose -> the socket's world pose.</summary>
        public static bool TryComputeSocketWorldPose(PiecePose root, SnapSocket socket, out PiecePose socketWorld)
        {
            if (!IsFinite(root.Position) || !IsFinite(root.YawDegrees) || !IsFinite(socket.LocalPosition))
            {
                socketWorld = default;
                return false;
            }

            var position = root.Position + RotateYaw(socket.LocalPosition, root.YawDegrees);
            var yaw = PlacementGrid.NormalizeYaw(root.YawDegrees + socket.LocalYawDegrees);
            socketWorld = new PiecePose(position, yaw);
            return true;
        }

        /// <summary>
        /// Places the root so a named socket lands exactly on a world socket pose. This is the
        /// counterpart of <see cref="TryMate"/> for the FIRST piece of a run.
        /// </summary>
        public bool TryPlaceSocketAt(string socketName, PiecePose socketWorld, out PiecePose rootPose)
        {
            if (!TryGetSocket(socketName, out var socket))
            {
                rootPose = default;
                return false;
            }

            var rootYaw = PlacementGrid.NormalizeYaw(socketWorld.YawDegrees - socket.LocalYawDegrees);
            var socketOffset = RotateYaw(socket.LocalPosition, rootYaw);
            rootPose = new PiecePose(socketWorld.Position - socketOffset, rootYaw);
            return true;
        }

        /// <summary>Horizontal run pitch between two sockets, measured in root-local space.</summary>
        public static bool TryGetRunPitch(SnapSocket left, SnapSocket right, out float pitch)
        {
            pitch = MathF.Abs(right.LocalPosition.X - left.LocalPosition.X);
            return pitch > MinRunPitchMeters;
        }

        /// <summary>Run pitch from this piece's Left/Right pair; false when either socket is missing.</summary>
        public bool TryGetRunPitch(out float pitch)
        {
            pitch = 0f;
            return TryGetSocket(SocketNaming.Left, out var left)
                && TryGetSocket(SocketNaming.Right, out var right)
                && TryGetRunPitch(left, right, out pitch);
        }

        /// <summary>How many copies of <paramref name="pitch"/> fit in a run, allowing a little slack.</summary>
        public static int FitCount(float runLength, float pitch, float slack = DefaultFitSlackMeters)
        {
            if (pitch <= MinRunPitchMeters || runLength <= 0f)
            {
                return 0;
            }

            return (int)MathF.Floor((runLength + slack) / pitch);
        }

        /// <summary>Unity yaw rotation of a vector about +Y: forward (0,0,1) maps to (sin, 0, cos).</summary>
        public static Vec3 RotateYaw(Vec3 value, float yawDegrees)
        {
            var radians = yawDegrees * (MathF.PI / 180f);
            var cos = MathF.Cos(radians);
            var sin = MathF.Sin(radians);
            return new Vec3(
                value.X * cos + value.Z * sin,
                value.Y,
                -value.X * sin + value.Z * cos);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool IsFinite(Vec3 value) =>
            IsFinite(value.X) && IsFinite(value.Y) && IsFinite(value.Z);
    }
}
