// CasingTable — the cap. "Smallest" already measured as the best retention (6,440 of 6,858 in the
// street run) but the freshness grace, not the policy, is what protects the pile just made.
namespace Zombera.Combat.Firearms
{
    public sealed partial class CasingTable
    {
        private const float NearPlayerRadiusSquared = 150f * 150f;

        private void EvictOne(float now)
        {
            var victim = -1;
            var bestKey = 0f;
            var fallback = -1;
            var fallbackKey = 0f;
            for (var i = 0; i < _nextSlot; i++)
            {
                if (!_piles[i].Alive)
                {
                    continue;
                }

                var key = EvictionKey(i);
                if (IsFresh(i, now))
                {
                    if (fallback < 0 || IsBetter(key, fallbackKey))
                    {
                        fallback = i;
                        fallbackKey = key;
                    }

                    continue;
                }

                if (victim < 0 || IsBetter(key, bestKey))
                {
                    victim = i;
                    bestKey = key;
                }
            }

            if (victim < 0)
            {
                victim = fallback;
                if (victim >= 0)
                {
                    ProtectedEvictions++;
                }
            }

            if (victim < 0)
            {
                return;
            }

            var count = _piles[victim].Count;
            LostCasings += count;
            if (DistanceSquared(victim) <= NearPlayerRadiusSquared)
            {
                LostCasingsNearPlayer += count;
            }

            Free(victim);
            Evictions++;
            Version++;
        }

        private bool IsFresh(int index, float now) => now - _piles[index].LastLanded < GraceSeconds;

        private bool IsBetter(float key, float bestKey)
        {
            return Policy == CasingEviction.Farthest ? key > bestKey : key < bestKey;
        }

        private float EvictionKey(int index)
        {
            switch (Policy)
            {
                case CasingEviction.Oldest: return _piles[index].Serial;
                case CasingEviction.Farthest: return DistanceSquared(index);
                default: return _piles[index].Count;
            }
        }

        private float DistanceSquared(int index)
        {
            var dx = _piles[index].X - CameraX;
            var dz = _piles[index].Z - CameraZ;
            return (dx * dx) + (dz * dz);
        }
    }
}
