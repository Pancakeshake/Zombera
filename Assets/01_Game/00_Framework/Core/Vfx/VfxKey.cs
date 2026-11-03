using System;

namespace Zombera.Vfx
{
    /// <summary>Integer effect key. Resolve once from its string id and cache the value.</summary>
    public readonly struct VfxKey : IEquatable<VfxKey>
    {
        public readonly int Id;

        public VfxKey(int id)
        {
            Id = id;
        }

        public bool IsValid => Id >= 0;

        public bool Equals(VfxKey other) => Id == other.Id;

        public override bool Equals(object obj) => obj is VfxKey other && Equals(other);

        public override int GetHashCode() => Id;

        public static bool operator ==(VfxKey left, VfxKey right) => left.Equals(right);

        public static bool operator !=(VfxKey left, VfxKey right) => !left.Equals(right);

        public override string ToString() => "VfxKey(" + Id + ")";
    }
}
