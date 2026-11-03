namespace Zombera.Vfx
{
    /// <summary>
    ///     Importance rank. Higher values outrank lower ones; <see cref="Critical" /> is never budget-culled.
    /// </summary>
    public enum VfxPriority
    {
        WorldDressing = 0,
        Ambient = 1,
        ActiveCombat = 2,
        PlayerBase = 3,
        Critical = 4
    }
}
