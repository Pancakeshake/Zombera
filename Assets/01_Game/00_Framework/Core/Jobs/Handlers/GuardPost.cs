// Guard post data: one ground point, a scan radius, a facing and how many guards may stand on it.
// Validation clamps rather than throwing, so a host or an importer can reject a bad post safely.
using System;

namespace Zombera.Jobs.Handlers
{
    public readonly struct GuardPost : IEquatable<GuardPost>
    {
        public const float MinRadius = 1f;
        public const float MaxRadius = 60f;
        public const int MaxWorkersLimit = 8;

        public long Id { get; }

        public JobVec2 Point { get; }

        public float Radius { get; }

        // Degrees, 0 = +Z, 90 = +X.
        public float Facing { get; }

        public int MaxWorkers { get; }

        public GuardPost(long id, JobVec2 point, float radius, float facing, int maxWorkers)
        {
            Id = id;
            Point = point;
            Radius = ClampRadius(radius);
            Facing = NormalizeFacing(facing);
            MaxWorkers = ClampWorkers(maxWorkers);
        }

        public static bool TryCreate(
            long id,
            float x,
            float z,
            float radius,
            float facing,
            int maxWorkers,
            out GuardPost post)
        {
            post = default;
            if (id <= 0L || !IsFinite(x) || !IsFinite(z) || !IsFinite(facing))
            {
                return false;
            }

            post = new GuardPost(id, new JobVec2(x, z), radius, facing, maxWorkers);
            return true;
        }

        public static float ClampRadius(float radius)
        {
            if (!IsFinite(radius) || radius < MinRadius)
            {
                return MinRadius;
            }

            return radius > MaxRadius ? MaxRadius : radius;
        }

        public static int ClampWorkers(int maxWorkers)
        {
            if (maxWorkers < 1)
            {
                return 1;
            }

            return maxWorkers > MaxWorkersLimit ? MaxWorkersLimit : maxWorkers;
        }

        public static float NormalizeFacing(float degrees)
        {
            if (!IsFinite(degrees))
            {
                return 0f;
            }

            var value = degrees % 360f;
            if (value < 0f)
            {
                value += 360f;
            }

            return value;
        }

        public bool Equals(GuardPost other) =>
            Id == other.Id &&
            Point.Equals(other.Point) &&
            Radius.Equals(other.Radius) &&
            Facing.Equals(other.Facing) &&
            MaxWorkers == other.MaxWorkers;

        public override bool Equals(object obj) => obj is GuardPost other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Id.GetHashCode();
                hash = (hash * 397) ^ Point.GetHashCode();
                hash = (hash * 397) ^ Radius.GetHashCode();
                hash = (hash * 397) ^ Facing.GetHashCode();
                return (hash * 397) ^ MaxWorkers;
            }
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
