using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Crowd
{
    // The read-only SFX façade of the crowd binding: the static active instance and allocation-free
    // snapshots of the bound civilians. The ordered list is the only state this half adds; the binding
    // half maintains it on bind/return so the indices are stable within a frame.
    public sealed partial class CivilianCrowdSystem
    {
        private readonly List<BoundCivilian> _activeCivilians = new(32);

        /// <summary>The most recently enabled system, or null. Set in OnEnable, cleared in OnDisable.</summary>
        public static CivilianCrowdSystem Active { get; private set; }

        /// <summary>Bound civilians a snapshot can be read for; pending bodies are not counted.</summary>
        public int ActiveCivilianCount => _activeCivilians.Count;

        /// <summary>
        ///     Copies the bound civilian at <paramref name="index" />; the index is stable within a frame and
        ///     pending bodies are skipped. False out of range or when the body has been destroyed.
        /// </summary>
        public bool TryGetActiveCivilian(int index, out CivilianSnapshot civilian)
        {
            if ((uint)index >= (uint)_activeCivilians.Count)
            {
                civilian = default;
                return false;
            }

            var bound = _activeCivilians[index];
            if (bound.Transform == null)
            {
                civilian = default;
                return false;
            }

            civilian = new CivilianSnapshot(bound.Id, bound.PersonId, bound.Transform,
                bound.SpeedMetersPerSecond, bound.Gait, bound.IsFleeing, bound.IsHeld);
            return true;
        }

        /// <summary>
        ///     Reads the world position of the bound body for <paramref name="personId" />. False for a
        ///     negative identity (anonymous civilians are bound as -1, which must never match), an
        ///     unbound identity, or a body that has been destroyed; <paramref name="position" /> is then
        ///     <c>default</c>. A plain scan of the bound list, so it allocates nothing.
        /// </summary>
        public bool TryGetLivePersonPosition(int personId, out Vector3 position)
        {
            if (personId < 0)
            {
                position = default;
                return false;
            }

            for (var i = 0; i < _activeCivilians.Count; i++)
            {
                var bound = _activeCivilians[i];
                if (bound.PersonId != personId) continue;

                if (bound.Transform == null)
                {
                    position = default;
                    return false;
                }

                position = bound.Transform.position;
                return true;
            }

            position = default;
            return false;
        }

        /// <summary>
        ///     True while this crowd still binds <paramref name="civilianId" /> to <paramref name="body" />.
        ///     Dialogue presence uses it so a pooled body reused for another civilian ends the old talk.
        /// </summary>
        public bool IsBoundTo(int civilianId, GameObject body)
        {
            if (body == null) return false;
            return _bindings.TryGetValue(civilianId, out var bound) && bound.Instance == body;
        }

        private void OnEnable()
        {
            Active = this;
            TryHookThreatEvents();
        }

        private void OnDisable()
        {
            if (Active == this) Active = null;
            UnhookThreatEvents();
        }

        /// <summary>Appends a newly bound body, so its snapshot index follows the simulation's order.</summary>
        private void TrackBoundCivilian(BoundCivilian bound)
        {
            _activeCivilians.Add(bound);
        }

        /// <summary>Drops a returned body from the snapshot list.</summary>
        private void UntrackBoundCivilian(BoundCivilian bound)
        {
            _activeCivilians.Remove(bound);
        }

        /// <summary>Copies the pure civilian's per-tick state onto its bound body, once per frame.</summary>
        private static void CacheSnapshotState(BoundCivilian bound, CrowdSimCivilian civilian)
        {
            bound.PersonId = civilian.PersonId;
            bound.SpeedMetersPerSecond = civilian.SpeedMetersPerSecond;
            bound.Gait = civilian.Gait;
            bound.IsFleeing = civilian.IsFleeing;
            bound.IsHeld = civilian.IsHeld;
        }
    }
}
