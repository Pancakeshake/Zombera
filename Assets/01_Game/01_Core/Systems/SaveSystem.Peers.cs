// Keeps every live SaveSystem on the same save folder in step when a slot is deleted or renamed.
// Boot.unity and the system prefabs carry two instances: SaveManager and GameManager hold one, while
// FindFirstObjectByType callers (the save menus) can get the other.

#region

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

#endregion

namespace Zombera.Core
{
    public sealed partial class SaveSystem
    {
        private static readonly List<SaveSystem> _liveInstances = new();

        private void RegisterLiveInstance()
        {
            lock (_liveInstances)
            {
                if (!_liveInstances.Contains(this)) _liveInstances.Add(this);
            }
        }

        private void UnregisterLiveInstance()
        {
            lock (_liveInstances)
            {
                _liveInstances.Remove(this);
            }
        }

        private void ForgetSlotInAllInstances(string slotId)
        {
            ForgetSlot(slotId);

            SaveSystem[] instances;
            lock (_liveInstances)
            {
                instances = _liveInstances.ToArray();
            }

            var folder = GetIndexFilePath();
            foreach (var instance in instances)
            {
                if (ReferenceEquals(instance, this)) continue;
                if (!string.Equals(instance.GetIndexFilePath(), folder, StringComparison.OrdinalIgnoreCase)) continue;

                instance.ForgetSlot(slotId);
            }
        }

        private void ForgetSlot(string slotId)
        {
            WaitForSlotWrite(slotId);

            lock (_saveSlots)
            {
                _saveSlots.Remove(slotId);
                _unwrittenSlots.Remove(slotId);
            }

            if (CurrentSlotId == slotId) CurrentSlotId = null;

            SlotRemoved?.Invoke(slotId);
        }

        // Writes run on the thread pool and never need the main thread, so this cannot deadlock.
        private void WaitForSlotWrite(string slotId)
        {
            Task activeWrite;
            lock (_writeLock)
            {
                _activeSlotWrites.TryGetValue(slotId, out activeWrite);
            }

            activeWrite?.Wait();
        }
    }
}
