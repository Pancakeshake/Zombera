// Activation can't be interrupted, so summing frame time and giving up at a limit only threw a working load back to the menu. This trips only when many frames in a row show no evidence of work.

using System;

namespace Zombera.Core
{
    /// <summary>
    ///     Detects a world-scene activation that has stopped showing evidence of work. Unity-free so the decision
    ///     can be tested without an editor; the caller supplies the frame time, scene progress and allocated bytes.
    /// </summary>
    public sealed class WorldSceneActivationWatchdog
    {
        /// <summary>A progress move larger than this (scene progress is 0..1) is evidence of work.</summary>
        private const float ProgressEvidence = 0.0001f;

        /// <summary>Below this, the loading screen's own churn could mask a real stall.</summary>
        private const long AllocationEvidenceBytes = 16L * 1024L * 1024L;

        /// <summary>Without a memory reading, a frame this long is taken as Unity working.</summary>
        private const float BusyFrameSeconds = 1f;

        private readonly float _windowSeconds;
        private float _stalledSeconds;
        private float _secondsSinceEvidence;
        private bool _hasMarks;
        private float _lastProgress;
        private long _lastAllocatedBytes;

        public WorldSceneActivationWatchdog(float stallWindowSeconds)
        {
            _windowSeconds = stallWindowSeconds < 2f ? 2f : stallWindowSeconds;
        }

        /// <summary>Consecutive seconds with no evidence of work, since the last evidence.</summary>
        public float StalledSeconds
        {
            get { return _stalledSeconds; }
        }

        /// <summary>Uncapped real seconds since the last evidence; the trip decision still uses StalledSeconds.</summary>
        public float SecondsSinceEvidence
        {
            get { return _secondsSinceEvidence; }
        }

        /// <summary>Records this frame; returns <c>true</c> once the no-progress window has elapsed.</summary>
        public bool Tick(float frameSeconds, float progress, long allocatedBytes)
        {
            if (!_hasMarks)
            {
                _hasMarks = true;
                ResetEvidence();
                _lastProgress = progress;
                _lastAllocatedBytes = allocatedBytes;
                return false;
            }

            if (HasEvidence(progress, allocatedBytes, frameSeconds))
            {
                ResetEvidence();
                _lastProgress = progress;
                _lastAllocatedBytes = allocatedBytes;
                return false;
            }

            if (frameSeconds > 0f)
            {
                // one long frame is Unity busy, so it counts for no more than a second; only many frames with no evidence add up.
                _stalledSeconds += Math.Min(frameSeconds, BusyFrameSeconds);
                _secondsSinceEvidence += frameSeconds;
            }

            return _stalledSeconds >= _windowSeconds;
        }

        private void ResetEvidence()
        {
            _stalledSeconds = 0f;
            _secondsSinceEvidence = 0f;
        }

        private bool HasEvidence(float progress, long allocatedBytes, float frameSeconds)
        {
            if (progress - _lastProgress > ProgressEvidence)
                return true;

            if (allocatedBytes > 0 &&
                Math.Abs(allocatedBytes - _lastAllocatedBytes) >= AllocationEvidenceBytes)
                return true;

            return allocatedBytes <= 0 && frameSeconds >= BusyFrameSeconds;
        }
    }
}
