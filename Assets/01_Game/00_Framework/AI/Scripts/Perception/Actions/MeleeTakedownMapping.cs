// MeleeTakedownMapping — the two closed enum tables between Stealth's takedown rules and Melee's live
// implementation (MELEE-ADAPTER.md §1). Deliberately explicit and exhaustive: the two weapon enums number
// their values differently (MeleeClass.Unarmed = 3 but TakedownWeaponClass.Unarmed = 2, and each one's
// 2/3 is the other's Improvised), so a cast would silently swap Unarmed with Improvised.
//
// Pure: no Unity API and no state, so the tables are unit-tested without Unity objects.
using Zombera.Combat.Melee;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Translates the rules' enum values to and from Melee's.</summary>
    public static class MeleeTakedownMapping
    {
        /// <summary>
        ///     Melee's equipped weapon class -> the rules' class. ALWAYS used before the roll, so the
        ///     NoWeaponForMode gate sees the real weapon (Improvised stays Improvised and is refused).
        /// </summary>
        public static TakedownWeaponClass ToTakedownWeapon(MeleeClass meleeClass)
        {
            switch (meleeClass)
            {
                case MeleeClass.Blade: return TakedownWeaponClass.Blade;
                case MeleeClass.Blunt: return TakedownWeaponClass.Blunt;
                case MeleeClass.Improvised: return TakedownWeaponClass.Improvised;
                default: return TakedownWeaponClass.Unarmed;
            }
        }

        /// <summary>The rules' weapon class -> the MeleeClass handed to TryResolveMeleeTakedown.</summary>
        public static MeleeClass ToMeleeClass(TakedownWeaponClass weapon)
        {
            switch (weapon)
            {
                case TakedownWeaponClass.Blade: return MeleeClass.Blade;
                case TakedownWeaponClass.Blunt: return MeleeClass.Blunt;
                case TakedownWeaponClass.Improvised: return MeleeClass.Improvised;
                default: return MeleeClass.Unarmed;
            }
        }

        /// <summary>Rules mode -> Melee's kind (only Assassinate differs; both closed enums have two usable values).</summary>
        public static TakedownKind ToMeleeKind(TakedownMode mode)
        {
            return mode == TakedownMode.Assassinate ? TakedownKind.Assassinate : TakedownKind.Knockout;
        }
    }
}
