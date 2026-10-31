// Pure, Unity-free stop-point rule for a member closing on a melee target.
//
// WHAT WAS WRONG. SquadAutoEngage.Engage measured planarDistance against approachDistance (1.1 m) to
// gate the swing, then sent the agent to target.transform.position. The stop distance was never
// subtracted from the destination, so the agent's own stoppingDistance decided where it halted -
// measured at 0.0 m centre-to-centre (artifacts/weapons/research/p3ar-ammo-stall.md sections 4 and 6).
//
// THE RULE. The point is short of the target by the stop RADIUS, and that radius must stay INSIDE the
// reach the hit path actually uses:
//   reach = equipped melee reachMeters (> 0), else CombatEncounterManager.requiredMeleeHitRange
//   (code default 1.0 m), and IsAttackerWithinMeleeHitRange measures centre to centre.
// The shipped five melee weapons author 1.55-1.7 m, where 1.1 m is comfortably inside. A fist fighter
// has no melee data and falls back to 1.0 m - stopping at 1.1 m would make every swing fail the range
// check, which is exactly the failure today's overshoot hides. So:
//     radius = min(approachDistance, reach - margin)
// never the reach itself, and a margin floor makes "inside" strict rather than "at or inside".
//
// THE ARRIVAL SLACK. Sending the agent TO that radius was still one tolerance short: UnitController
// counts a move order arrived within ArrivalTolerance of its destination (>= 0.35 m), so the member
// halted at radius + tolerance - outside the gate and outside a fist's reach, never swinging. The path
// point is therefore radius - tolerance, floored a few centimetres short of the target centre. The unit
// then halts between that point and the radius, inside the same unchanged gate.
using System;

namespace Zombera.Combat.Melee
{
    /// <summary>A planar world point, so this rule stays Unity-free and offline-testable.</summary>
    public struct MeleeStopPoint
    {
        public float X;
        public float Z;

        public MeleeStopPoint(float x, float z)
        {
            X = x;
            Z = z;
        }
    }

    public static class MeleeStopDistance
    {
        /// <summary>Clearance kept inside the hit reach. 10 cm against the 1.0 m fallback.</summary>
        public const float DefaultMarginMeters = 0.1f;

        /// <summary>Margin floor: the stop point is strictly inside reach even if a caller passes 0.</summary>
        public const float MinimumMarginMeters = 0.05f;

        /// <summary>Smallest usable stop radius, so a tiny reach still yields a positive point.</summary>
        public const float MinimumStopMeters = 0.05f;

        /// <summary>Code default of CombatEncounterManager.requiredMeleeHitRange when no manager exists.</summary>
        public const float FallbackReachMeters = 1.0f;

        /// <summary>
        ///     Stop radius in metres: <c>min(approachDistance, reach - margin)</c>, clamped so it is
        ///     positive and never reaches the target's centre. NaN/Infinity fall back to safe values.
        /// </summary>
        public static float StopRadius(float approachDistance, float reach, float margin, float minimumStop)
        {
            var approach = Math.Max(0.01f, FiniteOr(approachDistance, 0.1f));
            var safeReach = Math.Max(0.1f, FiniteOr(reach, FallbackReachMeters));
            var safeMargin = Math.Max(MinimumMarginMeters, FiniteOr(margin, DefaultMarginMeters));
            var floor = Math.Max(0.01f, FiniteOr(minimumStop, MinimumStopMeters));

            var insideReach = safeReach - safeMargin;
            if (insideReach < floor) insideReach = safeReach * 0.5f;
            if (insideReach < MinimumStopMeters) insideReach = MinimumStopMeters;

            return Math.Min(approach, insideReach);
        }

        /// <summary>
        ///     Distance from the target centre an agent should be SENT to: <c>stopRadius - arrivalTolerance</c>.
        ///     The agent counts itself arrived within <paramref name="arrivalTolerance" /> of a destination,
        ///     so its halt lies between this point and <paramref name="stopRadius" /> - inside the swing gate
        ///     and inside reach. Floored a few centimetres short of the centre, so the point is never at or
        ///     past the target and a zero/NaN input never divides by zero downstream.
        /// </summary>
        public static float PathRadius(float stopRadius, float arrivalTolerance)
        {
            var stop = Math.Max(MinimumStopMeters, FiniteOr(stopRadius, MinimumStopMeters));
            var slack = Math.Max(0f, FiniteOr(arrivalTolerance, 0f));
            var path = stop - slack;
            return path < MinimumStopMeters ? MinimumStopMeters : path;
        }

        /// <summary>
        ///     The point <paramref name="stopRadius" /> short of <paramref name="target" /> along the
        ///     unit -> target line. When the target is already within the radius (or the points coincide)
        ///     it returns the target itself, so nothing overshoots and no zero-length divide exists.
        /// </summary>
        public static MeleeStopPoint Destination(MeleeStopPoint unit, MeleeStopPoint target, float stopRadius)
        {
            var dx = target.X - unit.X;
            var dz = target.Z - unit.Z;
            if (!IsFinite(dx) || !IsFinite(dz)) return target;

            var distanceSquared = dx * dx + dz * dz;
            if (!IsFinite(distanceSquared) || distanceSquared <= 0.000001f) return target;

            var distance = (float)Math.Sqrt(distanceSquared);
            var radius = Math.Max(0f, FiniteOr(stopRadius, 0f));
            if (radius >= distance) return target;

            var scale = (distance - radius) / distance;
            return new MeleeStopPoint(unit.X + dx * scale, unit.Z + dz * scale);
        }

        /// <summary>
        ///     The path point for a stop radius, already reduced by the agent's arrival slack. A target
        ///     closer than the point still yields the target itself (never a point behind the unit).
        /// </summary>
        public static MeleeStopPoint Destination(
            MeleeStopPoint unit, MeleeStopPoint target, float stopRadius, float arrivalTolerance)
        {
            return Destination(unit, target, PathRadius(stopRadius, arrivalTolerance));
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float FiniteOr(float value, float fallback)
        {
            return IsFinite(value) ? value : fallback;
        }
    }
}
