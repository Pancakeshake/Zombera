// Integer tile key shared by the adopted-terrain reapply plan and the tile registry.
// A struct rather than a Unity type so the plan is unit-testable offline.
using System;

namespace Zombera.Landscaping
{
    public readonly struct LandscapeTileKey : IEquatable<LandscapeTileKey>
    {
        public LandscapeTileKey(int x, int z)
        {
            X = x;
            Z = z;
        }

        public int X { get; }

        public int Z { get; }

        public bool Equals(LandscapeTileKey other) => X == other.X && Z == other.Z;

        public override bool Equals(object obj) => obj is LandscapeTileKey other && Equals(other);

        public override int GetHashCode() => unchecked((X * 397) ^ Z);

        public override string ToString() => X + "," + Z;
    }
}
