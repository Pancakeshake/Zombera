// Test-only copy of the LIVE CombatAttackStyle values. CatalogDataTests asserts it equals the values
// parsed out of p1\src\...\CombatAttackPresentationRegistry.cs, so this shim cannot drift unnoticed.
namespace Zombera.Combat
{
    public enum CombatAttackStyle
    {
        Unknown = 0,
        Jab = 1,
        Cross = 2,
        Hook = 3,
        Uppercut = 4,
        Knee = 5,
        LowKick = 6,
        Combo = 7,
        SwordSlash = 8,
        SwordLightB = 9,
        SwordLightC = 10,
        SwordLightD = 11,
        ZombieBite = 12,
        ZombieScratch = 13,
        SwordHeavyA = 14,
        SwordHeavyB = 15,
        BluntLight = 16,
        BluntHeavy = 17,
        ImprovisedLight = 18,
        ImprovisedHeavy = 19
    }
}
