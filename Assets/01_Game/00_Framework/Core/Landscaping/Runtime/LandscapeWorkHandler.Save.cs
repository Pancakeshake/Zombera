// Save/restore for an in-progress job. Done units, worker claims, dirt-paid
// flags and yield carries travel in the DTO; the world XP ledger lives in
// LandscapeSaveData instead. A resumed job never re-commits a done unit and
// never re-pays XP (the ledger counts job visits, not commits).
using System;

namespace Zombera.Landscaping
{
    public sealed partial class LandscapeWorkHandler
    {
        public LandscapeJobState Capture()
        {
            if (_job == null)
            {
                throw new InvalidOperationException("No job to capture.");
            }

            LandscapeJobState state = _job.CaptureBase();
            CaptureClaims(state);
            CaptureDirtPaid(state);
            CaptureTouches(state);
            return state;
        }

        public void Restore(LandscapeJobState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            Start(LandscapeJob.Restore(state));
            RestoreClaims(state);
            RestoreDirtPaid(state);
            RestoreTouches(state);
            _lastPass = _job.Plan.CurrentPass;
            UnitCommitCount = 0;
        }

        private void CaptureClaims(LandscapeJobState state)
        {
            int count = 0;
            for (int i = 0; i < _claims.Count; i++)
            {
                if (_claims[i].Unit >= 0)
                {
                    count++;
                }
            }

            state.claimWorkers = new long[count];
            state.claimUnits = new int[count];
            state.claimProgress = new float[count];
            state.claimNoiseAccumulator = new float[count];
            state.claimNoisePulse = new bool[count];
            int cursor = 0;
            for (int i = 0; i < _claims.Count; i++)
            {
                Claim claim = _claims[i];
                if (claim.Unit < 0)
                {
                    continue;
                }

                state.claimWorkers[cursor] = claim.WorkerId;
                state.claimUnits[cursor] = claim.Unit;
                state.claimProgress[cursor] = claim.ProgressGameMinutes;
                state.claimNoiseAccumulator[cursor] = claim.NoiseAccumulator;
                state.claimNoisePulse[cursor] = claim.NoisePulsed;
                cursor++;
            }
        }

        private void RestoreClaims(LandscapeJobState state)
        {
            _claims.Clear();
            for (int i = 0; i < _unitOwner.Length; i++)
            {
                _unitOwner[i] = -1;
            }

            if (state.claimWorkers == null || state.claimUnits == null)
            {
                return;
            }

            int count = Math.Min(state.claimWorkers.Length, state.claimUnits.Length);
            for (int i = 0; i < count; i++)
            {
                int unit = state.claimUnits[i];
                if (unit < 0 || unit >= _job.Plan.UnitCount || _job.Plan.IsDone(unit))
                {
                    continue;
                }

                var claim = new Claim
                {
                    WorkerId = state.claimWorkers[i],
                    Unit = unit,
                    ProgressGameMinutes = state.claimProgress != null && i < state.claimProgress.Length
                        ? state.claimProgress[i]
                        : 0f,
                    NoiseAccumulator = state.claimNoiseAccumulator != null &&
                                       i < state.claimNoiseAccumulator.Length
                        ? state.claimNoiseAccumulator[i]
                        : 0f,
                    NoisePulsed = state.claimNoisePulse != null && i < state.claimNoisePulse.Length &&
                                  state.claimNoisePulse[i],
                };
                _claims.Add(claim);
                _unitOwner[unit] = _claims.Count - 1;
            }
        }

        private void CaptureDirtPaid(LandscapeJobState state)
        {
            state.unitDirtPaid = new bool[_unitDirtPaid.Length];
            Array.Copy(_unitDirtPaid, state.unitDirtPaid, _unitDirtPaid.Length);
        }

        private void RestoreDirtPaid(LandscapeJobState state)
        {
            if (state.unitDirtPaid == null)
            {
                return;
            }

            int count = Math.Min(_unitDirtPaid.Length, state.unitDirtPaid.Length);
            Array.Copy(state.unitDirtPaid, _unitDirtPaid, count);
        }

        private void CaptureTouches(LandscapeJobState state)
        {
            int used = 0;
            for (int i = 0; i < _jobTouchCount; i++)
            {
                if (_jobTouch[i].Used)
                {
                    used++;
                }
            }

            state.touchedTileX = new int[used];
            state.touchedTileZ = new int[used];
            float minOld = float.MaxValue;
            float maxOld = float.MinValue;
            float minNew = float.MaxValue;
            float maxNew = float.MinValue;
            int cursor = 0;
            for (int i = 0; i < _jobTouchCount; i++)
            {
                TileTouch touch = _jobTouch[i];
                if (!touch.Used)
                {
                    continue;
                }

                state.touchedTileX[cursor] = touch.TileX;
                state.touchedTileZ[cursor] = touch.TileZ;
                cursor++;
                minOld = Math.Min(minOld, touch.MinOldY);
                maxOld = Math.Max(maxOld, touch.MaxOldY);
                minNew = Math.Min(minNew, touch.MinNewY);
                maxNew = Math.Max(maxNew, touch.MaxNewY);
            }

            state.jobMinOldY = used > 0 ? minOld : 0f;
            state.jobMaxOldY = used > 0 ? maxOld : 0f;
            state.jobMinNewY = used > 0 ? minNew : 0f;
            state.jobMaxNewY = used > 0 ? maxNew : 0f;
        }

        private void RestoreTouches(LandscapeJobState state)
        {
            _jobTouchCount = 0;
            _passTouchCount = 0;
            if (state.touchedTileX == null || state.touchedTileZ == null)
            {
                return;
            }

            int count = Math.Min(state.touchedTileX.Length, state.touchedTileZ.Length);
            for (int i = 0; i < count; i++)
            {
                int tileX = state.touchedTileX[i];
                int tileZ = state.touchedTileZ[i];
                float tileMinX = tileX * LandscapeConstants.TileSizeMeters;
                float tileMinZ = tileZ * LandscapeConstants.TileSizeMeters;
                float tileMaxX = tileMinX + LandscapeConstants.TileSizeMeters;
                float tileMaxZ = tileMinZ + LandscapeConstants.TileSizeMeters;
                float planMinX = WorldSampleGrid.MetresFromSample(_job.Plan.OriginX);
                float planMinZ = WorldSampleGrid.MetresFromSample(_job.Plan.OriginZ);
                float planMaxX = WorldSampleGrid.MetresFromSample(_job.Plan.OriginX + _job.Plan.Width);
                float planMaxZ = WorldSampleGrid.MetresFromSample(_job.Plan.OriginZ + _job.Plan.Height);
                var touch = new TileTouch
                {
                    Used = true,
                    TileX = tileX,
                    TileZ = tileZ,
                    MinX = Math.Max(tileMinX, planMinX),
                    MinZ = Math.Max(tileMinZ, planMinZ),
                    MaxX = Math.Min(tileMaxX, planMaxX),
                    MaxZ = Math.Min(tileMaxZ, planMaxZ),
                    MinOldY = state.jobMinOldY,
                    MaxOldY = state.jobMaxOldY,
                    MinNewY = state.jobMinNewY,
                    MaxNewY = state.jobMaxNewY,
                };
                if (_jobTouchCount == _jobTouch.Length)
                {
                    Array.Resize(ref _jobTouch, _jobTouch.Length * 2);
                }

                _jobTouch[_jobTouchCount++] = touch;
            }
        }
    }
}
