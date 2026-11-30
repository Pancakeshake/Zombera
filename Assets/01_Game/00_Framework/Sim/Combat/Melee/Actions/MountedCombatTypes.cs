// MountedCombatTypes.cs — Enums and carrier state for horseback, motorcycle, and car drive-by combat.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public enum MountKind
    {
        None = 0,
        Horse = 1,
        Motorcycle = 2,
        CarDriver = 3,
        CarPassengerRight = 4,
        CarPassengerLeft = 5
    }

    public enum MountedAttackMode
    {
        None = 0,
        CouchedLance = 1,
        WindowLeanMelee = 2,
        PassengerBow = 3,
        PassengerFirearm = 4
    }

    /// <summary>Deterministic carrier chassis (horse, motorcycle, or vehicle) moving along an arena pass loop.</summary>
    public sealed class MountedCarrierState
    {
        public int Id;
        public string ModelId;
        public MountKind CarrierKind;

        public SimVec3 Pos;
        public SimVec3 Vel;
        public float SpeedMps;
        public float CruiseSpeedMps;
        public float TurnSpeedScale;
        public float HeadingRad;

        public float HalfWidth;
        public float HalfLength;
        public float CabinMinY;
        public float CabinMaxY;

        // C1-continuous stadium loop inside the +/-14m arena: straight +Z pass at PassX, semicircular U-turns of TurnRadius.
        public float PassX;
        public float HalfStraightZ;
        public float TurnRadius;
        public float ProgressM;
        public int LapsCompleted;
        public bool ReturnLeft;

        public SimVec2 ForwardXZ => new SimVec2(SimMath.Sin(HeadingRad), SimMath.Cos(HeadingRad));

        public SimVec2 RightXZ => new SimVec2(SimMath.Cos(HeadingRad), -SimMath.Sin(HeadingRad));

        /// <summary>Transforms a carrier-local point (x=right, y=up, z=forward) into world coordinates.</summary>
        public SimVec3 LocalToWorld(float localX, float localY, float localZ)
        {
            var fwd = ForwardXZ;
            var right = RightXZ;
            return new SimVec3(
                Pos.x + right.x * localX + fwd.x * localZ,
                Pos.y + localY,
                Pos.z + right.y * localX + fwd.y * localZ);
        }

        /// <summary>Transforms a world-space point into carrier-local coordinates (x=right, y=up, z=forward).</summary>
        public SimVec3 WorldToLocal(SimVec3 world)
        {
            var dx = world.x - Pos.x;
            var dy = world.y - Pos.y;
            var dz = world.z - Pos.z;
            var fwd = ForwardXZ;
            var right = RightXZ;
            return new SimVec3(
                dx * right.x + dz * right.y,
                dy,
                dx * fwd.x + dz * fwd.y);
        }
    }
}
