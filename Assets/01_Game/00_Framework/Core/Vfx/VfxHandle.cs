using System;

namespace Zombera.Vfx
{
    /// <summary>A stable slot plus generation pair. A freed slot's old handle never becomes live again.</summary>
    public readonly struct VfxHandle : IEquatable<VfxHandle>
    {
        public readonly int Slot;
        public readonly int Generation;

        public VfxHandle(int slot, int generation)
        {
            Slot = slot;
            Generation = generation;
        }

        /// <summary>False for the default value, which is used as a "no handle" result.</summary>
        public bool IsValid => Slot >= 0 && Generation > 0;

        public bool Equals(VfxHandle other) => Slot == other.Slot && Generation == other.Generation;

        public override bool Equals(object obj) => obj is VfxHandle other && Equals(other);

        public override int GetHashCode() => (Slot * 397) ^ Generation;

        public static bool operator ==(VfxHandle left, VfxHandle right) => left.Equals(right);

        public static bool operator !=(VfxHandle left, VfxHandle right) => !left.Equals(right);

        public override string ToString() => "VfxHandle(" + Slot + ":" + Generation + ")";
    }
}
