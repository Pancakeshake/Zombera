// Derived health state view; never stored on the unit.
namespace Zombera.Health
{
    public enum HealthState : byte
    {
        Healthy = 0,
        Wounded = 1,
        KnockedOut = 2,
        BleedingOut = 3,
        Waking = 4,
        Dead = 5
    }
}
