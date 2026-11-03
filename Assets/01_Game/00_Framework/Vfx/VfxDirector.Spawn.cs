// Spawn partial: resolves definitions, enforces frustum/budget admission and writes impacts.
using UnityEngine;
using Zombera.Core;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        public bool PlayImpact(in VfxImpact impact)
        {
            EnsureFrame();
            var surface = _surfaces.Resolve(in impact, out var point, out var normal);
            var row = _matrix.Get(surface, impact.Class);
            var normalForRotation = normal.sqrMagnitude > 0.0001f ? normal : Vector3.up;
            var rotation = Quaternion.FromToRotation(Vector3.up, normalForRotation);

            var played = false;
            if (row.HasEffect)
            {
                var scale = impact.Strength01 * row.Scale;
                played = SpawnOneShot(row.Effect, point, rotation, impact.Priority, scale, out _);
            }

            if (row.HasDecal && _decals != null)
            {
                var size = Mathf.Clamp(0.18f + 0.22f * impact.Strength01, 0.12f, 0.6f);
                _decals.Write(point, normalForRotation, size);
            }

            var sink = VfxService.SoundSink;
            if (sink != null && row.HasCue) sink.PlayImpactSound(row.SfxCue, point);
            return played;
        }

        public bool PlayOneShot(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            float scale)
        {
            EnsureFrame();
            return SpawnOneShot(key, position, rotation, priority, scale, out _);
        }

        public VfxHandle Acquire(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            IVfxGrantListener listener)
        {
            EnsureFrame();
            var definition = ResolveDefinition(key, position, out var band);
            if (definition == null) return default;

            var handle = _handleTable.Allocate();
            if (!handle.IsValid) return default;

            var slot = handle.Slot;
            var distance = CameraDistance(position);
            var fill = definition.ScreenFill(distance);
            var eligible = band != VfxLodBand.Cull
                           && !(definition.Category == VfxCategory.Ambient
                                && VfxQualityState.QualityTier == 0);
            if (!_budget.Register(slot, definition.Category, priority, fill, distance, false, eligible))
            {
                _handleTable.Free(handle);
                return default;
            }

            _liveHandles[slot] = handle;
            _slotKeys[slot] = key;
            _slotDefinitions[slot] = definition;
            _slotPriorities[slot] = priority;
            _slotListeners[slot] = listener;
            _slotGrants[slot] = VfxGrant.None;
            _slotBands[slot] = band;
            _slotInstances[slot] = null;
            _slotPositions[slot] = position;
            _slotRotations[slot] = rotation;
            _slotScales[slot] = 1f;
            _cameraDistances[slot] = distance;
            _slotLongLived[slot] = true;

            ApplyBudget();
            if (listener != null && (_slotGrants[slot] & VfxGrant.Visual) == 0)
                listener.OnVfxGrantChanged(handle, VfxGrant.None);
            return handle;
        }

        private bool SpawnOneShot(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            float scale,
            out VfxHandle handle)
        {
            handle = default;
            var definition = ResolveDefinition(key, position, out var band);
            if (definition == null || band == VfxLodBand.Cull) return false;
            if (priority < VfxPriority.ActiveCombat && !IsVisiblePoint(position, 1f)) return false;

            var allocated = _handleTable.Allocate();
            if (!allocated.IsValid) return false;

            var slot = allocated.Slot;
            var distance = CameraDistance(position);
            var fill = definition.ScreenFill(distance);
            var admission = _budget.TryAdmitAt(slot, definition.Category, priority, fill, out var evictSlot);
            if (admission == VfxAdmission.Reject)
            {
                _budgetRejects++;
                _handleTable.Free(allocated);
                return false;
            }

            if (admission == VfxAdmission.AdmitEvicting && evictSlot >= 0)
            {
                _budgetEvictions++;
                ReleaseSlot(evictSlot, true);
            }

            var instance = SpawnInstance(definition, band, position, rotation, scale);
            if (instance == null)
            {
                _budget.Unregister(slot);
                _handleTable.Free(allocated);
                return false;
            }

            FillOneShotSlot(slot, allocated, key, definition, band, position, rotation, priority, scale, distance, instance);

            if (!_expiry.Push(Time.time + instance.Lifetime, allocated))
            {
                ReleaseSlot(slot, false);
                return false;
            }

            handle = allocated;
            return true;
        }

        private void FillOneShotSlot(
            int slot,
            VfxHandle handle,
            VfxKey key,
            VfxEffectDefinition definition,
            VfxLodBand band,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            float scale,
            float distance,
            VfxInstance instance)
        {
            _liveHandles[slot] = handle;
            _slotKeys[slot] = key;
            _slotDefinitions[slot] = definition;
            _slotPriorities[slot] = priority;
            _slotListeners[slot] = null;
            _slotGrants[slot] = VfxGrant.Visual;
            _slotBands[slot] = band;
            _slotInstances[slot] = instance;
            _slotPositions[slot] = position;
            _slotRotations[slot] = rotation;
            _slotScales[slot] = scale;
            _cameraDistances[slot] = distance;
            _slotLongLived[slot] = false;
        }

        private VfxEffectDefinition ResolveDefinition(VfxKey key, Vector3 position, out VfxLodBand band)
        {
            band = VfxLodBand.Near;
            var definition = _resolver.Resolve(key, VfxLodBand.Near);
            if (definition == null) definition = _resolver.Resolve(key, VfxLodBand.Mid);
            if (definition == null) definition = _resolver.Resolve(key, VfxLodBand.Far);
            if (definition == null) return null;

            band = definition.BandFor(CameraDistance(position), VfxQualityState.QualityTier);
            band = VfxLodPolicy.ResolveAvailableBand(
                band,
                definition.HasPrefab(VfxLodBand.Near),
                definition.HasPrefab(VfxLodBand.Mid),
                definition.HasPrefab(VfxLodBand.Far));
            return definition;
        }

        public void OnFootstep(Vector3 position, Collider ground, bool zombie)
        {
            if (!WorldSessionGate.IsAllowed) return;
            if (CameraDistance(position) > 25f) return;

            var priority = zombie ? VfxPriority.WorldDressing : VfxPriority.Ambient;
            var impact = new VfxImpact(
                position,
                Vector3.up,
                ground,
                SurfaceKind.Unknown,
                ImpactClass.Footstep,
                0.5f,
                priority);
            PlayImpact(in impact);
        }

        private VfxInstance SpawnInstance(
            VfxEffectDefinition definition,
            VfxLodBand band,
            Vector3 position,
            Quaternion rotation,
            float scale)
        {
            var pool = GetPool(definition, band);
            if (pool == null) return null;

            var instance = TakeFromPool(pool);
            if (instance == null) return null;
            instance.Play(position, rotation, SafeScale(scale));
            return instance;
        }

        private static float SafeScale(float scale)
        {
            return scale > 0.01f ? scale : 0.01f;
        }
    }
}
