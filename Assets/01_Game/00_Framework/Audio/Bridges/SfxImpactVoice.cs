// Scope: the per-frame one-voice arbiter for weapon impact sounds, shared by the bridge and its offline tests.
using System;
using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>Where an impact cue is actually played; the bridge resolves cue and service, the tests record it.</summary>
    public interface ISfxImpactPlayback
    {
        void PlayImpactCue(SfxCueKind kind, Vector3 position);
    }

    /// <summary>
    ///     Holds this frame's <c>WeaponHitEvent</c> impacts until the VFX surface cue can replace them. A sink call
    ///     within <see cref="MatchRadiusMeters" /> consumes a pending hit, and a hit raised after the sink call is
    ///     matched against that call's recorded point at flush time, so either event order produces one voice.
    ///     Fixed arrays only: every path is allocation-free.
    /// </summary>
    public sealed class SfxImpactVoice
    {
        public const int Capacity = 16;
        public const float MatchRadiusMeters = 0.25f;
        private const float MatchRadiusSquared = MatchRadiusMeters * MatchRadiusMeters;

        private struct PendingImpact
        {
            public Vector3 Point;
            public SfxCueKind Kind;
        }

        private struct SinkMark
        {
            public Vector3 Point;
            public bool Used;
        }

        private readonly PendingImpact[] _pending = new PendingImpact[Capacity];
        private readonly SinkMark[] _marks = new SinkMark[Capacity];
        private readonly ISfxImpactPlayback _playback;
        private int _pendingCount;
        private int _markCount;

        public SfxImpactVoice(ISfxImpactPlayback playback)
        {
            _playback = playback;
        }

        public int PendingCount => _pendingCount;

        /// <summary>
        ///     Records a hit for the end-of-frame flush. A full buffer plays the incoming hit immediately, so no hit
        ///     is dropped even when more than <see cref="Capacity" /> hits arrive in one frame.
        /// </summary>
        public void Hit(Vector3 point, SfxCueKind kind)
        {
            if (kind == SfxCueKind.None) return;
            if (_pendingCount == Capacity)
            {
                PlayNow(point, kind);
                return;
            }

            _pending[_pendingCount++] = new PendingImpact { Point = point, Kind = kind };
        }

        /// <summary>Plays one hit without buffering it (a full buffer, and the immediate-play control path).</summary>
        public void PlayNow(Vector3 point, SfxCueKind kind)
        {
            if (kind == SfxCueKind.None) return;
            _playback.PlayImpactCue(kind, point);
        }

        /// <summary>The VFX path: consume a matching hit, remember this point for a later hit, then play the surface cue.</summary>
        public void SinkImpact(SfxCueKind kind, Vector3 point)
        {
            var consumed = ConsumePending(point);
            RecordMark(point, consumed);
            _playback.PlayImpactCue(kind, point);
        }

        /// <summary>End of frame: every hit the surface cue did not already voice plays its own cue, then buffers clear.</summary>
        public void Flush()
        {
            for (var i = 0; i < _pendingCount; i++)
            {
                if (TryUseMark(_pending[i].Point)) continue;
                _playback.PlayImpactCue(_pending[i].Kind, _pending[i].Point);
            }

            _pendingCount = 0;
            _markCount = 0;
        }

        public void Clear()
        {
            _pendingCount = 0;
            _markCount = 0;
        }

        private bool ConsumePending(Vector3 point)
        {
            var best = -1;
            var bestSqr = MatchRadiusSquared;
            for (var i = 0; i < _pendingCount; i++)
            {
                var sqr = (_pending[i].Point - point).sqrMagnitude;
                if (sqr > bestSqr) continue;
                bestSqr = sqr;
                best = i;
            }

            if (best < 0) return false;
            RemovePendingAt(best);
            return true;
        }

        private void RemovePendingAt(int index)
        {
            for (var i = index; i < _pendingCount - 1; i++) _pending[i] = _pending[i + 1];
            _pendingCount--;
        }

        private void RecordMark(Vector3 point, bool used)
        {
            if (_markCount == Capacity)
            {
                Array.Copy(_marks, 1, _marks, 0, Capacity - 1);
                _markCount--;
            }

            _marks[_markCount++] = new SinkMark { Point = point, Used = used };
        }

        private bool TryUseMark(Vector3 point)
        {
            for (var i = 0; i < _markCount; i++)
            {
                if (_marks[i].Used) continue;
                if ((_marks[i].Point - point).sqrMagnitude > MatchRadiusSquared) continue;
                _marks[i].Used = true;
                return true;
            }

            return false;
        }
    }
}
