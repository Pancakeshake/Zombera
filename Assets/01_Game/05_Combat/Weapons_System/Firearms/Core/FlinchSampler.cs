// Samples a "flinch" direction just outside the target's angular silhouette so it can never hit it.
using System;
using Zombera.Core;

namespace Zombera.Combat.Firearms
{
    public static class FlinchSampler
    {
        public const float MarginDegrees = 0.5f;
        public const float RingWidthDegrees = 3.0f;

        private const float TwoPi = 6.283185307179586f;
        private const float DegreesToRadians = 0.017453292519943295f;
        private const float RadiansToDegrees = 57.29577951308232f;
        private const float MinDistance = 0.01f;

        /// <summary>
        /// Conservative angular radius enclosing the whole vertical capsule as seen from the shooter.
        /// The top cap's tangent dominates: angle(centre) + asin(radius / |centre|).
        /// </summary>
        public static float SilhouetteRadiusDegrees(float distance, float targetRadius, float targetHeight)
        {
            var d = distance > MinDistance ? distance : MinDistance;
            var r = targetRadius > 0f ? targetRadius : 0f;
            var half = targetHeight > 0f ? targetHeight * 0.5f : 0f;
            var axial = half > r ? half - r : 0f;
            var centreDistance = (float)Math.Sqrt((axial * axial) + (d * d));
            if (centreDistance <= r)
            {
                return 89f;
            }

            var centreAngle = (float)Math.Atan2(axial, d);
            var sphereAngle = (float)Math.Asin(r / centreDistance);
            var degrees = (centreAngle + sphereAngle) * RadiansToDegrees;
            return degrees > 89f ? 89f : degrees;
        }

        /// <summary>
        /// Direction in the local aim frame, on a ring outside the silhouette. Clearance is the
        /// shot's own spread radius (a shotgun's pellet pattern) so no pellet can reach the target.
        /// </summary>
        public static ConeDirection Sample(
            IRandomSource random,
            float distance,
            float targetRadius,
            float targetHeight,
            float clearanceDegrees = 0f)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            var clearance = clearanceDegrees > 0f ? clearanceDegrees : 0f;
            var inner = SilhouetteRadiusDegrees(distance, targetRadius, targetHeight) + MarginDegrees + clearance;
            var outer = inner + RingWidthDegrees;
            if (outer > 179f)
            {
                outer = 179f;
            }

            if (inner > outer)
            {
                inner = outer;
            }

            var polar = (inner + ((outer - inner) * random.NextFloat01())) * DegreesToRadians;
            var phi = random.NextFloat01() * TwoPi;
            var sin = (float)Math.Sin(polar);
            return new ConeDirection(
                sin * (float)Math.Cos(phi),
                sin * (float)Math.Sin(phi),
                (float)Math.Cos(polar));
        }
    }
}
