// First aid: bandage a bleed and splint a crippled limb.
namespace Zombera.Health
{
    public static class FirstAidRules
    {
        public static float TreatSeconds(float medical01)
        {
            return HealthMath.Lerp(HealthTuning.TreatSecondsL1,
                HealthTuning.TreatSecondsL100, medical01);
        }

        public static float StoppedFraction(float medical01)
        {
            return HealthMath.Lerp(HealthTuning.StoppedFractionL1,
                HealthTuning.StoppedFractionL100, medical01);
        }

        public static void ApplyBandage(VitalsState s, float medical01)
        {
            s.BleedRate *= 1f - StoppedFraction(medical01);
            if (s.BleedRate < HealthTuning.BleedStopThreshold) s.BleedRate = 0f;
        }

        public static bool ApplySplint(VitalsState s, BodyPart limb)
        {
            if (!BodyPartTable.IsLimb(limb)) return false;
            int bit = 1 << (int)limb;
            if ((s.CrippledMask & bit) == 0) return false;
            s.SplintedMask |= bit;
            return true;
        }

        public static bool CanTreat(in LimbEffectsResult medic, bool isSelf)
        {
            return medic.CanTreatOthers;
        }
    }
}
