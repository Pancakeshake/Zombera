// Monotonic job identity (long, saved, never reused) with value equality.
using System;

namespace Zombera.Jobs
{
    public readonly struct JobId : IEquatable<JobId>
    {
        public static readonly JobId None = default;

        public long Value { get; }

        public JobId(long value)
        {
            Value = value;
        }

        public bool IsNone => Value == 0L;

        public bool Equals(JobId other) => Value == other.Value;

        public override bool Equals(object obj) => obj is JobId other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString();

        public static bool operator ==(JobId left, JobId right) => left.Value == right.Value;

        public static bool operator !=(JobId left, JobId right) => left.Value != right.Value;
    }
}
