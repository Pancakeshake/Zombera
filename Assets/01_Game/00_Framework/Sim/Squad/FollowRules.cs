// FollowRules.cs — FollowController's follow slot, smoothing and neighbour repulsion, Unity-free.
//
// Live: FollowController.cs:50-97 (tick), 99-118 (slot memory), 120-143 (neighbour count),
// 145-175 (repulsion), 178-183 (FollowStyle enum).
//
// NOT mirrored: MovementGroundingSettings.TryResolveGroundedPosition (line 80-83) is NavMesh/terrain
// grounding — a STEP-C DEPENDENCY, replaced here by the identity. The live side's side selection is
// `GetInstanceID() % 2` (line 69), which is not reproducible offline; the mirror uses member index parity
// and says so (SIMPLIFIED, see report). Physics.OverlapSphereNonAlloc becomes a caller-supplied neighbour
// position list — no colliders offline.

using System.Collections.Generic;
using Vector3 = System.Numerics.Vector3;

namespace Zombera.Sim.Squad
{
    /// <summary>Copied from FollowController.cs:178-183, same order and numbers.</summary>
    public enum FollowStyle
    {
        Free = 0,
        Loose = 1,
        OrderedMarch = 2
    }

    /// <summary>The serialized FollowController values the slot math reads.</summary>
    public sealed class FollowSettings
    {
        public FollowStyle Style = SquadTuning.DefaultFollowStyle;
        public float FollowDistance = SquadTuning.FollowDistance;
        public float SprintCatchUpDistance = SquadTuning.SprintCatchUpDistance;
        public float ArrivalRadius = SquadTuning.FollowArrivalRadius;
        public float NeighborRepulsionRadius = SquadTuning.NeighborRepulsionRadius;
        public float NeighborRepulsionStrength = SquadTuning.NeighborRepulsionStrength;
        public float OverlapLateralWidenPerNeighbor = SquadTuning.OverlapLateralWidenPerNeighbor;
        public float FollowSlotSmoothing = SquadTuning.FollowSlotSmoothing;
        public float FollowSlotMemoryRadius = SquadTuning.FollowSlotMemoryRadius;

        public static FollowSettings Default => new();
    }

    public static class FollowRules
    {
        /// <summary>Live: FollowController.cs:62-67. OrderedMarch 0, Loose 0.6, everything else 1.2.</summary>
        public static float LateralOffset(FollowStyle style)
        {
            switch (style)
            {
                case FollowStyle.OrderedMarch: return SquadTuning.OrderedMarchLateralOffset;
                case FollowStyle.Loose: return SquadTuning.LooseLateralOffset;
                default: return SquadTuning.DefaultLateralOffset;
            }
        }

        /// <summary>
        ///     Index parity stands in for `<c>GetInstanceID() % 2</c>` (FollowController.cs:69). Even = +1,
        ///     odd = -1 — the live even/odd meaning, keyed by a stable member index instead of a runtime id.
        /// </summary>
        public static float SideForIndex(int memberIndex) => memberIndex % 2 == 0 ? 1f : -1f;

        /// <summary>Live: FollowController.cs:57-60. Flatten, fall back to +Z, normalise.</summary>
        public static Vector3 HorizontalForward(Vector3 forward)
        {
            var fwd = new Vector3(forward.X, 0f, forward.Z);
            if (fwd.LengthSquared() < 0.0001f) fwd = Vector3.UnitZ;
            return Vector3.Normalize(fwd);
        }

        /// <summary>Live: FollowController.cs:70 — right = (fwd.z, 0, -fwd.x).</summary>
        public static Vector3 RightOf(Vector3 forward) => new(forward.Z, 0f, -forward.X);

        /// <summary>Live: FollowController.cs:71-76 — the lateral offset widens with nearby followers.</summary>
        public static float WidenedLateralOffset(float lateralOffset, int neighborCount, float widenPerNeighbor)
        {
            return lateralOffset * (1f + neighborCount * widenPerNeighbor);
        }

        /// <summary>Live: FollowController.cs:74-76 — leader - forward * distance + right * (side * lateral).</summary>
        public static Vector3 DesiredSlot(
            Vector3 leaderPosition,
            Vector3 leaderForward,
            float side,
            float lateralOffset,
            float followDistance)
        {
            var fwd = HorizontalForward(leaderForward);
            var right = RightOf(fwd);
            return leaderPosition - fwd * followDistance + right * (side * lateralOffset);
        }

        /// <summary>
        ///     Live: FollowController.cs:145-175. Each neighbour within radius pushes away with weight
        ///     (1 - dist/radius) * strength; y is flattened; distances &lt; 0.05 m and &gt; radius are
        ///     skipped. Live reads `transform.position` (the follower), not the passed slot — mirrored.
        /// </summary>
        public static Vector3 NeighborRepulsion(
            Vector3 selfPosition,
            IReadOnlyList<Vector3> neighborPositions,
            float radius,
            float strength)
        {
            if (strength <= 0f || neighborPositions == null || radius <= 0f) return Vector3.Zero;

            var repulsion = Vector3.Zero;
            for (var i = 0; i < neighborPositions.Count; i++)
            {
                var away = selfPosition - neighborPositions[i];
                away.Y = 0f;
                var dist = away.Length();
                if (dist < 0.05f || dist > radius) continue;

                var weight = 1f - dist / radius;
                repulsion += Vector3.Normalize(away) * (weight * strength);
            }

            return repulsion;
        }

        /// <summary>
        ///     Live: FollowController.cs:99-118. First call adopts the slot. Later, only a horizontal move
        ///     within the memory radius is blended by clamp01(smoothing); the stored slot is always updated.
        /// </summary>
        public static Vector3 ApplySlotMemory(
            ref Vector3 smoothedSlot,
            ref bool hasSmoothedSlot,
            Vector3 desiredSlot,
            float smoothing,
            float memoryRadius)
        {
            if (!hasSmoothedSlot)
            {
                smoothedSlot = desiredSlot;
                hasSmoothedSlot = true;
                return desiredSlot;
            }

            var delta = desiredSlot - smoothedSlot;
            delta.Y = 0f;
            if (delta.LengthSquared() <= memoryRadius * memoryRadius)
                desiredSlot = Vector3.Lerp(smoothedSlot, desiredSlot, Clamp01(smoothing));

            smoothedSlot = desiredSlot;
            return desiredSlot;
        }

        /// <summary>
        ///     The full slot pipeline in live order (FollowController.cs:62-84): style offset, neighbour
        ///     widening, base slot, repulsion, (grounding — identity here; STEP-C), slot memory.
        /// </summary>
        public static Vector3 ResolveSlot(
            Vector3 selfPosition,
            Vector3 leaderPosition,
            Vector3 leaderForward,
            int memberIndex,
            int neighborCount,
            IReadOnlyList<Vector3> neighborPositions,
            FollowSettings settings,
            ref Vector3 smoothedSlot,
            ref bool hasSmoothedSlot)
        {
            settings ??= FollowSettings.Default;
            var lateral = WidenedLateralOffset(
                LateralOffset(settings.Style), neighborCount, settings.OverlapLateralWidenPerNeighbor);

            var slot = DesiredSlot(
                leaderPosition, leaderForward, SideForIndex(memberIndex), lateral, settings.FollowDistance);

            slot += NeighborRepulsion(
                selfPosition, neighborPositions, settings.NeighborRepulsionRadius,
                settings.NeighborRepulsionStrength);

            return ApplySlotMemory(
                ref smoothedSlot, ref hasSmoothedSlot, slot,
                settings.FollowSlotSmoothing, settings.FollowSlotMemoryRadius);
        }

        private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    }
}
