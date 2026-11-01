// Decisions for the direct-drive (WASD) tile-seam assist. A direct-driven unit has no NavMesh path, so it stops
// at an unstitched tile seam even though a seam link exists there: the link is only traversed by the path tick.
// The assist hands a real, validated path to the agent for one crossing.
//
// This file is pure float math with no UnityEngine types, so the offline suite links it directly and pins the
// three decisions: should the tick attempt a crossing, is the agent's path acceptable, and should the assist end.

namespace Zombera.Characters
{
    /// <summary>The line, crossing direction and far point of one validated seam attempt.</summary>
    public readonly struct DirectSeamPlan
    {
        public DirectSeamPlan(
            float lineX,
            float lineZ,
            float normalX,
            float normalZ,
            float distanceToLineMeters,
            float farX,
            float farZ,
            float straightDistanceMeters)
        {
            LineX = lineX;
            LineZ = lineZ;
            NormalX = normalX;
            NormalZ = normalZ;
            DistanceToLineMeters = distanceToLineMeters;
            FarX = farX;
            FarZ = farZ;
            StraightDistanceMeters = straightDistanceMeters;
        }

        /// <summary>Point on the tile line level with the unit at attempt time.</summary>
        public float LineX { get; }

        public float LineZ { get; }

        /// <summary>Unit vector from the near tile toward the tile the push crosses into.</summary>
        public float NormalX { get; }

        public float NormalZ { get; }

        /// <summary>Planar distance from the unit to the line along the crossing direction.</summary>
        public float DistanceToLineMeters { get; }

        /// <summary>Destination about <c>farPointMeters</c> past the line, in the push direction.</summary>
        public float FarX { get; }

        public float FarZ { get; }

        /// <summary>Straight distance from the unit to the far point; the detour budget is a multiple of this.</summary>
        public float StraightDistanceMeters { get; }
    }

    /// <summary>Everything <see cref="DirectSeamAssistMath.ShouldEnd" /> needs; no engine state.</summary>
    public readonly struct DirectSeamEndInput
    {
        public DirectSeamEndInput(
            bool isOnOffMeshLink,
            bool pathInvalid,
            float elapsedSeconds,
            float timeoutSeconds,
            float pushDotNormal,
            float pastLineMeters,
            float crossedMeters)
        {
            IsOnOffMeshLink = isOnOffMeshLink;
            PathInvalid = pathInvalid;
            ElapsedSeconds = elapsedSeconds;
            TimeoutSeconds = timeoutSeconds;
            PushDotNormal = pushDotNormal;
            PastLineMeters = pastLineMeters;
            CrossedMeters = crossedMeters;
        }

        /// <summary>The link traversal owns the agent; nothing may end under it.</summary>
        public bool IsOnOffMeshLink { get; }

        /// <summary>The agent's route is gone, invalid or partial.</summary>
        public bool PathInvalid { get; }

        public float ElapsedSeconds { get; }
        public float TimeoutSeconds { get; }

        /// <summary>Requested velocity projected on <see cref="DirectSeamPlan.NormalX" />; ≤ 0 means no longer crossing.</summary>
        public float PushDotNormal { get; }

        /// <summary>Signed distance past the line, positive in the crossing direction.</summary>
        public float PastLineMeters { get; }

        public float CrossedMeters { get; }
    }

    /// <summary>Why the assist stopped. <see cref="None" /> keeps it running.</summary>
    public enum DirectSeamEndReason
    {
        None = 0,
        Crossed = 1,
        InputReversed = 2,
        TimedOut = 3,
        PathInvalid = 4
    }

    public static class DirectSeamAssistMath
    {
        /// <summary>A sampled far point closer than this to the line is not across it, so the crossing is refused.</summary>
        public const float MinFarSideMeters = 0.5f;

        /// <summary>
        ///     True when the unit is close to a tile line and the requested velocity pushes across it with enough
        ///     heading to be a crossing rather than a walk along the seam. Cheap enough to run every direct tick:
        ///     it is float math only, so ordinary frames away from a seam pay almost nothing.
        /// </summary>
        public static bool TryPlanAttempt(
            float positionX,
            float positionZ,
            float velocityX,
            float velocityZ,
            float tileSizeMeters,
            float triggerMeters,
            float minHeadingDot,
            float farPointMeters,
            float minSpeedMetersPerSecond,
            out DirectSeamPlan plan)
        {
            plan = default;

            var speed = Sqrt(velocityX * velocityX + velocityZ * velocityZ);
            if (speed < Max(0f, minSpeedMetersPerSecond)) return false;

            var directionX = velocityX / speed;
            var directionZ = velocityZ / speed;
            var tile = Max(0.01f, tileSizeMeters);
            var trigger = Max(0f, triggerMeters);
            var headingFloor = Clamp01(minHeadingDot);

            var hasX = TryAxisCandidate(positionX, directionX, tile, trigger, headingFloor,
                out var signedX, out var lineX, out var normalX, out var headingX);
            var hasZ = TryAxisCandidate(positionZ, directionZ, tile, trigger, headingFloor,
                out var signedZ, out var lineZ, out var normalZ, out var headingZ);

            if (!hasX && !hasZ) return false;

            // At a corner both lines are in range; the nearer one is the seam being pressed.
            var useX = hasX && (!hasZ || signedX <= signedZ);
            var signedDistance = useX ? signedX : signedZ;
            var headingDot = useX ? headingX : headingZ;

            var farPoint = Max(0f, farPointMeters);
            var travel = (signedDistance + farPoint) / headingDot;

            plan = new DirectSeamPlan(
                useX ? lineX : positionX,
                useX ? positionZ : lineZ,
                useX ? normalX : 0f,
                useX ? 0f : normalZ,
                signedDistance,
                positionX + directionX * travel,
                positionZ + directionZ * travel,
                travel);
            return true;
        }

        /// <summary>
        ///     Accepts a path only when it completes, ends across the line, and is not a detour longer than
        ///     <paramref name="maxDetourRatio" /> times the straight distance. A partial or around-the-house route
        ///     therefore never walks the unit anywhere.
        /// </summary>
        public static bool AcceptsPath(
            bool pathComplete,
            float cornerPathLength,
            float straightDistance,
            float sampledPastLineMeters,
            float maxDetourRatio)
        {
            if (!pathComplete) return false;
            if (straightDistance <= 0.01f || cornerPathLength <= 0.01f) return false;
            if (sampledPastLineMeters < MinFarSideMeters) return false;

            var ratio = maxDetourRatio > 1f ? maxDetourRatio : 1f;
            return cornerPathLength <= straightDistance * ratio;
        }

        /// <summary>
        ///     Decides whether the assist is over. A link in progress is never interrupted; otherwise crossing
        ///     wins, then released/reversed input, then the timeout, then a lost path.
        /// </summary>
        public static DirectSeamEndReason ShouldEnd(in DirectSeamEndInput input)
        {
            if (input.IsOnOffMeshLink) return DirectSeamEndReason.None;
            if (input.PastLineMeters >= input.CrossedMeters) return DirectSeamEndReason.Crossed;
            if (input.PushDotNormal <= 0f) return DirectSeamEndReason.InputReversed;
            if (input.ElapsedSeconds >= input.TimeoutSeconds) return DirectSeamEndReason.TimedOut;
            if (input.PathInvalid) return DirectSeamEndReason.PathInvalid;
            return DirectSeamEndReason.None;
        }

        private static bool TryAxisCandidate(
            float position,
            float direction,
            float tile,
            float trigger,
            float minHeadingDot,
            out float signedDistance,
            out float lineCoordinate,
            out float normal,
            out float headingDot)
        {
            signedDistance = 0f;
            lineCoordinate = 0f;
            normal = 0f;
            headingDot = 0f;

            if (Abs(direction) < 0.0001f) return false;

            normal = direction > 0f ? 1f : -1f;
            headingDot = Abs(direction);
            if (headingDot < minHeadingDot) return false;

            var cell = (float)System.Math.Round(position / tile, System.MidpointRounding.AwayFromZero);
            lineCoordinate = cell * tile;
            signedDistance = (lineCoordinate - position) * normal;

            if (signedDistance < 0f) return false;
            if (signedDistance > trigger) return false;
            return true;
        }

        private static float Sqrt(float value) => (float)System.Math.Sqrt(value);

        private static float Abs(float value) => value < 0f ? -value : value;

        private static float Max(float a, float b) => a > b ? a : b;

        private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    }
}
