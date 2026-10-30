// Gameplay-facing weapon class for firearms. Mirrors WeaponCategory for guns without making the
// accuracy presets depend on Zombera.Data (they stay pure C# so the offline tests can link them).
namespace Zombera.Combat.Firearms
{
    public enum FirearmClass
    {
        None = 0,
        Pistol = 1,
        Rifle = 2,
        SMG = 3,
        Shotgun = 4
    }
}
