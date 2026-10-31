// Test-only shim: the real WeaponCategory lives in WeaponSystem.cs, which needs UnityEngine.
// The enum numbers are asserted against the REAL file by AssetMappingTests, so drift cannot hide.
namespace Zombera.Combat
{
    public enum WeaponCategory
    {
        Pistol,
        Rifle,
        Shotgun,
        Melee,
        Throwable,
        Bow
    }
}
