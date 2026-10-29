// OutbreakStep.Restore.cs
// Scope: rebuilding the tick bookkeeping from the store after a delta save has been applied. The store's
// states and cells are authoritative, so the exposed index, the pending transition lists and the barricade
// list all have to be re-derived; without this, people infected in the save would never rise.
//
// Unity-free on purpose: no UnityEngine usings.

using System;

namespace Zombera.World.Population
{
    public sealed partial class OutbreakStep
    {
        public void RebuildPendingFromStore()
        {
            if (TickInProgress)
                throw new InvalidOperationException("cannot rebuild a tick that is in progress");

            Index.Rebuild(Store);
            Array.Clear(_pendingSlot, 0, _pendingSlot.Length);
            Array.Clear(_deathSlot, 0, _deathSlot.Length);
            Array.Clear(_householdQueued, 0, _householdQueued.Length);
            _pendingCount = 0;
            _deathCount = 0;
            _activeCount = 0;
            _barricadeCount = 0;
            for (var i = 0; i < _pendingSlot.Length; i++)
            {
                _pendingSlot[i] = -1;
                _deathSlot[i] = -1;
            }

            for (var person = 0; person < Store.PersonCount; person++)
            {
                var state = Store.State[person];
                if (state == (int)PersonState.Infected || state == (int)PersonState.Collapsed)
                    AddPending(person);
                else if (state == (int)PersonState.Turned && Store.RiseAt[person] > 0f)
                    AddPendingDeath(person);
            }

            for (var household = 0; household < Store.HouseholdCount; household++)
            {
                if (Store.Barricaded[household]) _barricades[_barricadeCount++] = household;
                else if (HasInfectedMember(household) && HasExposedMember(household)) QueueHousehold(household);
            }

            _seedDay = -1;
            _doneToday = 0;
            _stage = TickStage.Idle;
        }
    }
}
