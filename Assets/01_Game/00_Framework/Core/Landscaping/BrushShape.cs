// Circle or rotated-rect brush in world metres. Radius / width / height are the
// OUTER extents; the falloff band sits inside, so Bounds need no extra margin.
using System;

namespace Zombera.Landscaping
{
    public enum BrushKind
    {
        Circle,
        Rect,
    }

    public sealed class BrushShape
    {
        public BrushKind Kind { get; }

        public float CentreX { get; }

        public float CentreZ { get; }

        public float Radius { get; }

        public float Width { get; }

        public float Height { get; }

        public float YawDegrees { get; }

        public float FalloffMeters { get; }

        private BrushShape(BrushKind kind, float centreX, float centreZ, float radius,
                           float width, float height, float yawDegrees, float falloffMeters)
        {
            Kind = kind;
            CentreX = centreX;
            CentreZ = centreZ;
            Radius = radius;
            Width = width;
            Height = height;
            YawDegrees = yawDegrees;
            FalloffMeters = falloffMeters;
        }

        public static BrushShape Circle(float centreX, float centreZ, float radius, float falloffMeters = 0f)
        {
            if (radius <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(radius));
            }

            if (falloffMeters < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(falloffMeters));
            }

            return new BrushShape(BrushKind.Circle, centreX, centreZ, radius, 0f, 0f, 0f, falloffMeters);
        }

        public static BrushShape Rect(float centreX, float centreZ, float width, float height,
                                      float yawDegrees = 0f, float falloffMeters = 0f)
        {
            if (width <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            if (falloffMeters < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(falloffMeters));
            }

            return new BrushShape(BrushKind.Rect, centreX, centreZ, 0f, width, height, yawDegrees, falloffMeters);
        }

        public float Weight(float worldX, float worldZ)
        {
            return Kind == BrushKind.Circle
                ? BrushWeights.Circle(worldX - CentreX, worldZ - CentreZ, Radius, FalloffMeters)
                : BrushWeights.Rect(worldX - CentreX, worldZ - CentreZ, Width, Height, YawDegrees, FalloffMeters);
        }

        /// <summary>Fills a row-major sample rect with weights. Caller owns the buffer.</summary>
        public void FillWeights(int originX, int originZ, int width, int height, float[] weights)
        {
            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            int count = width * height;
            if (weights.Length < count)
            {
                throw new ArgumentException("Weight buffer is too small.", nameof(weights));
            }

            for (int z = 0; z < height; z++)
            {
                float worldZ = WorldSampleGrid.MetresFromSample(originZ + z);
                int row = z * width;
                for (int x = 0; x < width; x++)
                {
                    float worldX = WorldSampleGrid.MetresFromSample(originX + x);
                    weights[row + x] = Weight(worldX, worldZ);
                }
            }
        }

        public void FillWeights(HeightPatch patch, float[] weights)
        {
            if (patch == null)
            {
                throw new ArgumentNullException(nameof(patch));
            }

            FillWeights(patch.OriginX, patch.OriginZ, patch.Width, patch.Height, weights);
        }

        public float MinX
        {
            get
            {
                if (Kind == BrushKind.Circle)
                {
                    return CentreX - Radius;
                }

                return CentreX - ExtentX;
            }
        }

        public float MaxX
        {
            get
            {
                if (Kind == BrushKind.Circle)
                {
                    return CentreX + Radius;
                }

                return CentreX + ExtentX;
            }
        }

        public float MinZ
        {
            get
            {
                if (Kind == BrushKind.Circle)
                {
                    return CentreZ - Radius;
                }

                return CentreZ - ExtentZ;
            }
        }

        public float MaxZ
        {
            get
            {
                if (Kind == BrushKind.Circle)
                {
                    return CentreZ + Radius;
                }

                return CentreZ + ExtentZ;
            }
        }

        private float ExtentX
        {
            get
            {
                double yaw = YawDegrees * Math.PI / 180.0;
                float cos = (float)Math.Abs(Math.Cos(yaw));
                float sin = (float)Math.Abs(Math.Sin(yaw));
                return Width * 0.5f * cos + Height * 0.5f * sin;
            }
        }

        private float ExtentZ
        {
            get
            {
                double yaw = YawDegrees * Math.PI / 180.0;
                float cos = (float)Math.Abs(Math.Cos(yaw));
                float sin = (float)Math.Abs(Math.Sin(yaw));
                return Width * 0.5f * sin + Height * 0.5f * cos;
            }
        }
    }
}
