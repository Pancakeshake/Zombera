// Traversal XP meter: awards once per link, with a fixed 16-slot ring so a call allocates nothing.
namespace Zombera.Traversal
{
    /// <summary>Rate-limits traversal XP per link key; allocation-free after construction.</summary>
    public sealed class TraversalXpMeter
    {
        private const int Capacity = 16;

        private readonly long[] _keys = new long[Capacity];
        private readonly float[] _times = new float[Capacity];
        private int _next;
        private int _count;

        /// <summary>Awards XP unless this key was awarded within the cooldown; the oldest key ages out at 16 entries.</summary>
        public bool TryAward(long linkKey, TraversalKind kind, float now, TraversalTuning tuning, out float xp)
        {
            xp = 0f;
            if (WasAwardedRecently(linkKey, now, tuning.SameLinkXpCooldownSeconds))
            {
                return false;
            }

            xp = kind == TraversalKind.FenceClimb ? tuning.XpFence : tuning.XpWindow;
            _keys[_next] = linkKey;
            _times[_next] = now;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity)
            {
                _count++;
            }
            return true;
        }

        /// <summary>Clears the ring; used when the team changes or a save is loaded.</summary>
        public void Clear()
        {
            for (var i = 0; i < Capacity; i++)
            {
                _keys[i] = 0L;
                _times[i] = 0f;
            }

            _next = 0;
            _count = 0;
        }

        private bool WasAwardedRecently(long linkKey, float now, float cooldown)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_keys[i] != linkKey)
                {
                    continue;
                }

                return now - _times[i] < cooldown;
            }

            return false;
        }
    }
}
