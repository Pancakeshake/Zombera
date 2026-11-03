namespace Zombera.Vfx
{
    /// <summary>How an impact was caused. The impact matrix is indexed by this value.</summary>
    public enum ImpactClass
    {
        Bullet = 0,
        Pellet = 1,
        Blade = 2,
        Blunt = 3,
        Blocked = 4,
        Parried = 5,
        Explosion = 6,
        VehicleScrape = 7,
        Footstep = 8,
        Hoof = 9,
        Wheel = 10,
        Splash = 11,
        Placement = 12,
        Destruction = 13
    }
}
