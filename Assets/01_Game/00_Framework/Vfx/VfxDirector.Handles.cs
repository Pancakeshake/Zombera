// Handles partial: validated handle operations, slot release and pool return.
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        public void Move(VfxHandle handle, Vector3 position, Quaternion rotation)
        {
            if (!TryGetSlot(handle, out var slot)) return;

            _slotPositions[slot] = position;
            _slotRotations[slot] = rotation;
            RefreshSlotScreenFill(slot, position);
            var instance = _slotInstances[slot];
            if (instance != null) instance.Transform.SetPositionAndRotation(position, rotation);
        }

        private float RefreshSlotScreenFill(int slot, Vector3 position)
        {
            var distance = CameraDistance(position);
            if (distance == _cameraDistances[slot]) return distance;

            _cameraDistances[slot] = distance;
            if (!_slotLongLived[slot]) return distance;

            var definition = _slotDefinitions[slot];
            if (definition != null) _budget.UpdateScreenFill(slot, definition.ScreenFill(distance));
            return distance;
        }

        public void SetScale(VfxHandle handle, float scale)
        {
            if (!TryGetSlot(handle, out var slot)) return;

            _slotScales[slot] = SafeScale(scale);
            var instance = _slotInstances[slot];
            if (instance != null) instance.SetScale(_slotScales[slot]);
        }

        public void SetRate(VfxHandle handle, float rate01)
        {
            if (!TryGetSlot(handle, out var slot)) return;

            var instance = _slotInstances[slot];
            if (instance != null) instance.SetRate(Mathf.Clamp01(rate01));
        }

        public void Release(VfxHandle handle, float fadeOutSeconds)
        {
            if (!TryGetSlot(handle, out var slot)) return;
            if (fadeOutSeconds > 0f) FadeOutInstance(slot, fadeOutSeconds);
            ReleaseSlot(slot, true);
        }

        public bool IsVisible(VfxHandle handle)
        {
            if (!TryGetSlot(handle, out var slot)) return false;
            return _slotInstances[slot] != null;
        }

        public VfxKey Key(string id)
        {
            return _keys.GetOrRegister(id);
        }

        private bool TryGetSlot(VfxHandle handle, out int slot)
        {
            slot = handle.Slot;
            return slot >= 0
                   && slot < _handleTable.Capacity
                   && _liveHandles[slot].IsValid
                   && _handleTable.IsLive(handle);
        }

        private void ReleaseSlot(int slot, bool notifyListener)
        {
            if (slot < 0 || slot >= _handleTable.Capacity) return;

            var handle = _liveHandles[slot];
            if (!handle.IsValid) return;

            var listener = _slotListeners[slot];
            if (notifyListener && listener != null) listener.OnVfxGrantChanged(handle, VfxGrant.None);

            ReleaseInstance(slot);
            _largeNear.Release(slot);
            _budget.Unregister(slot);
            _handleTable.Free(handle);

            _liveHandles[slot] = default;
            _slotKeys[slot] = default;
            _slotDefinitions[slot] = null;
            _slotPriorities[slot] = VfxPriority.Ambient;
            _slotListeners[slot] = null;
            _slotGrants[slot] = VfxGrant.None;
            _slotBands[slot] = VfxLodBand.Near;
            _slotInstances[slot] = null;
            _slotPositions[slot] = Vector3.zero;
            _slotRotations[slot] = Quaternion.identity;
            _slotScales[slot] = 1f;
            _cameraDistances[slot] = 1000f;
            _slotLongLived[slot] = false;
        }

        private void ReleaseInstance(int slot)
        {
            var instance = _slotInstances[slot];
            if (instance == null) return;

            if (instance.Owner != null) instance.Owner.Release(instance);
            _slotInstances[slot] = null;
        }
    }
}
