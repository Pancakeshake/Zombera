// Scope: F1a world fire - the stealth light share and the ignition / Big-fire noise publishing.
using System;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Core;
using Zombera.Core.Simulation;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    public sealed partial class FireDirector
    {
        private const int StealthCandidateCapacity = 128;
        private const float BigNoiseRepublishSeconds = 5f;

        private readonly FireLightCandidate[] _stealthCandidates = new FireLightCandidate[StealthCandidateCapacity];
        private readonly int[] _stealthSelected = new int[FireStealthShare.DefaultCapacity];
        private readonly FireSource[] _stealthSources = new FireSource[FireStealthShare.DefaultCapacity];
        private readonly int[] _stealthIds = new int[FireStealthShare.DefaultCapacity];

        private int _stealthRegisteredCount;

        /// <summary>Publishes one fire's ignition noise. Big fires also republish from the tick.</summary>
        internal static void PublishFireNoise(FireSource source)
        {
            if (source == null) return;

            var tuning = source.Tuning;
            if (tuning == null) return;

            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = source.transform.position,
                Radius = tuning.NoiseRadius,
                NoiseType = NoiseType.Fire,
                Source = source.gameObject,
            });
        }

        private void UpdateStealthLights()
        {
            var candidateCount = BuildStealthCandidates();
            var selectedCount = FireStealthShare.Select(
                new ReadOnlySpan<FireLightCandidate>(_stealthCandidates, 0, candidateCount),
                FireStealthShare.DefaultCapacity,
                _stealthSelected);

            var service = PerceptionService.Instance;
            if (service == null)
            {
                // The service clears its own table on world exit; nothing of ours can remain there.
                _stealthRegisteredCount = 0;
                return;
            }

            UnregisterStaleStealthLights(service, selectedCount);
            RegisterSelectedStealthLights(service, selectedCount);
        }

        private int BuildStealthCandidates()
        {
            var cameraPosition = ResolveCameraPosition();
            var count = 0;

            for (var i = 0; i < _snapshotCount; i++)
            {
                var source = _snapshot[i];
                if (source == null || source.IsStructure || !source.IsLit) continue;
                if (count >= _stealthCandidates.Length) break;

                var tuning = source.Tuning;
                if (tuning == null || tuning.LightRadius <= 0f) continue;

                var offset = source.transform.position - cameraPosition;
                _stealthCandidates[count] = new FireLightCandidate(
                    source.gameObject.GetInstanceID(),
                    false,
                    offset.sqrMagnitude);
                count++;
            }

            return count;
        }

        private void UnregisterStaleStealthLights(PerceptionService service, int selectedCount)
        {
            for (var i = _stealthRegisteredCount - 1; i >= 0; i--)
            {
                var id = _stealthIds[i];
                var source = _stealthSources[i];
                var keep = source != null && source.IsLit && !source.IsStructure && IsSelected(id, selectedCount);
                if (keep) continue;

                service.UnregisterPointLight(id);
                RemoveStealthAt(i);
            }
        }

        private void RegisterSelectedStealthLights(PerceptionService service, int selectedCount)
        {
            for (var i = 0; i < selectedCount; i++)
            {
                var id = _stealthSelected[i];
                var source = FindSourceById(id);
                if (source == null) continue;

                var tuning = source.Tuning;
                if (tuning == null) continue;

                service.RegisterPointLight(
                    id,
                    source.transform.position,
                    tuning.LightRadius,
                    tuning.LightIntensity01 * source.Intensity01);

                if (!IsStealthRegistered(id)) AddStealthRegistered(id, source);
            }
        }

        private bool IsSelected(int id, int selectedCount)
        {
            for (var i = 0; i < selectedCount; i++)
            {
                if (_stealthSelected[i] == id) return true;
            }

            return false;
        }

        /// <summary>Drops a disabled source's light immediately instead of waiting for the next tick.</summary>
        private void RemoveStealthLight(FireSource source)
        {
            var id = source.gameObject.GetInstanceID();
            for (var i = _stealthRegisteredCount - 1; i >= 0; i--)
            {
                if (_stealthIds[i] != id) continue;

                var service = PerceptionService.Instance;
                if (service != null) service.UnregisterPointLight(id);
                RemoveStealthAt(i);
            }
        }

        /// <summary>Test seam: whether this instance id currently owns a registered stealth light.</summary>
        internal bool IsStealthRegistered(int id)
        {
            for (var i = 0; i < _stealthRegisteredCount; i++)
            {
                if (_stealthIds[i] == id) return true;
            }

            return false;
        }

        private void AddStealthRegistered(int id, FireSource source)
        {
            if (_stealthRegisteredCount >= _stealthIds.Length) return;

            _stealthIds[_stealthRegisteredCount] = id;
            _stealthSources[_stealthRegisteredCount] = source;
            _stealthRegisteredCount++;
        }

        private void RemoveStealthAt(int index)
        {
            var last = _stealthRegisteredCount - 1;
            if (index != last)
            {
                _stealthIds[index] = _stealthIds[last];
                _stealthSources[index] = _stealthSources[last];
            }

            _stealthIds[last] = 0;
            _stealthSources[last] = null;
            _stealthRegisteredCount = last;
        }

        private FireSource FindSourceById(int id)
        {
            for (var i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                if (source == null) continue;
                if (source.gameObject.GetInstanceID() != id) continue;

                return source;
            }

            return null;
        }

        private void ReleaseAllStealthLights()
        {
            var service = PerceptionService.Instance;
            if (service != null)
            {
                for (var i = 0; i < _stealthRegisteredCount; i++) service.UnregisterPointLight(_stealthIds[i]);
            }

            for (var i = 0; i < _stealthIds.Length; i++)
            {
                _stealthIds[i] = 0;
                _stealthSources[i] = null;
            }

            _stealthRegisteredCount = 0;
        }

        private void TickNoiseRepublish(FireSource source)
        {
            if (source == null || !source.IsLit) return;
            if (source.Tier != FireTier.Big) return;
            if (SimulationLod.CadenceScale(source.transform.position) > 1.0001f) return;

            if (source.NextNoiseAt <= 0f)
            {
                source.NextNoiseAt = _elapsedRealSeconds + BigNoiseRepublishSeconds;
                return;
            }

            if (_elapsedRealSeconds < source.NextNoiseAt) return;

            source.NextNoiseAt = _elapsedRealSeconds + BigNoiseRepublishSeconds;
            PublishFireNoise(source);
        }
    }
}
