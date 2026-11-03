// Pure limb and arm effects read by movement, weapons and inventory gates.
namespace Zombera.Health
{
    public struct LimbEffectsResult
    {
        public float MoveMultiplier;
        public bool CanWalk;
        public bool CanSprint;
        public bool CanDodge;
        public float AttackSpeedMultiplier;
        public float MeleeDamageMultiplier;
        public float GunConeMultiplier;
        public float PerceptionMultiplier;
        public float StaminaRegenMultiplier;
        public bool MustDropWeapon;
        public bool FightsUnarmedOffHand;
        public float OffHandUnarmedMultiplier;
        public bool CanUseTwoHanded;
        public bool CanCarryBodies;
        public bool CanAttack;
        public bool CanTreatOthers;
        public bool CanLoot;
    }

    public static class LimbEffects
    {
        public static LimbEffectsResult Compute(VitalsState s)
        {
            var result = new LimbEffectsResult
            {
                MoveMultiplier = 1f,
                CanWalk = true,
                CanSprint = true,
                CanDodge = true,
                AttackSpeedMultiplier = 1f,
                MeleeDamageMultiplier = 1f,
                GunConeMultiplier = 1f,
                PerceptionMultiplier = 1f,
                StaminaRegenMultiplier = 1f,
                CanUseTwoHanded = true,
                CanCarryBodies = true,
                CanAttack = true,
                CanTreatOthers = true,
                CanLoot = true
            };

            ApplyLegs(s, ref result);
            ApplyArms(s, ref result);
            ApplyHeadAndTorso(s, ref result);
            return result;
        }

        public static bool AllowsWeapon(VitalsState s, bool twoHanded)
        {
            bool left = IsWorking(s, BodyPart.LeftArm);
            bool right = IsWorking(s, BodyPart.RightArm);
            if (twoHanded) return left && right;
            return right;
        }

        private static void ApplyLegs(VitalsState s, ref LimbEffectsResult result)
        {
            int broken = 0;
            if (!IsWorking(s, BodyPart.LeftLeg)) broken++;
            if (!IsWorking(s, BodyPart.RightLeg)) broken++;

            if (broken == 0)
            {
                float left = Working01(s, BodyPart.LeftLeg);
                float right = Working01(s, BodyPart.RightLeg);
                float worse = left < right ? left : right;
                result.MoveMultiplier = HealthTuning.LegMoveBase
                    + HealthTuning.LegMoveScale * worse;
            }
            else if (broken == 1)
            {
                result.MoveMultiplier = HealthTuning.OneCrippledLegMove;
                result.CanSprint = false;
                result.CanDodge = false;
            }
            else
            {
                result.MoveMultiplier = HealthTuning.NoLegsMove;
                result.CanWalk = false;
                result.CanSprint = false;
                result.CanDodge = false;
            }
        }

        private static void ApplyArms(VitalsState s, ref LimbEffectsResult result)
        {
            bool leftWorking = IsWorking(s, BodyPart.LeftArm);
            bool rightWorking = IsWorking(s, BodyPart.RightArm);
            float right01 = Working01(s, BodyPart.RightArm);

            float armFactor = HealthTuning.ArmFactorBase + HealthTuning.ArmFactorScale * right01;
            result.AttackSpeedMultiplier *= armFactor;
            result.MeleeDamageMultiplier *= armFactor;
            result.GunConeMultiplier *= 1f + HealthTuning.GunConeArmScale * (1f - right01);

            if (!leftWorking)
            {
                result.CanUseTwoHanded = false;
                result.CanCarryBodies = false;
            }
            if (!rightWorking) result.CanUseTwoHanded = false;

            if (!leftWorking && !rightWorking)
            {
                result.CanAttack = false;
                result.CanTreatOthers = false;
                result.CanCarryBodies = false;
                result.CanLoot = false;
            }

            result.MustDropWeapon = IsCrippled(s, BodyPart.RightArm)
                && !IsSplinted(s, BodyPart.RightArm);
            if (result.MustDropWeapon && leftWorking)
            {
                result.FightsUnarmedOffHand = true;
                float left01 = Working01(s, BodyPart.LeftArm);
                result.OffHandUnarmedMultiplier = HealthTuning.OffHandBase
                    * (HealthTuning.ArmFactorBase + HealthTuning.ArmFactorScale * left01);
            }
        }

        private static void ApplyHeadAndTorso(VitalsState s, ref LimbEffectsResult result)
        {
            float head01 = s.Part01(BodyPart.Head);
            float headFactor = HealthTuning.HeadFactorBase
                + HealthTuning.HeadFactorScale * head01;
            result.GunConeMultiplier /= headFactor;
            result.PerceptionMultiplier *= headFactor;
            result.StaminaRegenMultiplier *= HealthTuning.TorsoStaminaBase
                + HealthTuning.TorsoStaminaScale * s.Part01(BodyPart.Torso);
        }

        private static bool IsCrippled(VitalsState s, BodyPart part)
        {
            return (s.CrippledMask & (1 << (int)part)) != 0;
        }

        private static bool IsSplinted(VitalsState s, BodyPart part)
        {
            return (s.SplintedMask & (1 << (int)part)) != 0;
        }

        private static bool IsWorking(VitalsState s, BodyPart part)
        {
            return !IsCrippled(s, part) || IsSplinted(s, part);
        }

        private static float Working01(VitalsState s, BodyPart part)
        {
            if (IsCrippled(s, part) && IsSplinted(s, part)) return HealthTuning.SplintedPart01;
            return s.Part01(part);
        }
    }
}
