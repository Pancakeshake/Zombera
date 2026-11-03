#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using Unity.Profiling;
using UnityEngine;

namespace Zombera.Vfx.Runtime.Dev
{
    public sealed partial class VfxStressDriver
    {
        private IEnumerator RunProbe()
        {
            var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc");
            try
            {
                for (var i = 0; i < ControlFrames; i++)
                {
                    _controlAlloc[i] = recorder.LastValue;
                    yield return null;
                }

                try { AcquireHandles(); }
                catch { _exceptions++; }

                for (var i = 0; i < WarmupFrames; i++)
                {
                    try { RunCalls(i, false); }
                    catch { _exceptions++; }
                    try { CaptureDiagnostics(); }
                    catch { _exceptions++; }
                    yield return null;
                }

                var tickAllocStart = VfxDirector.DevTickAllocBytes;
                var poolGrowthStart = VfxDirector.DevPoolGrowths;

                for (var i = 0; i < StressFrames; i++)
                {
                    try { RunCalls(i, true); }
                    catch { _exceptions++; }
                    try { CaptureDiagnostics(); }
                    catch { _exceptions++; }
                    _stressAlloc[i] = recorder.LastValue;
                    yield return null;
                }

                _tickAllocBytes = VfxDirector.DevTickAllocBytes - tickAllocStart;
                _poolGrowths = VfxDirector.DevPoolGrowths - poolGrowthStart;
            }
            finally
            {
                recorder.Dispose();
                Finish();
            }
        }

        private void AcquireHandles()
        {
            _keys[0] = VfxService.Key("impact.bullet.concrete");
            _keys[1] = VfxService.Key("impact.bullet.metal");
            _camera = Camera.main;
            var origin = _camera != null ? _camera.transform.position : Vector3.zero;
            var forward = _camera != null ? _camera.transform.forward : Vector3.forward;
            var right = _camera != null ? _camera.transform.right : Vector3.right;
            for (var i = 0; i < HandleCount; i++)
            {
                _handles[i] = VfxService.Acquire(
                    _keys[i & 1],
                    HandlePathPosition(origin, forward, right, 0f, i),
                    Quaternion.identity,
                    VfxPriority.PlayerBase,
                    this);
            }

            for (var i = 0; i < HandleCount; i++)
            {
                if (_handles[i].IsValid) VfxService.RequestLight(_handles[i], VfxPriority.PlayerBase);
            }
        }

        private static Vector3 HandlePathPosition(
            Vector3 origin,
            Vector3 forward,
            Vector3 right,
            float path01,
            int index)
        {
            var lateral = (index - 3.5f) * 0.7f;
            var distance = 5f + path01 * 195f;
            return origin + forward * distance + right * lateral + Vector3.up * 0.05f;
        }

        private void RunCalls(int pathFrame, bool measure)
        {
            var camera = _camera;
            if (camera == null)
            {
                camera = Camera.main;
                _camera = camera;
            }

            if (camera == null) return;

            var cameraTransform = camera.transform;
            var origin = cameraTransform.position;
            var forward = cameraTransform.forward;
            var right = cameraTransform.right;
            var before = measure ? GC.GetAllocatedBytesForCurrentThread() : 0L;
            var calls = measure ? 4 + (pathFrame < 20 ? 1 : 0) : 4;

            for (var call = 0; call < calls; call++)
            {
                var surface = _surfaces[_callIndex % _surfaces.Length];
                var distance = 5f + (_callIndex % 8) * 5f;
                var lateral = ((_callIndex % 5) - 2) * 0.35f;
                var point = origin + forward * distance + right * lateral;
                var impact = new VfxImpact(
                    point,
                    -forward,
                    null,
                    surface,
                    ImpactClass.Bullet,
                    1f,
                    VfxPriority.ActiveCombat);
                VfxService.PlayImpact(in impact);
                VfxService.PlayOneShot(_keys[_callIndex & 1], point, Quaternion.identity, VfxPriority.ActiveCombat, 1f);
                _callIndex++;
            }

            var path01 = Mathf.PingPong(pathFrame / 60f, 1f);
            for (var i = 0; i < HandleCount; i++)
            {
                var position = HandlePathPosition(origin, forward, right, path01, i);
                VfxService.Move(_handles[i], position, Quaternion.identity);
            }

            if (measure) _callAlloc += GC.GetAllocatedBytesForCurrentThread() - before;
        }

        private void CaptureDiagnostics()
        {
            if (!VfxDirector.TryGetDiagnostics(out var diagnostics)) return;
            if (diagnostics.LightsGranted > _maxLights) _maxLights = diagnostics.LightsGranted;
            VfxDirector.CopyCategoryActive(_categoryScratch);
            for (var i = 0; i < _categoryMax.Length; i++)
            {
                if (_categoryScratch[i] > _categoryMax[i]) _categoryMax[i] = _categoryScratch[i];
            }
        }
    }
}
#endif
