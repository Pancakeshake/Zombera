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
