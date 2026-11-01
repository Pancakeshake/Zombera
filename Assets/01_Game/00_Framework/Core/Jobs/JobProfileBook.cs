// Profile store keyed by session worker id, with the stable SaveKey mapping used by save/load.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed class JobProfileBook
    {
        private readonly Dictionary<long, MemberJobProfile> _byWorker = new();
        private readonly Dictionary<string, long> _workerIdBySaveKey = new(StringComparer.Ordinal);
        private readonly Dictionary<long, string> _saveKeyByWorker = new();
        private readonly Dictionary<string, MemberJobProfile> _pendingBySaveKey = new(StringComparer.Ordinal);

        public int Count => _byWorker.Count;

        public MemberJobProfile GetOrCreate(long workerId) => GetOrCreate(workerId, null);

        public MemberJobProfile GetOrCreate(long workerId, string saveKey)
        {
            if (TryAdoptMapped(workerId, saveKey, out var mapped))
            {
                return mapped;
            }

            if (_byWorker.TryGetValue(workerId, out var existing))
            {
                var hasKey = _saveKeyByWorker.TryGetValue(workerId, out var boundKey) &&
                             !string.IsNullOrEmpty(boundKey);
                if (!hasKey &&
                    !string.IsNullOrEmpty(saveKey) &&
                    _pendingBySaveKey.TryGetValue(saveKey, out var pendingProfile))
                {
                    _pendingBySaveKey.Remove(saveKey);
                    _byWorker[workerId] = pendingProfile;
                    BindSaveKey(workerId, saveKey);
                    return pendingProfile;
                }

                BindSaveKey(workerId, saveKey);
                return existing;
            }

            if (!string.IsNullOrEmpty(saveKey) && _pendingBySaveKey.TryGetValue(saveKey, out var pending))
            {
                _pendingBySaveKey.Remove(saveKey);
                _byWorker[workerId] = pending;
                BindSaveKey(workerId, saveKey);
                return pending;
            }

            var created = new MemberJobProfile();
            _byWorker[workerId] = created;
            BindSaveKey(workerId, saveKey);
            return created;
        }

        // A live worker's stable key can change when a load restores Unit.UnitId after the roster was
        // built. Bind the new key and adopt the restored row that waits under it, replacing the default
        // the pre-restore roster created. A row already mapped to another session id moves here, so one
        // saved row never has two owners. Claims live on the board, not the book, and are untouched.
        public bool RebindWorker(long workerId, string saveKey)
        {
            if (string.IsNullOrEmpty(saveKey) ||
                (_saveKeyByWorker.TryGetValue(workerId, out var bound) &&
                 string.Equals(bound, saveKey, StringComparison.Ordinal)))
            {
                return false;
            }

            if (_pendingBySaveKey.TryGetValue(saveKey, out var pending))
            {
                _pendingBySaveKey.Remove(saveKey);
                _byWorker[workerId] = pending;
                BindSaveKey(workerId, saveKey);
                return true;
            }

            if (!_workerIdBySaveKey.TryGetValue(saveKey, out var mapped) || mapped == workerId)
            {
                BindSaveKey(workerId, saveKey);
                return false;
            }

            if (!_byWorker.TryGetValue(mapped, out var mappedProfile))
            {
                BindSaveKey(workerId, saveKey);
                return false;
            }

            _byWorker.Remove(mapped);
            _byWorker[workerId] = mappedProfile;
            _saveKeyByWorker.Remove(mapped);
            BindSaveKey(workerId, saveKey);
            return true;
        }

        public bool TryGet(long workerId, out MemberJobProfile profile) =>
            _byWorker.TryGetValue(workerId, out profile);

        public bool TryGetSaveKey(long workerId, out string saveKey) =>
            _saveKeyByWorker.TryGetValue(workerId, out saveKey);

        public bool TryGetWorkerId(string saveKey, out long workerId) =>
            _workerIdBySaveKey.TryGetValue(saveKey, out workerId);

        public void BindSaveKey(long workerId, string saveKey)
        {
            if (string.IsNullOrEmpty(saveKey))
            {
                return;
            }

            // A rebind must not leave the old key pointing at this worker, or a later adoption could
            // travel back through it to the wrong member.
            if (_saveKeyByWorker.TryGetValue(workerId, out var previous) &&
                !string.Equals(previous, saveKey, StringComparison.Ordinal) &&
                _workerIdBySaveKey.TryGetValue(previous, out var mapped) && mapped == workerId)
            {
                _workerIdBySaveKey.Remove(previous);
            }

            _saveKeyByWorker[workerId] = saveKey;
            _workerIdBySaveKey[saveKey] = workerId;
        }

        public void Remove(long workerId)
        {
            if (_saveKeyByWorker.TryGetValue(workerId, out var saveKey))
            {
                _saveKeyByWorker.Remove(workerId);
                if (_workerIdBySaveKey.TryGetValue(saveKey, out var mapped) && mapped == workerId)
                {
                    _workerIdBySaveKey.Remove(saveKey);
                }
            }

            _byWorker.Remove(workerId);
        }

        // Restored profiles wait for their save key to appear on a roster worker.
        public void AddPending(string saveKey, MemberJobProfile profile)
        {
            if (string.IsNullOrEmpty(saveKey) || profile == null)
            {
                return;
            }

            _pendingBySaveKey[saveKey] = profile;
        }

        public void CopyWorkerIds(List<long> into)
        {
            if (into == null)
            {
                return;
            }

            into.Clear();
            foreach (var pair in _byWorker)
            {
                into.Add(pair.Key);
            }
        }

        public void CopyPendingSaveKeys(List<string> into)
        {
            if (into == null)
            {
                return;
            }

            into.Clear();
            foreach (var pair in _pendingBySaveKey)
            {
                into.Add(pair.Key);
            }
        }

        public bool TryGetPending(string saveKey, out MemberJobProfile profile)
        {
            profile = null;
            return !string.IsNullOrEmpty(saveKey) && _pendingBySaveKey.TryGetValue(saveKey, out profile);
        }

        public void Clear()
        {
            _byWorker.Clear();
            _workerIdBySaveKey.Clear();
            _saveKeyByWorker.Clear();
            _pendingBySaveKey.Clear();
        }

        private bool TryAdoptMapped(long workerId, string saveKey, out MemberJobProfile profile)
        {
            profile = null;
            if (string.IsNullOrEmpty(saveKey) || !_workerIdBySaveKey.TryGetValue(saveKey, out var mapped))
            {
                return false;
            }

            if (mapped == workerId && _byWorker.TryGetValue(workerId, out profile))
            {
                return true;
            }

            if (!_byWorker.TryGetValue(mapped, out profile))
            {
                return false;
            }

            // The roster id changed across a reload: move the saved profile to its new id.
            _byWorker.Remove(mapped);
            _byWorker[workerId] = profile;
            _saveKeyByWorker.Remove(mapped);
            BindSaveKey(workerId, saveKey);
            return true;
        }
    }
}
