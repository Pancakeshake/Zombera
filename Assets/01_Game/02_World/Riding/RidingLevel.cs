// Scope: the rider's Riding level, the single read every riding skill effect goes through.
using Zombera.Characters;

namespace Zombera.World.Riding
{
    /// <summary>One indirection so every Riding effect reads the same number.</summary>
    public static class RidingLevel
    {
        /// <summary>The rider's effective Riding level; a missing rider reads the floor.</summary>
        public static int For(Unit rider)
        {
            var stats = rider != null ? rider.Stats : null;
            return stats != null ? stats.GetEffectiveLevel(UnitStatKey.Riding) : UnitStats.MinSkillLevel;
        }
    }
}
