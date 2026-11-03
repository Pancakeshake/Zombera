// Damage-source taxonomy used by the health rules.
namespace Zombera.Health
{
    public enum WoundKind : byte
    {
        Generic = 0,
        Blunt = 1,
        Blade = 2,
        Pierce = 3,
        Bullet = 4,
        Explosive = 5,
        Fire = 6,
        Unarmed = 7,
        Electric = 8,
        ZombieClaw = 9,
        ZombieBite = 10,
        Impact = 11
    }

    public enum WoundBias : byte
    {
        Mixed = 0,
        Subdue = 1,
        Kill = 2,
        SubdueOnly = 3,
        Feed = 4
    }
}
