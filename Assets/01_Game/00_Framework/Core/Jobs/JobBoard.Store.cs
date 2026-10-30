// JobBoard slot storage helpers: read, allocate/free slots, state transitions and owner re-binding.
using System;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        private bool TryReadSlot(int slot, out JobRecord record)
        {
            record = null;
            return (uint)slot < _slots.Count && (record = _slots[slot]) != null;
        }

        private bool TryRebindOwner(in JobSpec spec, out JobId id)
        {
            id = JobId.None;
            var ownerKey = OwnerKeyOf(in spec);
            for (var i = 0; i < _slots.Count; i++)
            {
                var record = _slots[i];
                if (record == null || !record.AwaitingOwner)
                {
                    continue;
                }

                if (OwnerKeyOf(record.Spec) != ownerKey ||
                    !string.Equals(record.Spec.TypeId, spec.TypeId, StringComparison.Ordinal))
                {
                    continue;
                }

                var previousColumn = ColumnIndexOf(record.Spec);
                record.Spec = spec;
                record.AwaitingOwner = false;
                record.State = JobState.Posted;
                _spatial.Remove(previousColumn, i);
                _spatial.Add(ColumnIndexOf(in spec), i, spec.Position);
                id = record.Id;
                return true;
            }

            return false;
        }

        private int AllocateSlot()
        {
            if (_freeSlots.Count > 0)
            {
                return _freeSlots.Pop();
            }

            _slots.Add(null);
            return _slots.Count - 1;
        }

        private void RemoveRecord(JobRecord record, int slot)
        {
            _spatial.Remove(ColumnIndexOf(record.Spec), slot);
            _slotById.Remove(record.Id.Value);
            _slots[slot] = null;
            _freeSlots.Push(slot);
            if (_activeCount > 0)
            {
                _activeCount--;
            }
        }

        private void SetState(JobRecord record, JobState state)
        {
            if (record.State == state)
            {
                return;
            }

            record.State = state;
            JobStateChanged?.Invoke(record.Id, state);
        }
    }
}
