// Brush weight maths: inside-distance -> smoothstep falloff. Shared by brushes and
// protection margins so the same falloff shape is used everywhere.
namespace Zombera.Landscaping
{
    public static class BrushWeights
    {
        public static float Weight(BrushShape shape, float worldX, float worldZ)
        {
            return shape == null ? 0f : shape.Weight(worldX, worldZ);
        }

        public static float SmoothStep(float t)
        {
            if (t <= 0f)
            {
                return 0f;
            }

            if (t >= 1f)
            {
                return 1f;
            }

            return t * t * (3f - 2f * t);
        }

        /// <summary>Circle: radius is the outer edge; the falloff band lies inside it.</summary>
        public static float Circle(float deltaX, float deltaZ, float radius, float falloffMeters)
        {
            double distance = System.Math.Sqrt((double)deltaX * deltaX + (double)deltaZ * deltaZ);
            return FromInsideDistance(radius - (float)distance, falloffMeters);
        }

        /// <summary>Rotated rect: falloff band lies inside the width x height rectangle.</summary>
        public static float Rect(float deltaX, float deltaZ, float width, float height,
                                 float yawDegrees, float falloffMeters)
        {
            double yaw = yawDegrees * System.Math.PI / 180.0;
            float cos = (float)System.Math.Cos(yaw);
            float sin = (float)System.Math.Sin(yaw);
            float localX = deltaX * cos + deltaZ * sin;
            float localZ = -deltaX * sin + deltaZ * cos;
            float insideX = width * 0.5f - System.Math.Abs(localX);
            float insideZ = height * 0.5f - System.Math.Abs(localZ);
            float inside = insideX < insideZ ? insideX : insideZ;
            return FromInsideDistance(inside, falloffMeters);
        }

        /// <summary>Distance from the outer edge, inwards; 0 outside, then smoothstep over falloff.</summary>
        public static float FromInsideDistance(float insideDistance, float falloffMeters)
        {
            if (insideDistance <= 0f)
            {
                return 0f;
            }

            if (falloffMeters <= 0f)
            {
                return 1f;
            }

            return SmoothStep(insideDistance / falloffMeters);
        }
    }
}
