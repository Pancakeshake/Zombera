// Fixed-capacity rehit cooldown table for vehicle victims: keyed by instance id, no allocation per query.
namespace Zombera.Driving
{
    /// <summary>
    ///     Tracks which victims a moving vehicle hit recently so the same body cannot be damaged on every
    ///     frame it stays inside the footprint. The table has a fixed 16 slots, never allocates after
    ///     construction, and is pure (no UnityEngine) so the offline Driving tests can prove expiry and
    ///     eviction. It is not thread-safe; the drive tick is the only caller.
    /// </summary>
    public sealed class VehicleVictimCooldown
    {
        public const int Capacity = 16;

        private const int NoKey = int.MinValue;

        private readonly int[] _keys = new int[Capacity];
        private readonly float[] _expires = new float[Capacity];

        /// <summary>Creates an empty table with every slot free.</summary>
        public VehicleVictimCooldown()
        {
            for (var i = 0; i < Capacity; i++)
            {
                _keys[i] = NoKey;
            }
        }

        /// <summary>Number of keys currently tracked, including one whose expiry has just passed.</summary>
        public int Count
        {
            get
            {
                var count = 0;
                for (var i = 0; i < Capacity; i++)
                {
                    if (_keys[i] != NoKey)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>
        ///     True while <paramref name="key" /> was marked and its expiry is still ahead of
        ///     <paramref name="now" />. An expired entry is freed on the way out.
        /// </summary>
        public bool IsCooling(int key, float now)
        {
            for (var i = 0; i < Capacity; i++)
            {
                if (_keys[i] != key)
                {
                    continue;
                }

                if (now < _expires[i])
                {
                    return true;
                }

                _keys[i] = NoKey;
                return false;
            }

            return false;
        }

        /// <summary>
        ///     Marks <paramref name="key" /> as hit until <paramref name="now" /> + <paramref name="seconds" />.
        ///     Refreshing an existing key replaces its expiry; a full table evicts an expired slot, else the
        ///     slot that expires soonest. A non-positive duration is ignored.
        /// </summary>
        public void Mark(int key, float now, float seconds)
        {
            if (seconds <= 0f || key == NoKey)
            {
                return;
            }

            var expiry = now + seconds;
            for (var i = 0; i < Capacity; i++)
            {
                if (_keys[i] != key)
                {
                    continue;
                }

                _expires[i] = expiry;
                return;
            }

            var slot = FindFreeSlot();
            if (slot < 0)
            {
                slot = FindEvictionSlot(now);
            }

            _keys[slot] = key;
            _expires[slot] = expiry;
        }

        /// <summary>Forgets every key, e.g. when the car is re-seated and the old contacts are stale.</summary>
        public void Clear()
        {
            for (var i = 0; i < Capacity; i++)
            {
                _keys[i] = NoKey;
            }
        }

        private int FindFreeSlot()
        {
            for (var i = 0; i < Capacity; i++)
            {
                if (_keys[i] == NoKey)
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindEvictionSlot(float now)
        {
            var earliest = 0;
            for (var i = 1; i < Capacity; i++)
            {
                if (_expires[i] <= now)
                {
                    return i;
                }

                if (_expires[i] < _expires[earliest])
                {
                    earliest = i;
                }
            }

            return earliest;
        }
    }
}
