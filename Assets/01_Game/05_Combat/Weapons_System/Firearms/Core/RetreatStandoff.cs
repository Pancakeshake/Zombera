// Pure, Unity-free standoff rule for the out-of-ammo retreat.
//
// WHAT WAS WRONG. SquadAutoEngage.TickRetreat released the combat hold only when the threat was at least
// retreatDistanceMeters away, but it sent the agent to a point exactly that far from the threat.
// UnitController counts a move order arrived within ArrivalTolerance (>= 0.35 m) of its destination
// (UnitController.NavAgentTick.cs, HasArrivedAtMoveTarget), so the agent halted short of the standoff:
// measured 9.909 m against a 10 m standoff, branch=Retreat and IsHeldForCombat=yes for the whole 28 s
// observation (artifacts/weapons/p3/slot14/report-b.txt, run 20261031-130911). The hold was renewed on
// every scan, so a job-holder could never resume.
//
// THE RULE. Path PAST the standoff by the arrival tolerance, so the controller's own arrival test can
// only stop at or beyond the standoff and the release fires. This keeps the serialized condition exactly
// as authored instead of silently shrinking it by one tolerance. The path is capped inside FindTarget's
// radius (engageRadius): a destination outside it would drop the target mid-retreat and end the branch
// for the wrong reason. A standoff at or beyond that radius therefore degrades to the furthest reachable
// point inside the radius and releases there.
//
// A blocked unit (NavMesh edge, wall, partial path) cannot reach the standoff at all. Stalled scans are
// counted and bounded: after DefaultStalledScans the hold is released for a cooldown, so the job gets a
// window instead of being held forever.
//
// THE RELEASE IS NOT A DISTANCE-ONLY TEST. Reaching the standoff and releasing there is correct only when
// the job's route from that point to its claimed work point stays clear of the threat. Measured slot26
// (run 20261101-162711): claim 12.809 m from the threat (outside the 10 m release), but the straight route
// from the standoff (9767.674, 8032.815) to the claim passes 8.725 m from it - 1.275 m inside. Every time
// the job resumed it re-entered the release circle, the next 0.5 s scan re-armed the retreat, and the unit
// cycled every ~2 s (renewals=13, cycles=8, resumed=False).
//
// THE REQUIREMENT IS RELATIVE TO THE START, NOT ABSOLUTE. A route's closest approach can never exceed its
// own start, so requiring release + margin outright made the release unreachable from any parked standoff
// inside that margin. Measured 20261101-174501: threat on the far side (cos -1), unit parked at 10.247 m
// with release 10.000; the job led straight away, yet the hold never dropped (1143/1143 for 20 s,
// "case invalid: route clear"). Margin exists to stop the route ENTERING the circle, not to demand that
// its start already be outside it. The rule is therefore: a route is clear when its closest approach is at
// least min(release + margin, start - RouteStartToleranceMeters), floored at release.
// WHY IT CANNOT CYCLE: the scan re-arms the retreat exactly when Decide reads distance < release. A clear
// route's closest approach is at least release, so walking it never drops the scan below release and the
// hold is never renewed; a route that dips inside release is not clear and the hold stays. The start
// tolerance is the most the route may lose relative to its own start, so a dip of that much cannot reach
// the re-arm threshold from a parked start. The check is one scalar segment-distance test per scan, no
// allocation.
using System;

namespace Zombera.Combat.Firearms
{
    /// <summary>One scan's answer for a retreat that is still the active out-of-ammo branch.</summary>
    public enum RetreatStep
    {
        /// <summary>Keep the hold and keep backing away (or keep watching a live path).</summary>
        Retreat,

        /// <summary>The threat is far enough: release the hold, leave any live path alone.</summary>
        Release,

        /// <summary>The path cannot make progress: release the hold for a bounded cooldown.</summary>
        Blocked
    }

    public static class RetreatStandoff
    {
        /// <summary>Smaller standoff than this is not a retreat; mirrors the serialized [Min(1f)].</summary>
        public const float MinimumStandoffMeters = 1f;

        /// <summary>Kept inside FindTarget's radius so the target cannot drop out mid-retreat.</summary>
        public const float ScanRadiusMarginMeters = 0.05f;

        /// <summary>A stalled path that still gained this much was not blocked.</summary>
        public const float ProgressMeters = 0.1f;

        /// <summary>Consecutive scan ticks with a stopped path and no progress before the hold is dropped.</summary>
        public const int DefaultStalledScans = 6;

        /// <summary>
        ///     Clearance beyond the release distance a job's route must keep before the hold may be
        ///     released. A route that only touches the circle is not clear: NavMesh corners, the arrival
        ///     tolerance and the 0.5 s sampling can each shave a little off the straight line, so 0.5 m
        ///     keeps the whole walk outside the distance that would re-arm the retreat.
        /// </summary>
        public const float RouteMarginMeters = 0.5f;

        /// <summary>
        ///     How much closer than its own start a route may pass the threat and still be called clear.
        ///     Small enough that a parked start just past the release cannot lose the release on the way
        ///     (a dip larger than this is judged not clear), so the scan's <c>distance &lt; release</c>
        ///     re-arm cannot fire on a route the rule has already accepted.
        /// </summary>
        public const float RouteStartToleranceMeters = 0.1f;

        /// <summary>
        ///     Distance from the threat the agent is SENT to: <c>standoff + tolerance</c>, capped at
        ///     <c>scanRadius - margin</c>. The controller counts itself arrived within one tolerance of a
        ///     destination, so its halt is at least <c>standoff</c> whenever the cap did not bite.
        /// </summary>
        public static float PathDistance(float standoff, float tolerance, float scanRadius)
        {
            var stop = Math.Max(MinimumStandoffMeters, FiniteOr(standoff, MinimumStandoffMeters));
            var slack = Math.Max(0f, FiniteOr(tolerance, 0f));
            var scan = FiniteOr(scanRadius, stop + slack);
            var ceiling = scan - ScanRadiusMarginMeters;
            var path = Math.Min(stop + slack, ceiling);
            return path < MinimumStandoffMeters ? MinimumStandoffMeters : path;
        }

        /// <summary>
        ///     Distance at which the hold may be released. Normally the authored standoff; when the standoff
        ///     is at or beyond the scan radius it is the worst-case halt of the capped path
        ///     (<c>path - tolerance</c>), so release is still reachable without leaving the radius.
        /// </summary>
        public static float ReleaseDistance(float standoff, float tolerance, float scanRadius)
        {
            var stop = Math.Max(MinimumStandoffMeters, FiniteOr(standoff, MinimumStandoffMeters));
            var slack = Math.Max(0f, FiniteOr(tolerance, 0f));
            var reachable = PathDistance(stop, slack, scanRadius) - slack;
            return Math.Max(0.01f, Math.Min(stop, reachable));
        }

        /// <summary>
        ///     Advances the stalled-scan counter for one scan in which the path is NOT in flight. Progress
        ///     toward the standoff resets it, so a threat that moves away is never read as a blocked unit.
        /// </summary>
        public static int AdvanceStalled(int stalledScans, float distance, float previousDistance)
        {
            var count = stalledScans < 0 ? 0 : stalledScans;
            if (!IsFinite(distance) || !IsFinite(previousDistance)) return 0;
            return distance > previousDistance + ProgressMeters ? 0 : count + 1;
        }

        /// <summary>
        ///     True when the straight route from the member's standoff position to its claimed work point
        ///     does not enter the threat's release circle. The allowed closest approach is
        ///     <c>min(releaseDistance + margin, startDistance - tolerance)</c>, floored at
        ///     <c>releaseDistance</c>: a route that leads away or runs tangent from a parked standoff is
        ///     clear even when that standoff is inside the margin, but a route that gets closer than the
        ///     release distance (or than its start by more than the tolerance) is not. False must keep the
        ///     hold: releasing would walk the member back inside the release circle and the next scan would
        ///     re-arm the retreat. Pure floats, no Unity types, no allocation.
        /// </summary>
        public static bool RouteClearsRelease(
            float fromX,
            float fromZ,
            float toX,
            float toZ,
            float threatX,
            float threatZ,
            float releaseDistance,
            float margin)
        {
            var clearance = ClosestApproach(fromX, fromZ, toX, toZ, threatX, threatZ);
            var required = RouteClearanceRequired(fromX, fromZ, threatX, threatZ, releaseDistance, margin);
            return IsFinite(clearance) && IsFinite(required) && clearance >= required;
        }

        /// <summary>
        ///     The closest approach a clear route may make: the release circle guarded by the margin, capped
        ///     by the start's own distance less the tolerance, and never below the release distance. That
        ///     floor is what keeps a clear route from crossing the scan's <c>distance &lt; releaseDistance</c>
        ///     re-arm test, so an accepted route cannot renew the hold on the way.
        /// </summary>
        public static float RouteClearanceRequired(
            float fromX,
            float fromZ,
            float threatX,
            float threatZ,
            float releaseDistance,
            float margin)
        {
            var release = FiniteOr(releaseDistance, float.PositiveInfinity);
            if (!IsFinite(release)) return float.NaN;
            var guarded = release + Math.Max(0f, FiniteOr(margin, 0f));
            var start = Distance(fromX, fromZ, threatX, threatZ);
            if (!IsFinite(start)) return float.NaN;
            var relative = start - RouteStartToleranceMeters;
            return Math.Max(release, Math.Min(guarded, relative));
        }

        /// <summary>
        ///     Closest distance from a point to a line SEGMENT in the XZ plane (not an infinite line), so a
        ///     claim beyond the point's own end is measured to the claim, never to a projection behind it.
        ///     Returns NaN for non-finite input; the caller treats that as "not clear".
        /// </summary>
        public static float ClosestApproach(
            float fromX,
            float fromZ,
            float toX,
            float toZ,
            float pointX,
            float pointZ)
        {
            if (!IsFinite(fromX) || !IsFinite(fromZ) || !IsFinite(toX) || !IsFinite(toZ) ||
                !IsFinite(pointX) || !IsFinite(pointZ))
            {
                return float.NaN;
            }

            var dx = toX - fromX;
            var dz = toZ - fromZ;
            var lengthSquared = (dx * dx) + (dz * dz);
            if (lengthSquared <= 0f) return Distance(fromX, fromZ, pointX, pointZ);

            var along = (((pointX - fromX) * dx) + ((pointZ - fromZ) * dz)) / lengthSquared;
            if (along < 0f) along = 0f;
            else if (along > 1f) along = 1f;

            return Distance(fromX + (dx * along), fromZ + (dz * along), pointX, pointZ);
        }

        /// <summary>
        ///     One scan's outcome. Release wins over everything (so it is idempotent once reached); a live
        ///     path is never declared blocked; otherwise the stalled bound decides.
        /// </summary>
        public static RetreatStep Decide(
            float distance,
            float releaseDistance,
            bool pathInFlight,
            int stalledScans,
            int stalledLimit)
        {
            if (IsFinite(distance) && IsFinite(releaseDistance) && distance >= releaseDistance)
            {
                return RetreatStep.Release;
            }

            if (pathInFlight) return RetreatStep.Retreat;

            var limit = stalledLimit < 1 ? 1 : stalledLimit;
            return stalledScans >= limit ? RetreatStep.Blocked : RetreatStep.Retreat;
        }

        private static float Distance(float ax, float az, float bx, float bz)
        {
            var dx = ax - bx;
            var dz = az - bz;
            return (float)Math.Sqrt((dx * dx) + (dz * dz));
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
