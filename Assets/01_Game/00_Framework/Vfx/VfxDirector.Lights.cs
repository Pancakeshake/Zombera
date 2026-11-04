// Lights partial: light requests and listener delivery for visual/light grant changes.
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        public bool RequestLight(VfxHandle handle, VfxPriority priority)
        {
            if (!TryGetSlot(handle, out var slot)) return false;
            if (!_slotLongLived[slot]) return false;

            var accepted = _budget.RequestLight(slot, priority, CameraDistance(_slotPositions[slot]));
            if (accepted) ApplyBudget();
            return accepted;
        }

        public bool HasLight(VfxHandle handle)
        {
            return TryGetSlot(handle, out var slot) && _budget.HasLight(slot);
        }

        /// <summary>
        ///     One spawn-time light per explosion through the normal grant queue. The 0.4 s clock starts at spawn;
        ///     the handle is kept so a recycled slot can never release somebody else's light.
        /// </summary>
        private void RequestSpawnLight(
            VfxEffectDefinition definition,
            int slot,
            VfxHandle handle,
            Vector3 position)
        {
            if (definition == null || definition.LightSeconds <= 0f) return;
            if (!_budget.RequestOneShotLight(
                    slot, VfxPriority.ActiveCombat, CameraDistance(position))) return;

            if (!_timedLights.TryAdd(handle, Time.time + definition.LightSeconds))
            {
                _budget.ReleaseLight(slot);
                return;
            }

            ApplyBudget();
        }

        private void ReleaseExpiredLights(float now)
        {
            var changed = false;
            while (_timedLights.TryPopDue(now, out var handle))
            {
                if (!_handleTable.IsLive(handle)) continue;
                var slot = handle.Slot;
                if (slot < 0 || slot >= _handleTable.Capacity) continue;
                if (_budget.ReleaseLight(slot)) changed = true;
            }

            if (changed) ApplyBudget();
        }

        private void ProcessGrantChanges(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var change = _changes[i];
                var slot = change.Slot;
                if (slot < 0 || slot >= _handleTable.Capacity) continue;
                if (!_liveHandles[slot].IsValid) continue;

                if (!_slotLongLived[slot])
                {
                    _slotGrants[slot] = change.Grant;
                    var oneShot = _slotInstances[slot];
                    if (oneShot != null) oneShot.SetBudgetLight((change.Grant & VfxGrant.Light) != 0);
                    if ((change.Grant & VfxGrant.Visual) == 0) ReleaseSlot(slot, false);
                    continue;
                }

                _slotGrants[slot] = change.Grant;
                if ((change.Grant & VfxGrant.Visual) == 0) ReleaseInstance(slot);
                else EnsureInstance(slot);

                var listener = _slotListeners[slot];
                if (listener != null) listener.OnVfxGrantChanged(_liveHandles[slot], change.Grant);
            }
        }
    }
}
