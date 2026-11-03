// Whether an attacker may choose a target that is already down.
namespace Zombera.Health
{
    public static class KnockoutTargetRules
    {
        public static bool MayTarget(CombatIntent intent, bool targetDowned, bool attackerIsZombie)
        {
            if (attackerIsZombie) return true;
            if (!targetDowned) return true;
            return intent == CombatIntent.Kill;
        }
    }
}
