// SimVec.cs — Pure value-type math vectors and bounds for Zombera.Sim (noEngineReferences: true).
// Lowercase public fields (x, y, z) intentionally match UnityEngine.Vector2/Vector3 JsonUtility save layouts.

using System;

namespace Zombera.Sim
{
    [Serializable]
    public struct SimVec2 : IEquatable<SimVec2>
    {
        public float x;
        public float y;

        public SimVec2(float x, float y)
        {
            this.x = x;
            this.y = y;
        }

        public static SimVec2 Zero => new SimVec2(0f, 0f);
        public static SimVec2 One => new SimVec2(1f, 1f);
        public float SqrMagnitude => x * x + y * y;
        public float Magnitude => SimMath.Sqrt(x * x + y * y);

        public SimVec2 Normalized
        {
            get
            {
                var mag = Magnitude;
                return mag > 1e-6f ? new SimVec2(x / mag, y / mag) : Zero;
            }
        }

        public static float Dot(SimVec2 a, SimVec2 b) => a.x * b.x + a.y * b.y;
        public static float Distance(SimVec2 a, SimVec2 b) => (a - b).Magnitude;
        public static float SqrDistance(SimVec2 a, SimVec2 b) => (a - b).SqrMagnitude;
        public static SimVec2 Min(SimVec2 a, SimVec2 b) => new SimVec2(SimMath.Min(a.x, b.x), SimMath.Min(a.y, b.y));
        public static SimVec2 Max(SimVec2 a, SimVec2 b) => new SimVec2(SimMath.Max(a.x, b.x), SimMath.Max(a.y, b.y));
        public static SimVec2 Lerp(SimVec2 a, SimVec2 b, float t)
        {
            var c = SimMath.Clamp01(t);
            return new SimVec2(a.x + (b.x - a.x) * c, a.y + (b.y - a.y) * c);
        }

        public static SimVec2 operator +(SimVec2 a, SimVec2 b) => new SimVec2(a.x + b.x, a.y + b.y);
        public static SimVec2 operator -(SimVec2 a, SimVec2 b) => new SimVec2(a.x - b.x, a.y - b.y);
        public static SimVec2 operator -(SimVec2 a) => new SimVec2(-a.x, -a.y);
        public static SimVec2 operator *(SimVec2 a, float d) => new SimVec2(a.x * d, a.y * d);
        public static SimVec2 operator *(float d, SimVec2 a) => new SimVec2(a.x * d, a.y * d);
        public static SimVec2 operator /(SimVec2 a, float d) => new SimVec2(a.x / d, a.y / d);

        public bool Equals(SimVec2 other) => x.Equals(other.x) && y.Equals(other.y);
        public override bool Equals(object obj) => obj is SimVec2 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y);
        public override string ToString() => "(" + x + ", " + y + ")";
    }

    [Serializable]
    public struct SimVec3 : IEquatable<SimVec3>
    {
        public float x;
        public float y;
        public float z;

        public SimVec3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static SimVec3 Zero => new SimVec3(0f, 0f, 0f);
        public static SimVec3 Up => new SimVec3(0f, 1f, 0f);
        public static SimVec3 Forward => new SimVec3(0f, 0f, 1f);
        public static SimVec3 Right => new SimVec3(1f, 0f, 0f);

        public float SqrMagnitude => x * x + y * y + z * z;
        public float Magnitude => SimMath.Sqrt(x * x + y * y + z * z);
        public SimVec2 XZ => new SimVec2(x, z);

        public SimVec3 Normalized
        {
            get
            {
                var mag = Magnitude;
                return mag > 1e-6f ? new SimVec3(x / mag, y / mag, z / mag) : Zero;
            }
        }

        public static float Dot(SimVec3 a, SimVec3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static SimVec3 Cross(SimVec3 a, SimVec3 b) =>
            new SimVec3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public static float Distance(SimVec3 a, SimVec3 b) => (a - b).Magnitude;
        public static float DistanceXZ(SimVec3 a, SimVec3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return SimMath.Sqrt(dx * dx + dz * dz);
        }

        public static float SqrDistanceXZ(SimVec3 a, SimVec3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

        public static SimVec3 Lerp(SimVec3 a, SimVec3 b, float t)
        {
            var c = SimMath.Clamp01(t);
            return new SimVec3(a.x + (b.x - a.x) * c, a.y + (b.y - a.y) * c, a.z + (b.z - a.z) * c);
        }

        public static SimVec3 operator +(SimVec3 a, SimVec3 b) => new SimVec3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static SimVec3 operator -(SimVec3 a, SimVec3 b) => new SimVec3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static SimVec3 operator -(SimVec3 a) => new SimVec3(-a.x, -a.y, -a.z);
        public static SimVec3 operator *(SimVec3 a, float d) => new SimVec3(a.x * d, a.y * d, a.z * d);
        public static SimVec3 operator *(float d, SimVec3 a) => new SimVec3(a.x * d, a.y * d, a.z * d);
        public static SimVec3 operator /(SimVec3 a, float d) => new SimVec3(a.x / d, a.y / d, a.z / d);

        public bool Equals(SimVec3 other) => x.Equals(other.x) && y.Equals(other.y) && z.Equals(other.z);
        public override bool Equals(object obj) => obj is SimVec3 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y, z);
        public override string ToString() => "(" + x + ", " + y + ", " + z + ")";
    }

    [Serializable]
    public struct SimBoundsXZ
    {
        public float minX;
        public float minZ;
        public float maxX;
        public float maxZ;

        public SimBoundsXZ(float minX, float minZ, float maxX, float maxZ)
        {
            this.minX = minX;
            this.minZ = minZ;
            this.maxX = maxX;
            this.maxZ = maxZ;
        }

        public bool Contains(float x, float z) => x >= minX && x <= maxX && z >= minZ && z <= maxZ;
        public float CenterX => (minX + maxX) * 0.5f;
        public float CenterZ => (minZ + maxZ) * 0.5f;
    }
}
