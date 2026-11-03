// Attacker-side intent: whether the attacker wants to subdue, kill or just hit.
namespace Zombera.Health
{
    public enum CombatIntent : byte
    {
        Default = 0,
        Subdue = 1,
        Kill = 2
    }
}
