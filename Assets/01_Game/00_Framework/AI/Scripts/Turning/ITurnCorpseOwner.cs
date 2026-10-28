// ITurnCorpseOwner.cs
// Optional seam for whatever owns a corpse (a pool, a ragdoll rig, a spawner). When the turn fires the
// service asks the owner to release the corpse instead of deactivating it blindly.

#region

using UnityEngine;

#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Implemented by a component that wants to reclaim a turned corpse, for example to return it to a
    ///     pool. Looked up with <see cref="Component.GetComponentInParent{T}" /> so it can live on a parent.
    /// </summary>
    public interface ITurnCorpseOwner
    {
        /// <summary>
        ///     Releases <paramref name="corpse" /> and returns true when the owner handled it. Returning false
        ///     lets the service fall back to deactivating the corpse.
        /// </summary>
        bool TryReleaseCorpse(GameObject corpse);
    }
}
