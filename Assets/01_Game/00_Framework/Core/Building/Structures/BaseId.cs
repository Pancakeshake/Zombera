// Base identity (PLAN §8.4): one claim flag creates one base id.
using System;
using System.Globalization;

namespace Zombera.Building
{
    /// <summary>Identity of one claimed base; 0 means "none".</summary>
    public readonly struct BaseId : IEquatable<BaseId>, IComparable<BaseId>
    {
        public readonly long Value;

        public BaseId(long value)
        {
            if (value < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Base ids are non-negative.");
            }

            Value = value;
        }

        public static BaseId None => default;

        public bool IsNone => Value == 0L;

        public bool Equals(BaseId other) => Value == other.Value;

        public override bool Equals(object obj) => obj is BaseId other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public int CompareTo(BaseId other) => Value.CompareTo(other.Value);

        public static bool operator ==(BaseId a, BaseId b) => a.Value == b.Value;

        public static bool operator !=(BaseId a, BaseId b) => a.Value != b.Value;

        public static explicit operator long(BaseId id) => id.Value;

        public static explicit operator BaseId(long value) => new BaseId(value);

        public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
    }
}
