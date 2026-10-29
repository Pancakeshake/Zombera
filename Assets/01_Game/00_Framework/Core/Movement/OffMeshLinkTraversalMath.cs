// Pure maths for a manual off-mesh link crossing. Kept free of NavMeshAgent so
// tools/offline/house-tests can link it and test constant-speed stepping, the arrival
// threshold and the facing direction without a live NavMesh.

using UnityEngine;

namespace Zombera.Core
{
    public static class OffMeshLinkTraversalMath
    {
        /// <summary>The crossing counts as finished once the transform is this close to endPos.</summary>
        public const float ArrivalMeters = 0.05f;

        /// <summary>
        ///     Arrival is planar (XZ); a vertical offset up to this many metres still counts. The transform
        ///     pivot and the link endpoints can differ by the agent's base offset, so a 3D test can never
        ///     arrive and keeps re-driving the link.
        /// </summary>
        public const float ArrivalVerticalTolerance = 0.5f;

        /// <summary>A traversal is only live if it ran this frame or the previous one.</summary>
        public const int TraversalFreshFrameAge = 1;

        /// <summary>The hard traversal cap is this multiple of the link's own crossing time...</summary>
        public const float TimeoutCrossingFactor = 2f;

        /// <summary>...plus this many seconds of slack.</summary>
        public const float TimeoutSlackSeconds = 0.5f;

        /// <summary>A crossing never stalls on a zero speed even if a caller reports none.</summary>
        public const float MinimumSpeed = 0.1f;

        /// <summary>The walk speed is at least this fraction of the agent's configured speed.</summary>
        public const float AgentSpeedFloorFactor = 0.8f;

        /// <summary>
        ///     Maximum XZ travel allowed for one traversal frame, as a multiple of speed × deltaTime.
        ///     The entry frame also carries the NavMeshAgent's own step, so the custom step is reduced
        ///     by that amount instead of being added on top of it.
        /// </summary>
        public const float MaxFrameStepFactor = 1.1f;

        /// <summary>
        ///     Distance the custom traversal may still move this frame after the NavMeshAgent has
        ///     already advanced the transform. On the entry frame the agent's own update has moved the
        ///     unit once; this returns only the remainder so the frame's total stays at speed × dt.
        /// </summary>
        public static float FrameStepBudget(float speed, float deltaTime, float alreadyMoved)
        {
            var frameBudget = Mathf.Max(0f, speed) * Mathf.Max(0f, deltaTime);
            var remaining = frameBudget - Mathf.Max(0f, alreadyMoved);
            return Mathf.Clamp(remaining, 0f, frameBudget);
        }

        /// <summary>
        ///     One frame of travel straight toward <paramref name="end" /> at a constant speed.
        ///     Never overshoots: a step at least as long as the remaining distance returns end exactly.
        ///     y is kept on the authored start → end line so a seam link that changes height does not
        ///     sink the unit when it entered laterally off the link's centre line.
        ///     <paramref name="alreadyMoved" /> is the planar distance the agent itself already moved
        ///     this frame; it is subtracted so the entry frame is not integrated twice.
        /// </summary>
        public static Vector3 StepTowards(
            Vector3 current,
            Vector3 start,
            Vector3 end,
            float speed,
            float deltaTime,
            float alreadyMoved = 0f)
        {
            var toEnd = end - current;
            var distance = toEnd.magnitude;
            if (distance <= 0.0001f) return end;

            var step = FrameStepBudget(speed, deltaTime, alreadyMoved);
            if (step <= 0f) return current;
            if (step >= distance) return end;

            var next = current + toEnd * (step / distance);

            var axis = end - start;
            var planarSqr = axis.x * axis.x + axis.z * axis.z;
            if (planarSqr <= 0.000001f) return next;

            var t = ((next.x - start.x) * axis.x + (next.z - start.z) * axis.z) / planarSqr;
            next.y = Mathf.Lerp(start.y, end.y, Mathf.Clamp01(t));
            return next;
        }

        /// <summary>
        ///     Arrival test shared by the traversal and its tests. Planar in XZ with a separate vertical
        ///     tolerance, so an unreachable y can never hold the crossing open.
        /// </summary>
        public static bool HasArrived(
            Vector3 current,
            Vector3 end,
            float threshold = ArrivalMeters,
            float verticalTolerance = ArrivalVerticalTolerance)
        {
            var dx = current.x - end.x;
            var dz = current.z - end.z;
            var limit = Mathf.Max(0f, threshold);
            if (dx * dx + dz * dz > limit * limit) return false;

            return Mathf.Abs(current.y - end.y) <= Mathf.Max(0f, verticalTolerance);
        }

        /// <summary>
        ///     A manual traversal may only run while the unit still owns a NavMesh order, the agent is
        ///     not stopped, and no direct-control session has taken the unit over.
        /// </summary>
        public static bool CanTraverseOffMeshLink(bool hasOrder, bool agentStopped, bool directControl)
        {
            return hasOrder && !agentStopped && !directControl;
        }

        /// <summary>
        ///     True only when the traversal was stamped this frame or the previous one. A skipped agent
        ///     tick (direct control, !isOnNavMesh, dead/locked) must not report a live crossing forever.
        /// </summary>
        public static bool IsTraversalFrameFresh(bool active, int stampedFrame, int currentFrame)
        {
            if (!active || stampedFrame < 0) return false;

            var age = currentFrame - stampedFrame;
            return age >= 0 && age <= TraversalFreshFrameAge;
        }

        /// <summary>
        ///     Hard cap for one crossing: twice the link's own travel time at this speed, plus half a
        ///     second. A link that never reports arrival is completed instead of walked indefinitely.
        /// </summary>
        public static float ResolveTimeoutSeconds(Vector3 linkStart, Vector3 linkEnd, float speed)
        {
            var length = Vector3.Distance(linkStart, linkEnd);
            return length / Mathf.Max(MinimumSpeed, speed) * TimeoutCrossingFactor + TimeoutSlackSeconds;
        }

        /// <summary>True once <paramref name="elapsedSeconds" /> exceeds the hard traversal cap.</summary>
        public static bool HasTimedOut(float elapsedSeconds, Vector3 linkStart, Vector3 linkEnd, float speed)
        {
            return elapsedSeconds > ResolveTimeoutSeconds(linkStart, linkEnd, speed);
        }

        /// <summary>
        ///     The link endpoint closest to <paramref name="current" /> in XZ. Used when a link is resolved
        ///     without an order: place the unit on the side it already committed to, never teleport it
        ///     across a doorway it was not ordered through.
        /// </summary>
        public static Vector3 NearestEndpoint(Vector3 current, Vector3 start, Vector3 end)
        {
            var toStartX = start.x - current.x;
            var toStartZ = start.z - current.z;
            var toEndX = end.x - current.x;
            var toEndZ = end.z - current.z;

            return toStartX * toStartX + toStartZ * toStartZ <= toEndX * toEndX + toEndZ * toEndZ
                ? start
                : end;
        }

        /// <summary>Rate-limit/format token for the one resolve log line.</summary>
        public static string DescribeResolveReason(OffMeshLinkResolveReason reason)
        {
            switch (reason)
            {
                case OffMeshLinkResolveReason.NoOrder: return "noOrder";
                case OffMeshLinkResolveReason.Stopped: return "stopped";
                case OffMeshLinkResolveReason.DirectControl: return "direct";
                case OffMeshLinkResolveReason.Timeout: return "timeout";
                case OffMeshLinkResolveReason.LinkLost: return "linkLost";
                default: return "none";
            }
        }

        /// <summary>LinkLost is the pre-existing silent path; only the abnormal order-less cases log.</summary>
        public static bool ShouldLogResolveReason(OffMeshLinkResolveReason reason)
        {
            return reason == OffMeshLinkResolveReason.NoOrder
                   || reason == OffMeshLinkResolveReason.Stopped
                   || reason == OffMeshLinkResolveReason.DirectControl
                   || reason == OffMeshLinkResolveReason.Timeout;
        }

        /// <summary>
        ///     Planar travel direction of the link. Derived from the authored start → end axis, never
        ///     from the agent's lateral offset, so a wide link crossing keeps its heading.
        /// </summary>
        public static Vector3 FacingDirection(Vector3 start, Vector3 end)
        {
            var direction = new Vector3(end.x - start.x, 0f, end.z - start.z);
            return direction.sqrMagnitude > 0.000001f ? direction.normalized : Vector3.zero;
        }

        /// <summary>The unit's current mesh speed, floored so a crossing is never a standstill.</summary>
        public static float ResolveSpeed(float walkSpeed, float agentSpeed)
        {
            var floor = Mathf.Max(MinimumSpeed, Mathf.Max(0f, agentSpeed) * AgentSpeedFloorFactor);
            var speed = walkSpeed > 0f ? walkSpeed : agentSpeed;
            return Mathf.Max(floor, speed);
        }
    }

    /// <summary>Why a manual off-mesh crossing was resolved instead of walked to its end.</summary>
    public enum OffMeshLinkResolveReason
    {
        None = 0,
        NoOrder = 1,
        Stopped = 2,
        DirectControl = 3,
        Timeout = 4,
        LinkLost = 5
    }
}
