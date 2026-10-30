// Monotonic structure-id allocator (PLAN §8.2): ids are never reused, even after a restore.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Allocates <see cref="StructureId"/> values for one save. A loaded save calls
    /// <see cref="RestoreFromMaxSavedId(long)"/> once; later calls never move the cursor backwards,
    /// so an id that was already issued in this session can never be handed out again.
    /// </summary>
    public sealed class StructureIdAllocator
    {
        private long _lastIssued;

        public long LastIssued => _lastIssued;

        public StructureId PeekNext() => new StructureId(_lastIssued + 1L);

        /// <summary>Allocates the next id. The first id of a fresh save is 1.</summary>
        public StructureId Next()
        {
            _lastIssued++;
            return new StructureId(_lastIssued);
        }

        /// <summary>Restores the cursor from the largest id found in a save.</summary>
        public void RestoreFromMaxSavedId(long maxSavedId)
        {
            if (maxSavedId < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(maxSavedId), maxSavedId, "Saved structure ids are non-negative.");
            }

            if (maxSavedId > _lastIssued)
            {
                _lastIssued = maxSavedId;
            }
        }

        /// <summary>Restores the cursor from the largest saved id struct.</summary>
        public void RestoreFromMaxSavedId(StructureId maxSavedId) => RestoreFromMaxSavedId(maxSavedId.Value);

        /// <summary>Creates an allocator positioned after a save's largest id.</summary>
        public static StructureIdAllocator FromMaxSavedId(long maxSavedId)
        {
            var allocator = new StructureIdAllocator();
            allocator.RestoreFromMaxSavedId(maxSavedId);
            return allocator;
        }
    }
}
