using System;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Host callbacks that drive the lifecycle half of <see cref="MaterializationPlanner" />: spawn
    ///     acknowledgements, refusals/cancellations (back-off), despawn write-back and the turning-layer
    ///     transitions. Kept in a partial so the core planner stays under the file-size limit.
    /// </summary>
    public sealed partial class MaterializationPlanner
    {
        /// <summary>Called by the host when a spawn is acknowledged (zombie/dormant path) or promoted next step.</summary>
        public void NotifySpawned(int person)
        {
            if (!IsValid(person) || _state[person] != (int)MaterializationState.Requested) return;
            _state[person] = (int)MaterializationState.Live;
            if (_tier[person] == 2)
            {
                if (_zombie[person]) _requestedZombies--;
                else _requestedCivilians--;
            }

            _failures[person] = 0;
            _backoffUntil[person] = 0f;
        }

        /// <summary>Called when the host refused the request (queue full, unknown body or a null spawn).</summary>
        public void NotifyRefused(int person, double time)
        {
            if (!IsValid(person) || _state[person] != (int)MaterializationState.Requested) return;
            Refusals++;
            Fail(person, time, false);
        }

        /// <summary>Cancelled requests return to Data; a promoted request that never spawned is treated the same.</summary>
        public void NotifyCancelled(int person, double time)
        {
            if (!IsValid(person)) return;
            var state = _state[person];
            if (state != (int)MaterializationState.Requested && state != (int)MaterializationState.Live) return;
            Cancellations++;
            Fail(person, time, true);
        }

        /// <summary>Writes a live civilian's last position and alive flag back to the record.</summary>
        public void NotifyDespawned(int person, double time, float x, float z, bool alive)
        {
            if (!IsValid(person)) return;
            _store.X[person] = x;
            _store.Z[person] = z;
            if (!alive) _store.State[person] = (int)PersonState.Dead;
            if (_state[person] != (int)MaterializationState.Data) Release(person);
            _failures[person] = 0;
            _backoffUntil[person] = 0f;
            DespawnWriteBacks++;
        }

        public void NotifyDead(int person, double time)
        {
            if (!IsValid(person)) return;
            _store.State[person] = (int)PersonState.Dead;
            if (_state[person] != (int)MaterializationState.Data) Release(person);
        }

        public void NotifyTurned(int person, double time)
        {
            if (!IsValid(person)) return;
            _store.State[person] = (int)PersonState.Turned;
            _dormantRequested[person] = false;
            if (_state[person] == (int)MaterializationState.Data) return;
            if (!_zombie[person]) EmitIfT2(person, MaterializationCommandKind.DespawnCrowd, false);
            Release(person);
            _failures[person] = 0;
        }

        public void NotifyCollapsed(int person, double time)
        {
            if (!IsValid(person)) return;
            _store.State[person] = (int)PersonState.Collapsed;
            _dormantRequested[person] = false;
            if (_state[person] != (int)MaterializationState.Data) Release(person);
        }

        public void NotifyDormantRefused(int person, double time)
        {
            if (!IsValid(person)) return;
            _dormantRequested[person] = false;
            _backoffUntil[person] = (float)time + BackoffSeconds(_failures[person]);
            if (_failures[person] < 4) _failures[person]++;
        }

        public void NotifyDormantSpawned(int person)
        {
            if (IsValid(person)) _dormantRequested[person] = true;
        }

        /// <summary>Live T1 companions; the proxy renderer walks these without a per-frame copy.</summary>
        public int T1PersonAt(int liveIndex)
        {
            return liveIndex >= 0 && liveIndex < _t1Proxies ? _t1People[liveIndex] : -1;
        }
    }
}
