// Lethality crit probability for the hit that downs a conscious target.
namespace Zombera.Health
{
    public static class CriticalRules
    {
        public static float Chance(WoundKind kind, float attackerSkill01, BodyPart part,
            CombatIntent intent, bool forceCrit)
        {
            if (intent == CombatIntent.Subdue || kind == WoundKind.Electric
                || kind == WoundKind.Fire || kind == WoundKind.ZombieClaw
                || kind == WoundKind.ZombieBite)
                return 0f;

            if (forceCrit) return 1f;

            WoundProfile profile = WoundProfiles.Get(kind);
            float chance = HealthMath.Lerp(profile.CritAtL1, profile.CritAtL100,
                HealthMath.Clamp01(attackerSkill01));

            if (part == BodyPart.Head) chance *= HealthTuning.CriticalHeadMultiplier;
            if (intent == CombatIntent.Kill)
            {
                chance *= HealthTuning.CriticalKillMultiplier;
                if (chance > HealthTuning.CriticalKillCap) chance = HealthTuning.CriticalKillCap;
            }
            return HealthMath.Clamp01(chance);
        }
    }
}
