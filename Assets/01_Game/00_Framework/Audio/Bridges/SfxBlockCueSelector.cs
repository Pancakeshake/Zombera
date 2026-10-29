// Scope: pure fixed-capacity rule that turns a break plus a same-frame blocked hit into one cue.

#region

using System;

#endregion

namespace Zombera.Audio
{
    /// <summary>One break decision: the crack always plays, and an out-of-stamina break adds the hurt grunt.</summary>
    public struct SfxBlockBreakResult
    {
        public bool PlaysBlockBreak;
        public bool AddGrunt;
    }

    /// <summary>
    ///     A breaking hit publishes <c>UnitBlockBrokenEvent</c> first, then <c>UnitBlockedHitEvent</c> for the same
    ///     defender later in the same frame, so the block/parry cue must be dropped for that defender. A hit with no
    ///     same-frame break keeps the existing block cue; a parried hit plays the parry cue instead. Ids are raw
    ///     instance ids, so any int (including 0 and negatives) is valid: occupancy is a <see cref="byte" /> state,
    ///     never a sentinel id. Records from older frames are stale and reused. Fixed buffers only: nothing is
    ///     allocated after construction, and a full table may lose a record but can never suppress a defender that
    ///     did not break.
    /// </summary>
    public sealed class SfxBlockCueSelector
    {
        public const int DefaultCapacity = 16;

        private readonly int[] _defenderIds;
        private readonly int[] _frames;
        private readonly byte[] _occupied;
        private int _count;

        public SfxBlockCueSelector() : this(DefaultCapacity)
        {
        }

        public SfxBlockCueSelector(int capacity)
        {
            if (capacity < 1) capacity = 1;
            _defenderIds = new int[capacity];
            _frames = new int[capacity];
            _occupied = new byte[capacity];
        }

        public int Capacity => _defenderIds.Length;

        /// <summary>Number of live (defender, frame) records, never more than <see cref="Capacity" />.</summary>
        public int Count => _count;

        public void Reset()
        {
            Array.Clear(_occupied, 0, _occupied.Length);
            _count = 0;
        }

        /// <summary>Remembers the break and reports the cue it plays.</summary>
        public SfxBlockBreakResult OnBroken(int defenderId, int frame, bool outOfStamina)
        {
            Record(defenderId, frame);
            return new SfxBlockBreakResult
            {
                PlaysBlockBreak = true,
                AddGrunt = outOfStamina
            };
        }

        /// <summary>
        ///     Returns <c>null</c> when this defender already broke on the same frame (the crack is the only sound),
        ///     otherwise the parry cue for a parried hit or the unchanged block cue.
        /// </summary>
        public SfxCueKind? OnBlockedHit(int defenderId, int frame, bool parried)
        {
            if (IsRecorded(defenderId, frame)) return null;
            return parried ? SfxCueKind.MeleeParry : SfxCueKind.MeleeBlock;
        }

        private bool IsRecorded(int defenderId, int frame)
        {
            for (var i = 0; i < _occupied.Length; i++)
            {
                if (_occupied[i] == 0 || _frames[i] != frame) continue;
                if (_defenderIds[i] == defenderId) return true;
            }

            return false;
        }

        private void Record(int defenderId, int frame)
        {
            if (IsRecorded(defenderId, frame)) return;

            PruneBefore(frame);
            var slot = _count < _occupied.Length ? FindFreeSlot() : FindOldestSlot();
            _defenderIds[slot] = defenderId;
            _frames[slot] = frame;
            _occupied[slot] = 1;
            if (_count < _occupied.Length) _count++;
        }

        private int FindFreeSlot()
        {
            for (var i = 0; i < _occupied.Length; i++)
            {
                if (_occupied[i] == 0) return i;
            }

            return 0;
        }

        private int FindOldestSlot()
        {
            var oldest = 0;
            var oldestFrame = int.MaxValue;
            for (var i = 0; i < _occupied.Length; i++)
            {
                if (_occupied[i] == 0 || _frames[i] >= oldestFrame) continue;
                oldest = i;
                oldestFrame = _frames[i];
            }

            return oldest;
        }

        /// <summary>Drops records from frames that can no longer receive a hit in that frame.</summary>
        private void PruneBefore(int frame)
        {
            var write = 0;
            for (var read = 0; read < _occupied.Length; read++)
            {
                if (_occupied[read] == 0 || _frames[read] < frame) continue;

                if (write != read)
                {
                    _defenderIds[write] = _defenderIds[read];
                    _frames[write] = _frames[read];
                    _occupied[write] = 1;
                    _occupied[read] = 0;
                }

                write++;
            }

            for (var i = write; i < _occupied.Length; i++) _occupied[i] = 0;
            _count = write;
        }
    }
}
