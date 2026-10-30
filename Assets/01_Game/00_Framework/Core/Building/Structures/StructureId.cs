// Monotonic structure identity (PLAN §8.2): a readonly long wrapper so ids cannot be mixed up.
using System;
using System.Globalization;

namespace Zombera.Building
{
    /// <summary>
    /// Identity of one player structure. The value is a monotonic long allocated per save by
    /// <see cref="StructureIdAllocator"/> and never reused; 0 means "none".
    /// </summary>
    public readonly struct StructureId : IEquatable<StructureId>, IComparable<StructureId>
    {
        public readonly long Value;

        public StructureId(long value)
        {
            if (value < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Structure ids are non-negative.");
            }

            Value = value;
        }

        /// <summary>The unassigned id (value 0).</summary>
        public static StructureId None => default;

        public bool IsNone => Value == 0L;

        public bool Equals(StructureId other) => Value == other.Value;

        public override bool Equals(object obj) => obj is StructureId other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public int CompareTo(StructureId other) => Value.CompareTo(other.Value);

        public static bool operator ==(StructureId a, StructureId b) => a.Value == b.Value;

        public static bool operator !=(StructureId a, StructureId b) => a.Value != b.Value;

        public static bool operator <(StructureId a, StructureId b) => a.Value < b.Value;

        public static bool operator >(StructureId a, StructureId b) => a.Value > b.Value;

        public static bool operator <=(StructureId a, StructureId b) => a.Value <= b.Value;

        public static bool operator >=(StructureId a, StructureId b) => a.Value >= b.Value;

        public static explicit operator long(StructureId id) => id.Value;

        public static explicit operator StructureId(long value) => new StructureId(value);

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
    }
}
