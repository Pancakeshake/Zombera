// Session partial: world-session teardown and the 5 s destroyed-terrain purge.
using UnityEngine;
using Zombera.Core;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        private bool _sessionAllowed = true;
        private float _nextTerrainPurge;

        private bool CheckSession()
        {
            if (WorldSessionGate.IsAllowed)
            {
                _sessionAllowed = true;
                return true;
            }

            if (_sessionAllowed) EndSession();
            _sessionAllowed = false;
            return false;
        }

        private void EndSession()
        {
            for (var slot = 0; slot < _handleTable.Capacity; slot++)
            {
                if (_liveHandles[slot].IsValid) ReleaseSlot(slot, true);
            }

            _expiry.Clear();
            _timedLights.Clear();
            _largeNear.Clear();
            _decals.Clear();
            _colliderCache.Clear();
            _terrainCache.Clear();
            _ripples.Clear();
            FlushFades();
            ClearDustMotesHandle();
            ResetWheels();
            AmbientVfxFlyBudget.Reset();
            _lodCursor = 0;
        }

        private void PurgeTerrainIfDue(float now)
        {
            if (now < _nextTerrainPurge) return;

            _nextTerrainPurge = now + 5f;
            _terrainCache.PurgeDestroyed();
        }
    }
}
