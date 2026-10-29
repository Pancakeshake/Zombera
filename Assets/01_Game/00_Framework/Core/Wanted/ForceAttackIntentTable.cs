// Fixed-capacity force-attack intents: one live intent per attacker, lazily expired, no Dictionary and no
// per-call allocation. Overflow evicts the entry that expires soonest.
namespace Zombera.Wanted
{
    public sealed class ForceAttackIntentTable
    {
        public const int DefaultCapacity = 32;

        private readonly int[] _attackerIds;
        private readonly int[] _targetIds;
        private readonly float[] _expiresAt;
        private int _count;

        public ForceAttackIntentTable() : this(DefaultCapacity)
        {
        }

        public ForceAttackIntentTable(int capacity)
        {
            Capacity = capacity < 1 ? 1 : capacity;
            _attackerIds = new int[Capacity];
            _targetIds = new int[Capacity];
            _expiresAt = new float[Capacity];
        }

        public int Capacity { get; }

        /// <summary>Stored entries; expired entries are dropped lazily by the next Grant/Has/Clear call.</summary>
        public int Count => _count;

        public void Grant(int attackerId, int targetId, float now, float seconds)
        {
            PurgeExpired(now);
            int slot = FindAttacker(attackerId);
            if (slot < 0) slot = ReserveSlot();
            _attackerIds[slot] = attackerId;
            _targetIds[slot] = targetId;
            _expiresAt[slot] = now + seconds;
        }

        /// <summary>
        ///     Extends a live intent only when one already exists for this exact pair. Never creates one:
        ///     a refresh without a grant returns false, which is what keeps AI from acquiring or renewing a
        ///     crime permission. Returns true when the lease was extended.
        /// </summary>
        public bool Refresh(int attackerId, int targetId, float now, float seconds)
        {
            int slot = FindAttacker(attackerId);
            if (slot < 0) return false;

            if (now >= _expiresAt[slot])
            {
                RemoveAt(slot);
                return false;
            }

            if (_targetIds[slot] != targetId) return false;

            _expiresAt[slot] = now + seconds;
            return true;
        }

        public bool Has(int attackerId, int targetId, float now)
        {
            int slot = FindAttacker(attackerId);
            if (slot < 0) return false;
            if (now >= _expiresAt[slot])
            {
                RemoveAt(slot);
                return false;
            }
            return _targetIds[slot] == targetId;
        }

        public void Clear(int attackerId)
        {
            int slot = FindAttacker(attackerId);
            if (slot >= 0) RemoveAt(slot);
        }

        public void ClearTarget(int targetId)
        {
            for (int i = 0; i < _count;)
            {
                if (_targetIds[i] != targetId)
                {
                    i++;
                    continue;
                }
                RemoveAt(i);
            }
        }

        public void ClearAll()
        {
            _count = 0;
        }

        private int FindAttacker(int attackerId)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_attackerIds[i] == attackerId) return i;
            }
            return -1;
        }

        private int ReserveSlot()
        {
            if (_count < Capacity) return _count++;
            int soonest = 0;
            for (int i = 1; i < _count; i++)
            {
                if (_expiresAt[i] < _expiresAt[soonest]) soonest = i;
            }
            return soonest;
        }

        private void PurgeExpired(float now)
        {
            for (int i = 0; i < _count;)
            {
                if (now < _expiresAt[i])
                {
                    i++;
                    continue;
                }
                RemoveAt(i);
            }
        }

        private void RemoveAt(int index)
        {
            int last = _count - 1;
            _attackerIds[index] = _attackerIds[last];
            _targetIds[index] = _targetIds[last];
            _expiresAt[index] = _expiresAt[last];
            _count = last;
        }
    }
}
