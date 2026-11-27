// Pure seam between melee resolution and direct-control's block state. No Unity types, no state.
namespace Zombera.Combat.Melee
{
    /// <summary>
    ///     The block state melee resolution reads. Direct-control owns the implementation and the
    ///     hold-stamina drain; melee owns every blocked-hit calculation (PLAN §3 / P2 gap fix).
    /// </summary>
    public interface IMeleeBlockState
    {
        bool IsBlocking { get; }

        /// <summary>Time.time when the current block was raised; used for the parry window.</summary>
        float BlockStartedTime { get; }

        /// <summary>Called once when a hit breaks the block; starts the lockout.</summary>
        void ForceBlockBreak(float lockoutSeconds);
    }
}
