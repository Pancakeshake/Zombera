// CasingTable — the read side: the mesh ladder, the Crafting seam (TakeNear), chunk unload and the
// counters the renderer and the offline suite read. All of it is a scan of the 512-record table.
namespace Zombera.Combat.Firearms
{
    public sealed partial class CasingTable
    {
        /// <summary>Five meshes at most, laddered so a glance reads single / handful / heap.</summary>
        public static int InstancesFor(int count)
        {
            if (count <= 1) return 1;
            if (count <= 3) return 2;
            if (count <= 7) return 3;
            if (count <= 15) return 4;
            return 5;
        }

        /// <summary>Removes the nearest pile within radius and returns its casing count; 0 if none.</summary>
        public int TakeNear(float x, float y, float z, float radius)
        {
            var best = -1;
            var bestDistance = radius * radius;
            for (var i = 0; i < _nextSlot; i++)
            {
                if (!_piles[i].Alive)
                {
                    continue;
                }

                var dx = _piles[i].X - x;
                var dy = _piles[i].Y - y;
                var dz = _piles[i].Z - z;
                var distance = (dx * dx) + (dy * dy) + (dz * dz);
                if (distance > bestDistance)
                {
                    continue;
                }

                bestDistance = distance;
                best = i;
            }

            if (best < 0)
            {
                return 0;
            }

            var count = _piles[best].Count;
            Free(best);
            Version++;
            return count;
        }

        /// <summary>Drops every pile whose XZ falls inside the unloading tile; counts the brass lost.</summary>
        public int DiscardChunk(float minX, float minZ, float maxX, float maxZ)
        {
            var discarded = 0;
            for (var i = 0; i < _nextSlot; i++)
            {
                if (!_piles[i].Alive || _piles[i].X < minX || _piles[i].X > maxX ||
                    _piles[i].Z < minZ || _piles[i].Z > maxZ)
                {
                    continue;
                }

                discarded += _piles[i].Count;
                Free(i);
            }

            if (discarded > 0)
            {
                ChunkDiscarded += discarded;
                Version++;
            }

            return discarded;
        }

        public bool TryGetPile(int index, out CasingPile pile)
        {
            if (index < 0 || index >= _nextSlot || !_piles[index].Alive)
            {
                pile = default;
                return false;
            }

            pile = _piles[index];
            return true;
        }

        public int StandingCount()
        {
            var standing = 0;
            for (var i = 0; i < _nextSlot; i++)
            {
                if (_piles[i].Alive)
                {
                    standing += _piles[i].Count;
                }
            }

            return standing;
        }

        public void Totals(bool visibleOnly, float visibleRadius, out int standing, out int instances)
        {
            standing = 0;
            instances = 0;
            var radiusSquared = visibleRadius * visibleRadius;
            for (var i = 0; i < _nextSlot; i++)
            {
                if (!_piles[i].Alive)
                {
                    continue;
                }

                standing += _piles[i].Count;
                if (visibleOnly && DistanceSquared(i) > radiusSquared)
                {
                    continue;
                }

                instances += InstancesFor(_piles[i].Count);
            }
        }

        public int PilesInArea(float x, float z, float radius)
        {
            var count = 0;
            var radiusSquared = radius * radius;
            for (var i = 0; i < _nextSlot; i++)
            {
                if (!_piles[i].Alive)
                {
                    continue;
                }

                var dx = _piles[i].X - x;
                var dz = _piles[i].Z - z;
                if ((dx * dx) + (dz * dz) <= radiusSquared)
                {
                    count++;
                }
            }

            return count;
        }

        public int MaxPileCount()
        {
            var max = 0;
            for (var i = 0; i < _nextSlot; i++)
            {
                if (_piles[i].Alive && _piles[i].Count > max)
                {
                    max = _piles[i].Count;
                }
            }

            return max;
        }
    }
}
