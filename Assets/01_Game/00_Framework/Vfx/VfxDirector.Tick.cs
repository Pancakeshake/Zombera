// Tick partial: frame cache, 4 Hz budget/LOD tick, round-robin re-banding and LateUpdate expiry.
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            using (new DevTickScope(this))
#endif
            {
                StepUpdate(Time.unscaledTime, Time.frameCount);
            }
        }

        private void LateUpdate()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            using (new DevTickScope(this))
#endif
            {
                StepLate(Time.time, Time.frameCount);
            }
        }

        /// <summary>Runs the Update body with a caller-supplied clock and frame number.</summary>
        private void StepUpdate(float now, int frame)
        {
            EnsureFrame(frame, now);
            if (now >= _nextTick)
            {
                _nextTick = now + 0.25f;
                if (CheckSession())
                {
                    TickDustMotes();
                    ApplyBudget();
                    TickLod();
                    TickWheels(now);
                    PurgeTerrainIfDue(now);
                }
            }

            var rain = Rain;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // The override belongs to the ripple path only. The surface resolver keeps reading GameEnvironment so a
            // dev rain setting can never change which footstep or impact effect a surface resolves to.
            if (_devRainOverride >= 0f) rain = _devRainOverride;
#endif
            RippleGlobals.Apply(_ripples, rain, VfxQualityState.QualityTier, Time.time);
        }

        /// <summary>Runs the LateUpdate body with a caller-supplied clock and frame number.</summary>
        private void StepLate(float now, int frame)
        {
            EnsureFrame(frame, now);
            ReleaseExpiredLights(now);
            PopExpired(now);
            DrainFades(now);
        }

        private void EnsureFrame()
        {
            EnsureFrame(Time.frameCount, Time.unscaledTime);
        }

        private void EnsureFrame(int frame, float now)
        {
            if (_frame == frame) return;

            _frame = frame;
            _budget.BeginFrame(frame);
            RefreshCameraAndPlanes(now);
        }

        private void RefreshCameraAndPlanes(float now)
        {
            if (now >= _cameraRefreshAt)
            {
                _camera = Camera.main;
                _cameraRefreshAt = now + 1f;
            }

            if (_camera != null) GeometryUtility.CalculateFrustumPlanes(_camera, _planes);
        }

        private bool IsVisiblePoint(Vector3 point, float radius)
        {
            if (_camera == null) return true;

            for (var i = 0; i < _planes.Length; i++)
            {
                if (_planes[i].GetDistanceToPoint(point) < -radius) return false;
            }

            return true;
        }

        private void ApplyBudget()
        {
            var count = _budget.Rebalance(_cameraDistances, _changes, _changes.Length);
            ProcessGrantChanges(count);
        }

        private void TickLod()
        {
            var processed = 0;
            var checkedSlots = 0;
            while (processed < 32 && checkedSlots < _handleTable.Capacity)
            {
                var slot = _lodCursor;
                _lodCursor++;
                if (_lodCursor >= _handleTable.Capacity) _lodCursor = 0;
                checkedSlots++;

                if (!_slotLongLived[slot] || !_liveHandles[slot].IsValid) continue;
                processed++;
                UpdateSlotLod(slot);
            }
        }

        private void UpdateSlotLod(int slot)
        {
            var definition = _slotDefinitions[slot];
            if (definition == null) return;

            var position = _slotPositions[slot];
            var distance = RefreshSlotScreenFill(slot, position);
            var current = _slotBands[slot];
            var wanted = definition.BandFor(distance, current, VfxQualityState.QualityTier);
            var next = VfxLodPolicy.ResolveAvailableBand(
                wanted,
                definition.HasPrefab(VfxLodBand.Near),
                definition.HasPrefab(VfxLodBand.Mid),
                definition.HasPrefab(VfxLodBand.Far));
            var eligible = next != VfxLodBand.Cull
                           && !(definition.Category == VfxCategory.Ambient
                                && VfxQualityState.QualityTier == 0);
            var eligibilityChanged = _budget.SetVisualEligible(slot, eligible);

            if (next == current)
            {
                if (eligibilityChanged) ApplyBudget();
                else if (eligible) EnsureInstance(slot);
                return;
            }

            _slotBands[slot] = next;
            if (next == VfxLodBand.Cull || !eligible)
            {
                FadeOutInstance(slot, 0.3f);
                if (eligibilityChanged) ApplyBudget();
                return;
            }

            var pool = GetPool(definition, next, VariantFor(definition, next, slot));
            if (pool == null) return;

            var replacement = TakeFromPool(pool);
            if (replacement == null)
            {
                _largeNear.Release(slot);
                return;
            }

            replacement.Play(
                position,
                _slotRotations[slot],
                _slotScales[slot],
                VfxStrippedRules.DistortionAllowed(next, VfxQualityState.HeatHazeEnabled));
            var previous = _slotInstances[slot];
            _slotInstances[slot] = replacement;
            ScheduleFade(previous, 0.3f);
            if (eligibilityChanged) ApplyBudget();
        }

        private void EnsureInstance(int slot)
        {
            if (_slotInstances[slot] != null) return;
            if ((_slotGrants[slot] & VfxGrant.Visual) == 0) return;

            var definition = _slotDefinitions[slot];
            if (definition == null) return;
            var band = _slotBands[slot];
            if (band == VfxLodBand.Cull) return;

            var instance = SpawnInstance(definition, band, slot, _slotPositions[slot], _slotRotations[slot], _slotScales[slot]);
            if (instance != null) _slotInstances[slot] = instance;
            else _largeNear.Release(slot);
        }

        private void PopExpired(float now)
        {
            while (_expiry.TryPopExpired(now, out var handle))
            {
                if (!_handleTable.IsLive(handle)) continue;
                var slot = handle.Slot;
                if (slot < 0 || slot >= _handleTable.Capacity) continue;
                if (_slotLongLived[slot]) continue;
                ReleaseSlot(slot, false);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private int _devFrame;
        private float _devNow = float.NegativeInfinity;

        /// <summary>
        ///     Runs the Update and LateUpdate bodies on a simulated clock. The dev frame counter advances once per
        ///     call so per-frame admission caps reset exactly as they would on a real frame. False without a director.
        ///     A probe that restarts its clock (for example at Time.unscaledTime after the allocation loop parked the
        ///     simulated clock far in the future) re-anchors the 4 Hz tick and camera refresh to the new domain.
        /// </summary>
        public static bool DevStep(float now)
        {
            var director = _instance;
            if (director == null) return false;
            if (Dev.VfxDevClock.IsBackwards(now, director._devNow))
            {
                director._nextTick = Dev.VfxDevClock.Reanchor(now, director._devNow, director._nextTick);
                director._cameraRefreshAt = now;
            }

            director._devNow = now;
            if (director._devFrame < Time.frameCount) director._devFrame = Time.frameCount;
            director._devFrame++;
            director.StepUpdate(now, director._devFrame);
            director.StepLate(now, director._devFrame);
            return true;
        }
#endif
    }
}
