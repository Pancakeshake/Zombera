using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Hard ceiling on the reported tangent only. The rounded pose may still snap at a join; clamping the
    ///     reported heading against the previous reported one turns that snap into a short, bounded sweep.
    ///     Position, speed, arc length, gaps and reservations are untouched. The last tangent lives in
    ///     <see cref="TrafficCarKinematics" /> and is cleared by <see cref="TrafficCarKinematics.ResetTrail" />,
    ///     which every non-Advance placement calls, so a clamp never runs across a teleport.
    /// </summary>
    public static class TrafficPoseYawLimit
    {
        private const float MinimumDirectionSqr = 0.000001f;

        /// <summary>
        ///     Returns <paramref name="tangent" />, rotated no more than
        ///     <paramref name="rateDegreesPerSecond" /> × <paramref name="deltaTime" /> away from the last
        ///     reported tangent, and remembers it. With a non-positive rate the tangent is passed through
        ///     unchanged (and nothing is stored, so the off path allocates nothing and changes nothing).
        /// </summary>
        public static Vector3 Limit(ref TrafficCarKinematics kinematics, Vector3 tangent, float
            rateDegreesPerSecond, float deltaTime)
        {
            if (rateDegreesPerSecond <= 0f || deltaTime <= 0f) return tangent;

            var target = Horizontal(tangent);
            if (target.sqrMagnitude < MinimumDirectionSqr) return tangent;

            if (!kinematics.HasLastReportedTangent)
            {
                Store(ref kinematics, target);
                return target;
            }

            var from = Horizontal(kinematics.LastReportedTangent);
            if (from.sqrMagnitude < MinimumDirectionSqr)
            {
                Store(ref kinematics, target);
                return target;
            }

            var maxStep = rateDegreesPerSecond * deltaTime;
            var signedAngle = Vector3.SignedAngle(from, target, Vector3.up);
            var limited = Mathf.Abs(signedAngle) <= maxStep
                ? target
                : RotateAroundUp(from, Mathf.Sign(signedAngle) * maxStep);
            Store(ref kinematics, limited);
            return limited;
        }

        private static Vector3 RotateAroundUp(Vector3 direction, float degrees)
        {
            var radians = degrees * Mathf.Deg2Rad;
            var sin = Mathf.Sin(radians);
            var cos = Mathf.Cos(radians);
            // Unity's positive angle about +Y takes +Z to +X (and +X to -Z).
            return new Vector3(direction.x * cos + direction.z * sin, 0f,
                -direction.x * sin + direction.z * cos);
        }

        private static Vector3 Horizontal(Vector3 value)
        {
            var horizontal = new Vector3(value.x, 0f, value.z);
            if (horizontal.sqrMagnitude < MinimumDirectionSqr) return Vector3.zero;
            return horizontal.normalized;
        }

        private static void Store(ref TrafficCarKinematics kinematics, Vector3 tangent)
        {
            kinematics.LastReportedTangent = tangent;
            kinematics.HasLastReportedTangent = true;
        }
    }
}
