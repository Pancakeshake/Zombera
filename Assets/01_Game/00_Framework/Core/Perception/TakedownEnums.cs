// Closed enums for the takedown rules (mode, weapon class, target type, refusal reason).
namespace Zombera.Perception
{
    public enum TakedownMode
    {
        Assassinate = 0,
        Knockout = 1
    }

    public enum TakedownWeaponClass
    {
        Blade = 0,
        Blunt = 1,
        Unarmed = 2,

        /// <summary>
        ///     Melee's carried-but-unskilled class. It has NO takedown technique: both modes refuse it with
        ///     <see cref="TakedownBlockReason.NoWeaponForMode" />, it carries no weapon bonus and it is as quiet
        ///     as Unarmed. Appended (value 3) so existing saves never renumber.
        /// </summary>
        Improvised = 3
    }

    public enum TakedownTargetType
    {
        Civilian = 0,
        Zombie = 1,
        ArmedGuard = 2,
        HeavyZombie = 3
    }

    public enum TakedownBlockReason
    {
        None = 0,
        NotInStealthPosture = 1,
        NotBehind = 2,
        OutOfReach = 3,
        TargetAware = 4,
        TargetDowned = 5,
        NoKnockoutOnZombie = 6,
        NoWeaponForMode = 7
    }
}
