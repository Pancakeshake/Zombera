using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Corner-sidewalk pose for a junction signal or street-name sign. Both props used to offset
    ///     from the junction centre by a setback plus a fraction of the APPROACH half-width, which
    ///     ignored the crossing road and the kerb, so they landed on the carriageway or the kerb.
    ///     The pose is measured in the corner sidewalk square instead: along past the far kerb of the
    ///     crossing road, and laterally out to the outer edge of the approach's own sidewalk. Pure
    ///     maths (no Unity object access) so an offline check can call it.
    /// </summary>
    internal static class JunctionPropPose
    {
        private const float CornerInsetMeters = 0.5f;

        internal readonly struct Pose
        {
            internal readonly Vector2 Position;
            internal readonly float YawDeg;

            internal Pose(Vector2 position, float yawDeg)
            {
                Position = position;
                YawDeg = yawDeg;
            }
        }

        /// <summary>
        ///     <paramref name="crossHalfWidth" /> is the half width of the widest road on the junction's
        ///     OTHER arms; <paramref name="kerbWidth" /> and <paramref name="sidewalkWidth" /> come from
        ///     the road settings. Signals keep the across-left side and signs the across-right side, so
        ///     the two props of one corner sit ~1.4 m apart instead of on the same spot.
        /// </summary>
        internal static Pose Compute(JunctionApproach approach, float crossHalfWidth, float kerbWidth,
            float sidewalkWidth, bool isSignal)
        {
            var halfRoad = Mathf.Max(0.5f, approach.RoadHalfWidth);
            var kerb = Mathf.Max(0f, kerbWidth);
            var sidewalk = Mathf.Max(0f, sidewalkWidth);
            var along = Mathf.Max(0f, crossHalfWidth) + kerb + CornerInsetMeters;
            var lateral = halfRoad + kerb + sidewalk - CornerInsetMeters;
            var direction = approach.ApproachDir;
            var across = new Vector2(-direction.y, direction.x);
            var side = isSignal ? 1f : -1f;
            var position = approach.JunctionCenterXZ
                           + direction * along
                           + across * (side * lateral);

            // Rotation is unchanged: the signal faces the approach (+90 from the approach yaw) and the
            // sign snaps to a cardinal, exactly as the prefabs were already placed.
            var yaw = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
            yaw = isSignal ? yaw + 90f : SnapToCardinal(yaw);
            return new Pose(position, yaw);
        }

        /// <summary>
        ///     Widest half width on the junction's other arms, never below the approach's own junction
        ///     half width. <see cref="JunctionApproachUtility.TryGetArms" /> attributes an arm by an
        ///     endpoint within 6 m, and at a junction the coincident endpoints of all four segments can
        ///     make every arm report one narrower road; the junction's half width (the widest road that
        ///     meets there) is then the safe floor.
        /// </summary>
        internal static float ResolveCrossHalfWidth(IReadOnlyList<JunctionArm> arms, int index,
            IReadOnlyList<RoadPolyline> roads, float fallback)
        {
            var widest = 0f;
            if (arms != null && roads != null)
            {
                for (var i = 0; i < arms.Count; i++)
                {
                    if (i == index || !arms[i].IsValid)
                        continue;

                    var roadIndex = arms[i].RoadIndex;
                    if (roadIndex < 0 || roadIndex >= roads.Count)
                        continue;

                    var road = roads[roadIndex];
                    if (road != null && road.widthMeters > 0.5f)
                        widest = Mathf.Max(widest, road.widthMeters * 0.5f);
                }
            }

            return Mathf.Max(widest, fallback);
        }

        internal static bool IsOnObliqueCarriageway(Vector2 position, JunctionApproach[] approaches)
        {
            foreach (var approach in approaches)
            {
                if (!approach.ReachAlongOutward || approach.HighwayMouthJunction)
                    continue;
                var outward = -approach.ApproachDir;
                if (Mathf.Abs(outward.x) < 0.05f || Mathf.Abs(outward.y) < 0.05f)
                    continue;
                var offset = position - approach.JunctionCenterXZ;
                var along = Vector2.Dot(offset, outward);
                var across = Mathf.Abs(offset.x * outward.y - offset.y * outward.x);
                if (along >= 0f && along <= approach.RoadHalfWidth * 2f && across < approach.RoadHalfWidth)
                    return true;
            }
            return false;
        }

        private static float SnapToCardinal(float yawDeg)
        {
            var eulerY = yawDeg % 360f;
            if (eulerY < 0f)
                eulerY += 360f;
            return Mathf.Round(eulerY / 90f) * 90f;
        }
    }
}
