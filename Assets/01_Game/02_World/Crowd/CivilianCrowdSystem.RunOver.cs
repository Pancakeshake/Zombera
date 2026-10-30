using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     The run-over seam of the Unity binding: one active civilian — held or not, identified or anonymous —
    ///     is taken out of the crowd and its body handed to the caller. It shares the detach bookkeeping with
    ///     <see cref="Release" />, so a later <see cref="ReturnDetached" /> still pools the body.
    /// </summary>
    public sealed partial class CivilianCrowdSystem
    {
        /// <summary>
        ///     Takes any active civilian out of the crowd and hands over its bound body. Works without a prior
        ///     hold, unlike <see cref="Release" />. On success the civilian leaves the pure simulation like a
        ///     <see cref="CivilianReleaseMode.Detach" /> release (never in the despawn list the binding
        ///     recycles from, its slot freed), its binding is dropped, the body is left visible with the gate
        ///     forgetting its id and registered for <see cref="ReturnDetached" />, and
        ///     <see cref="CivilianDetached" /> fires once. An identified civilian also reports its death
        ///     exactly once through <see cref="PersonDespawned" />, forwarded from the pure simulation.
        ///     <paramref name="body" /> is null when no body had bound yet. False, with a null
        ///     <paramref name="body" />, when the simulation is missing or the id is not an active civilian.
        /// </summary>
        public bool TryRemoveCivilian(int civilianId, out GameObject body)
        {
            body = null;
            if (_simulation == null) return false;

            _bindings.TryGetValue(civilianId, out var bound);
            if (!_simulation.TryRemoveCivilian(civilianId, out var personId)) return false;

            body = DetachCivilianBinding(civilianId, personId, bound);
            return true;
        }
    }
}
