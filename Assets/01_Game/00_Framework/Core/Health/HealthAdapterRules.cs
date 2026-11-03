// Scope: pure bridges between the legacy damage route and the vitals rules.
namespace Zombera.Health
{
    /// <summary>Mirrors the integer values of <c>Zombera.Combat.DamageType</c> without a Core dependency.</summary>
    public enum LegacyDamageType : byte
    {
        Generic = 0,
        Melee = 1,
        Ranged = 2,
        Explosion = 3,
        Fire = 4
    }

    public static class HealthAdapterRules
    {
        /// <summary>2 Hz vitals tick.</summary>
        public const float TickIntervalSeconds = 0.5f;

        public static WoundKind KindForLegacy(int damageTypeIndex)
        {
            if (damageTypeIndex == 3) return WoundKind.Explosive;
            if (damageTypeIndex == 4) return WoundKind.Fire;
            return WoundKind.Generic;
        }

        /// <summary>
        ///     Hit point to capsule coordinates. heightAboveFeet and capsuleHeight are metres; lateral is
        ///     a signed offset along the defender's right vector. height01 is clamped 0..1; lateral01 is
        ///     lateral / radius and stays unclamped.
        /// </summary>
        public static void PointToCapsule(float heightAboveFeet, float capsuleHeight, float lateral,
            float radius, out float height01, out float lateral01)
        {
            if (capsuleHeight > 0f)
            {
                height01 = heightAboveFeet / capsuleHeight;
                if (height01 < 0f) height01 = 0f;
                else if (height01 > 1f) height01 = 1f;
            }
            else
            {
                height01 = 0f;
            }

            lateral01 = radius > 0f ? lateral / radius : 0f;
        }

        public static bool NeedsTick(VitalsState s)
        {
            if (s == null || s.IsDead) return false;
            if (s.BleedRate > 0f || s.IsOut || s.GroggyLeft > 0f || s.BloodLost > 0f) return true;

            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                if (s.Stun[i] > 0f || s.Wound[i] > 0f) return true;
            }

            return false;
        }
    }
}
