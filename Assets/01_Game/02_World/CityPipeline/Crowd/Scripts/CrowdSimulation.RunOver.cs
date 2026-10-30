namespace Zombera.World.Crowd
{
    /// <summary>
    ///     The run-over seam of the pure simulation: any active civilian leaves the crowd for a caller that
    ///     already owns its body. It uses the same slot-freeing path as a
    ///     <see cref="CivilianReleaseMode.Detach" /> release and is never added to
    ///     <see cref="DespawnedThisStep" />, so the binding never recycles it. An identified civilian still
    ///     reports its death exactly once through <see cref="PersonDespawned" />.
    /// </summary>
    public sealed partial class CrowdSimulation
    {
        /// <summary>
        ///     Removes one active civilian, held or not, exactly like a detach: the record leaves the active
        ///     set, its slot is freed for the next spawn, its hold state is cleared and no despawn event is
        ///     emitted. <paramref name="personId" /> receives the identity (-1 when anonymous) so the host can
        ///     name the body it handed over. For an identified civilian the existing
        ///     <see cref="PersonDespawned" /> callback fires once with <c>alive = false</c>, the same death
        ///     report <see cref="MarkDead" /> uses; anonymous civilians report nothing. False, with
        ///     <paramref name="personId" /> -1, when the id is not active.
        /// </summary>
        public bool TryRemoveCivilian(int civilianId, out int personId)
        {
            personId = -1;
            if (!TryGetCivilian(civilianId, out var civilian)) return false;

            personId = civilian.PersonId;
            if (civilian.IsHeld) EndHold(civilian);
            DetachCivilian(civilian);
            RaisePersonDespawned(civilian, false);
            return true;
        }
    }
}
