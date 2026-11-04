// Protection blend over a patch: 0 = free, 1 = fully protected. Margins ramp
// outward over the margin band with the same smoothstep as brush falloff.
using System;

namespace Zombera.Landscaping
{
    public sealed class ProtectionMask
    {
        private float[] _blend;

        public int OriginX { get; private set; }

        public int OriginZ { get; private set; }

        public int Width { get; private set; }

        public int Height { get; private set; }

        public ProtectionMask(int originX, int originZ, int width, int height)
        {
            Reset(originX, originZ, width, height);
        }

        /// <summary>
        ///     Re-arms this mask for another rect, reusing the blend buffer when it is large enough. The decal
        ///     geometry rebuilds on every pointer move, so it must not allocate a mask per rebuild.
        /// </summary>
        public void Reset(int originX, int originZ, int width, int height)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            OriginX = originX;
            OriginZ = originZ;
            Width = width;
            Height = height;
            int count = width * height;
            if (_blend == null || _blend.Length < count)
            {
                _blend = new float[count];
            }
            else
            {
                Array.Clear(_blend, 0, count);
            }
        }

        public int SampleCount => Width * Height;

        public float GetBlend(int index)
        {
            return _blend[index];
        }

        public float GetBlend(int localX, int localZ)
        {
            return _blend[localZ * Width + localX];
        }

        public void SetBlend(int localX, int localZ, float value)
        {
            _blend[localZ * Width + localX] = value < 0f ? 0f : (value > 1f ? 1f : value);
        }

        public void Clear()
        {
            Array.Clear(_blend, 0, _blend.Length);
        }

        public void StampAll()
        {
            int count = Width * Height;
            for (int i = 0; i < count; i++)
            {
                _blend[i] = 1f;
            }
        }

        /// <summary>Stamps a capsule chain. <paramref name="pointsXZ"/> is interleaved x,z world metres.</summary>
        public void StampPolyline(float[] pointsXZ, float widthMeters, float marginMeters)
        {
            ValidatePoints(pointsXZ, 2);
            if (widthMeters < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(widthMeters));
            }

            if (marginMeters < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(marginMeters));
            }

            float half = widthMeters * 0.5f;
            for (int z = 0; z < Height; z++)
            {
                float worldZ = WorldSampleGrid.MetresFromSample(OriginZ + z);
                for (int x = 0; x < Width; x++)
                {
                    float worldX = WorldSampleGrid.MetresFromSample(OriginX + x);
                    StampPolylineSample(worldX, worldZ, half, marginMeters, pointsXZ, z * Width + x);
                }
            }
        }

        private void StampPolylineSample(float worldX, float worldZ, float halfWidth, float marginMeters,
                                         float[] pointsXZ, int index)
        {
            float best = 0f;
            for (int p = 0; p + 3 < pointsXZ.Length; p += 2)
            {
                float distance = DistanceToSegment(worldX, worldZ,
                                                   pointsXZ[p], pointsXZ[p + 1],
                                                   pointsXZ[p + 2], pointsXZ[p + 3]);
                float blend = Ramp(distance, halfWidth, marginMeters);
                if (blend > best)
                {
                    best = blend;
                }
            }

            if (best > _blend[index])
            {
                _blend[index] = best;
            }
        }

        /// <summary>Stamps a filled polygon with an outward margin ramp. Points are interleaved x,z.</summary>
        public void StampPolygon(float[] pointsXZ, float marginMeters)
        {
            ValidatePoints(pointsXZ, 3);
            if (marginMeters < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(marginMeters));
            }

            int pointCount = pointsXZ.Length / 2;
            for (int z = 0; z < Height; z++)
            {
                float worldZ = WorldSampleGrid.MetresFromSample(OriginZ + z);
                for (int x = 0; x < Width; x++)
                {
                    float worldX = WorldSampleGrid.MetresFromSample(OriginX + x);
                    float blend = PolygonBlend(pointsXZ, pointCount, worldX, worldZ, marginMeters);
                    int index = z * Width + x;
                    if (blend > _blend[index])
                    {
                        _blend[index] = blend;
                    }
                }
            }
        }

        private static float PolygonBlend(float[] pointsXZ, int pointCount, float worldX, float worldZ,
                                          float marginMeters)
        {
            if (PointInPolygon(pointsXZ, pointCount, worldX, worldZ))
            {
                return 1f;
            }

            if (marginMeters <= 0f)
            {
                return 0f;
            }

            float distance = DistanceToPolygon(pointsXZ, pointCount, worldX, worldZ);
            return Ramp(distance, 0f, marginMeters);
        }

        /// <summary>Applies protection to brush weights: w *= (1 - blend).</summary>
        public void Apply(float[] weights)
        {
            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }

            int count = Width * Height;
            if (weights.Length < count)
            {
                throw new ArgumentException("Weight buffer is too small.", nameof(weights));
            }

            for (int i = 0; i < count; i++)
            {
                weights[i] *= 1f - _blend[i];
            }
        }

        private static float Ramp(float distance, float halfWidth, float marginMeters)
        {
            if (distance <= halfWidth)
            {
                return 1f;
            }

            if (marginMeters <= 0f)
            {
                return 0f;
            }

            float t = (distance - halfWidth) / marginMeters;
            if (t >= 1f)
            {
                return 0f;
            }

            return 1f - BrushWeights.SmoothStep(t);
        }

        private static float DistanceToPolygon(float[] pointsXZ, int pointCount, float x, float z)
        {
            float best = float.MaxValue;
            for (int i = 0; i < pointCount; i++)
            {
                int next = (i + 1) % pointCount;
                float distance = DistanceToSegment(x, z,
                                                   pointsXZ[i * 2], pointsXZ[i * 2 + 1],
                                                   pointsXZ[next * 2], pointsXZ[next * 2 + 1]);
                if (distance < best)
                {
                    best = distance;
                }
            }

            return best;
        }

        private static float DistanceToSegment(float px, float pz, float ax, float az, float bx, float bz)
        {
            float vx = bx - ax;
            float vz = bz - az;
            float wx = px - ax;
            float wz = pz - az;
            float lengthSquared = vx * vx + vz * vz;
            float t = lengthSquared <= 1e-12f ? 0f : (wx * vx + wz * vz) / lengthSquared;
            if (t < 0f)
            {
                t = 0f;
            }
            else if (t > 1f)
            {
                t = 1f;
            }

            float dx = px - (ax + t * vx);
            float dz = pz - (az + t * vz);
            return (float)Math.Sqrt((double)dx * dx + (double)dz * dz);
        }

        private static bool PointInPolygon(float[] pointsXZ, int pointCount, float x, float z)
        {
            bool inside = false;
            int previous = pointCount - 1;
            for (int i = 0; i < pointCount; i++)
            {
                float xi = pointsXZ[i * 2];
                float zi = pointsXZ[i * 2 + 1];
                float xj = pointsXZ[previous * 2];
                float zj = pointsXZ[previous * 2 + 1];
                bool straddles = (zi > z) != (zj > z);
                if (straddles && x < (xj - xi) * (z - zi) / (zj - zi) + xi)
                {
                    inside = !inside;
                }

                previous = i;
            }

            return inside;
        }

        private static void ValidatePoints(float[] pointsXZ, int minimumPoints)
        {
            if (pointsXZ == null)
            {
                throw new ArgumentNullException(nameof(pointsXZ));
            }

            if (pointsXZ.Length < minimumPoints * 2 || (pointsXZ.Length & 1) != 0)
            {
                throw new ArgumentException("Expected interleaved x,z point pairs.", nameof(pointsXZ));
            }
        }
    }
}
