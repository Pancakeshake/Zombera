// Wake gate and projected blood for knocked-out units.
namespace Zombera.Health
{
    public static class WakeRules
    {
        public static bool CanWake(VitalsState s)
        {
            if (s.OutElapsed < s.OutMinSeconds) return false;
            return PassesVitals(s);
        }

        public static bool PassesVitals(VitalsState s)
        {
            if (s.Part01(BodyPart.Head) < HealthTuning.WakeVitalFraction) return false;
            if (s.Part01(BodyPart.Torso) < HealthTuning.WakeVitalFraction) return false;
            float line = HealthMath.Lerp(HealthTuning.WakeBloodL1, HealthTuning.WakeBloodL100, s.Con01);
            return s.Blood >= line;
        }

        public static float ProjectedBlood(VitalsState s)
        {
            float halfLife = HealthMath.Lerp(HealthTuning.ClotHalfLifeL1, HealthTuning.ClotHalfLifeL100, s.Con01);
            return s.Blood - s.BleedRate * halfLife / HealthTuning.Ln2;
        }
    }
}
