// The documented flinch silhouette: angle of the top cap's centre plus asin(radius / |centre|).
using System;

namespace Zombera.LogicTests.Firearm
{
    internal static class ExpectedSilhouette
    {
        public static float Degrees(float distance, float targetRadius, float targetHeight)
        {
            var d = distance > 0.01f ? distance : 0.01f;
            var r = targetRadius > 0f ? targetRadius : 0f;
            var half = targetHeight > 0f ? targetHeight * 0.5f : 0f;
            var axial = half > r ? half - r : 0f;
            var centreDistance = (float)Math.Sqrt((axial * axial) + (d * d));
            if (centreDistance <= r)
            {
                return 89f;
            }

            var radians = Math.Atan2(axial, d) + Math.Asin(r / centreDistance);
            var degrees = (float)(radians * (180.0 / Math.PI));
            return degrees > 89f ? 89f : degrees;
        }
    }
}
