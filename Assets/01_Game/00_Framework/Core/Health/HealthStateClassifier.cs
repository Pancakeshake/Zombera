// Classifies a vitals snapshot into the derived HealthState view.
namespace Zombera.Health
{
    public static class HealthStateClassifier
    {
        public static HealthState Classify(VitalsState s)
        {
            if (s.IsDead) return HealthState.Dead;
            if (s.IsOut)
            {
                if (WakeRules.ProjectedBlood(s) < HealthRules.BleedOutLine(s))
                    return HealthState.BleedingOut;
                return HealthState.KnockedOut;
            }
            if (s.GroggyLeft > 0f) return HealthState.Waking;
            if (AnyPartWounded(s) || s.Blood < HealthTuning.WoundedBlood)
                return HealthState.Wounded;
            return HealthState.Healthy;
        }

        private static bool AnyPartWounded(VitalsState s)
        {
            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                if (s.Part01((BodyPart)i) < HealthTuning.WoundedPartFraction) return true;
            }
            return false;
        }
    }
}
