// X/Z ground-plane vector used by jobs so core code never depends on an engine vector type.
using System;

namespace Zombera.Jobs
{
    public readonly struct JobVec2 : IEquatable<JobVec2>
    {
        public static readonly JobVec2 Zero = new JobVec2(0f, 0f);

        public float X { get; }
        public float Z { get; }

        public JobVec2(float x, float z)
        {
            X = x;
            Z = z;
        }

        public float DistanceSq(JobVec2 other)
        {
            var dx = X - other.X;
            var dz = Z - other.Z;
            return (dx * dx) + (dz * dz);
        }

        public float Distance(JobVec2 other) => (float)Math.Sqrt(DistanceSq(other));

        public bool Equals(JobVec2 other) => X.Equals(other.X) && Z.Equals(other.Z);

        public override bool Equals(object obj) => obj is JobVec2 other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (X.GetHashCode() * 397) ^ Z.GetHashCode();
            }
        }

        public override string ToString() => "(" + X + ", " + Z + ")";
    }
}
