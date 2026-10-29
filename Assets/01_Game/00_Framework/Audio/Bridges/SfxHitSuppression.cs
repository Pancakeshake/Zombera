// Scope: pure fixed-buffer rule that stops Melee.HitFlesh double-playing when the same landed hit is blocked.

#region

using UnityEngine;

#endregion

namespace Zombera.Audio
{
    /// <summary>One hit-flesh cue held until the frame's block events are known.</summary>
    public struct SfxPendingHit
    {
        public int DefenderId;
        public int Frame;
        public Vector3 Position;

        /// <summary>Multiplier for the cue's picked volume: 1 for a clean hit, 0.5 for a graze.</summary>
        public float VolumeScale;
    }

    /// <summary>
    ///     A landed melee hit that a blocking defender absorbed publishes both <c>UnitBlockedHitEvent</c> and
    ///     <c>CombatTickResolvedEvent</c> with <c>DidHit=true</c>. Playing both cues double-plays the hit. Hits are
    ///     therefore deferred for the rest of the frame and dropped when that defender blocked on the same frame,
    ///     which is correct whether the block event arrives before or after the tick event.
    ///     Fixed buffers only: no allocations after construction and no per-frame LINQ or dictionaries.
    /// </summary>
    public sealed class SfxHitSuppression
    {
        public const int DefaultCapacity = 8;

        private readonly SfxPendingHit[] _pending;
        private readonly int[] _blockedDefenderIds;
        private readonly int[] _blockedFrames;
        private int _pendingCount;
        private int _blockedCount;

        public SfxHitSuppression() : this(DefaultCapacity)
        {
        }

        public SfxHitSuppression(int capacity)
        {
            if (capacity < 1) capacity = 1;
            _pending = new SfxPendingHit[capacity];
            _blockedDefenderIds = new int[capacity];
            _blockedFrames = new int[capacity];
        }

        public int Capacity => _pending.Length;
        public int PendingCount => _pendingCount;
        public int BlockedCount => _blockedCount;

        public void Reset()
        {
            _pendingCount = 0;
            _blockedCount = 0;
        }

        /// <summary>Remembers that the defender blocked on that frame. Duplicates are ignored.</summary>
        public bool MarkBlocked(int defenderId, int frame)
        {
            if (IsBlocked(defenderId, frame)) return true;
            if (_blockedCount >= _blockedDefenderIds.Length) return false;

            _blockedDefenderIds[_blockedCount] = defenderId;
            _blockedFrames[_blockedCount] = frame;
            _blockedCount++;
            return true;
        }

        public bool IsBlocked(int defenderId, int frame)
        {
            for (var i = 0; i < _blockedCount; i++)
            {
                if (_blockedFrames[i] == frame && _blockedDefenderIds[i] == defenderId) return true;
            }

            return false;
        }

        /// <summary>Holds a hit-flesh cue until <see cref="TryTakeReady" /> releases it in LateUpdate.</summary>
        public bool TryDeferHit(int defenderId, int frame, Vector3 position)
        {
            return TryDeferHit(defenderId, frame, position, 1f);
        }

        /// <summary>
        ///     Holds a hit-flesh cue at <paramref name="volumeScale" /> until <see cref="TryTakeReady" />
        ///     releases it in LateUpdate. A graze uses the same record so a same-frame block still suppresses it.
        /// </summary>
        public bool TryDeferHit(int defenderId, int frame, Vector3 position, float volumeScale)
        {
            if (_pendingCount >= _pending.Length) return false;

            _pending[_pendingCount] = new SfxPendingHit
            {
                DefenderId = defenderId,
                Frame = frame,
                Position = position,
                VolumeScale = volumeScale
            };
            _pendingCount++;
            return true;
        }

        /// <summary>
        ///     Releases the oldest hit queued at or before <paramref name="currentFrame" />.
        ///     <paramref name="suppressed" /> is true when that defender blocked on the hit's own frame.
        /// </summary>
        public bool TryTakeReady(int currentFrame, out SfxPendingHit hit, out bool suppressed)
        {
            var index = -1;
            for (var i = 0; i < _pendingCount; i++)
            {
                if (_pending[i].Frame > currentFrame) continue;
                if (index < 0 || _pending[i].Frame < _pending[index].Frame) index = i;
            }

            if (index < 0)
            {
                hit = default;
                suppressed = false;
                return false;
            }

            hit = _pending[index];
            _pendingCount--;
            _pending[index] = _pending[_pendingCount];
            suppressed = IsBlocked(hit.DefenderId, hit.Frame);
            return true;
        }

        /// <summary>Drops block records from frames that can no longer receive a hit.</summary>
        public void PruneBlocksBefore(int frame)
        {
            var write = 0;
            for (var read = 0; read < _blockedCount; read++)
            {
                if (_blockedFrames[read] < frame) continue;

                _blockedDefenderIds[write] = _blockedDefenderIds[read];
                _blockedFrames[write] = _blockedFrames[read];
                write++;
            }

            _blockedCount = write;
        }
    }
}
