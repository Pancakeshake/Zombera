// Scope: pure fixed-capacity rule that turns one stealth act into its cue(s), including choke pairing.

#region

using System;
using Zombera.AI.Perception.Actions;

#endregion

namespace Zombera.Audio
{
    /// <summary>Up to two cues for one stealth act, in play order: <see cref="First" /> then <see cref="Second" />.</summary>
    public struct SfxStealthCueResult
    {
        public SfxCueKind First;
        public SfxCueKind Second;
        public int Count;
    }

    /// <summary>
    ///     Selection table for <c>StealthActionEvent</c>. A choke (knockout) is the only act that publishes
    ///     <c>Start</c>; remembering (actor, time) there is what tells a silent choke from a blunt knockout when the
    ///     <c>Resolved</c> arrives ~2.5 s later. A missing actor never pairs, so a null-actor knockout is blunt.
    ///     Ids are raw instance ids, so any int (including 0 and negatives) is valid: occupancy is a
    ///     <see cref="byte" /> state, never a sentinel id. Time is always passed in and never read here, and nothing
    ///     is allocated after construction.
    /// </summary>
    public sealed class SfxStealthCueSelector
    {
        public const int DefaultCapacity = 16;

        /// <summary>A knockout resolved later than this after its choke start is treated as a blunt knockout.</summary>
        public const float ChokePairWindowSeconds = 5f;

        private readonly int[] _actorIds;
        private readonly float[] _startTimes;
        private readonly byte[] _occupied;
        private int _count;
        private int _consultations;

        public SfxStealthCueSelector() : this(DefaultCapacity)
        {
        }

        public SfxStealthCueSelector(int capacity)
        {
            if (capacity < 1) capacity = 1;
            _actorIds = new int[capacity];
            _startTimes = new float[capacity];
            _occupied = new byte[capacity];
        }

        public int Capacity => _actorIds.Length;

        /// <summary>Number of live choke records, never more than <see cref="Capacity" />.</summary>
        public int Count => _count;

        /// <summary>Diagnostic: how many events reached <see cref="Select" />, so a test can prove a control never does.</summary>
        public int Consultations => _consultations;

        public void Reset()
        {
            Array.Clear(_occupied, 0, _occupied.Length);
            _count = 0;
        }

        /// <summary>Maps one act to the cues it plays. <paramref name="hasActor" /> is false for a null Actor.</summary>
        public SfxStealthCueResult Select(StealthActionKind kind, StealthActionPhase phase, bool success,
            bool hasActor, int actorId, float time)
        {
            _consultations++;
            switch (kind)
            {
                case StealthActionKind.AlarmShout:
                    return One(SfxCueKind.VoiceAlarmShout);
                case StealthActionKind.Pickpocket:
                    return Pickpocket(phase, success);
                case StealthActionKind.TakedownAssassinate:
                    return Assassinate(phase, success, hasActor, actorId);
                case StealthActionKind.TakedownKnockout:
                    return Knockout(phase, success, hasActor, actorId, time);
                default:
                    return default;
            }
        }

        private static SfxStealthCueResult Pickpocket(StealthActionPhase phase, bool success)
        {
            if (phase != StealthActionPhase.Resolved || success) return default;
            return One(SfxCueKind.PickpocketFumble);
        }

        private SfxStealthCueResult Assassinate(StealthActionPhase phase, bool success, bool hasActor, int actorId)
        {
            if (phase != StealthActionPhase.Resolved) return default;
            if (success) return One(SfxCueKind.TakedownKnifeStab);
            return Failed(hasActor, actorId);
        }

        private SfxStealthCueResult Knockout(StealthActionPhase phase, bool success, bool hasActor, int actorId,
            float time)
        {
            if (phase == StealthActionPhase.Start) return OnChokeStart(hasActor, actorId, time);
            if (phase != StealthActionPhase.Resolved) return default;
            if (!success) return Failed(hasActor, actorId);
            return OnKnockoutResolved(hasActor, actorId, time);
        }

        private SfxStealthCueResult OnChokeStart(bool hasActor, int actorId, float time)
        {
            if (hasActor) Record(actorId, time);
            return One(SfxCueKind.TakedownChoke);
        }

        private SfxStealthCueResult OnKnockoutResolved(bool hasActor, int actorId, float time)
        {
            var paired = hasActor && TakeWithinWindow(actorId, time);
            return paired ? One(SfxCueKind.BodyFall) : Two(SfxCueKind.BodyFall, SfxCueKind.TakedownBluntHit);
        }

        private SfxStealthCueResult Failed(bool hasActor, int actorId)
        {
            if (hasActor) Remove(actorId);
            return One(SfxCueKind.TakedownFailStruggle);
        }

        private static SfxStealthCueResult One(SfxCueKind cue)
        {
            return new SfxStealthCueResult { First = cue, Count = 1 };
        }

        private static SfxStealthCueResult Two(SfxCueKind first, SfxCueKind second)
        {
            return new SfxStealthCueResult { First = first, Second = second, Count = 2 };
        }

        private bool TakeWithinWindow(int actorId, float time)
        {
            var slot = Find(actorId);
            if (slot < 0) return false;
            var paired = time - _startTimes[slot] <= ChokePairWindowSeconds;
            _occupied[slot] = 0;
            _count--;
            return paired;
        }

        private void Record(int actorId, float time)
        {
            var slot = Find(actorId);
            if (slot >= 0)
            {
                _startTimes[slot] = time;
                return;
            }

            slot = _count < _occupied.Length ? FindFreeSlot() : FindOldestSlot();
            _actorIds[slot] = actorId;
            _startTimes[slot] = time;
            _occupied[slot] = 1;
            if (_count < _occupied.Length) _count++;
        }

        private bool Remove(int actorId)
        {
            var slot = Find(actorId);
            if (slot < 0) return false;
            _occupied[slot] = 0;
            _count--;
            return true;
        }

        private int Find(int actorId)
        {
            for (var i = 0; i < _occupied.Length; i++)
            {
                if (_occupied[i] == 0 || _actorIds[i] != actorId) continue;
                return i;
            }

            return -1;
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
            var oldestTime = float.MaxValue;
            for (var i = 0; i < _occupied.Length; i++)
            {
                if (_occupied[i] == 0 || _startTimes[i] >= oldestTime) continue;
                oldest = i;
                oldestTime = _startTimes[i];
            }

            return oldest;
        }
    }
}
