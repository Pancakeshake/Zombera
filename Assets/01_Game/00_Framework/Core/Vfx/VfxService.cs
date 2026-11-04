using System;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Vfx
{
    /// <summary>
    ///     Static facade for every non-UI effect. The runtime installs a <see cref="IVfxBackend" /> factory once;
    ///     calls are inert until a world session is active and a backend exists.
    /// </summary>
    public static class VfxService
    {
        private static Func<IVfxBackend> _backendFactory;
        private static IVfxBackend _backend;
        private static IImpactSoundSink _soundSink;
        private static IVfxWaterProbe _waterProbe;
        private static IFootstepListener _footstepListener;
        private static readonly VfxWheelSourceRegistry WheelRegistry = new VfxWheelSourceRegistry();

        /// <summary>Installed by <c>VfxBackendBootstrap</c>; calling it creates the director lazily.</summary>
        public static void SetBackendFactory(Func<IVfxBackend> factory)
        {
            if (factory == null || _backendFactory != null) return;
            _backendFactory = factory;
            _backend = null;
        }

        public static void SetSoundSink(IImpactSoundSink sink)
        {
            _soundSink = sink;
        }

        public static void SetWaterProbe(IVfxWaterProbe probe)
        {
            _waterProbe = probe;
        }

        public static void SetFootstepListener(IFootstepListener listener)
        {
            _footstepListener = listener;
        }

        public static IImpactSoundSink SoundSink => _soundSink;

        public static IVfxWaterProbe WaterProbe => _waterProbe;

        public static IFootstepListener FootstepListener => _footstepListener;

        /// <summary>Registered vehicles, read by the director's wheel tick. Never allocated per access.</summary>
        public static IVfxWheelSourceCollection WheelSources => WheelRegistry;

        /// <summary>Registers a vehicle's rear-wheel probe once. Idempotent and allocation-free.</summary>
        public static bool RegisterWheelSource(IVfxWheelSource source)
        {
            return WheelRegistry.Register(source);
        }

        /// <summary>Removes a vehicle's probe if it was registered; absent sources are a no-op.</summary>
        public static bool UnregisterWheelSource(IVfxWheelSource source)
        {
            return WheelRegistry.Unregister(source);
        }

        public static bool PlayImpact(in VfxImpact impact)
        {
            var backend = ResolveBackend();
            return backend != null && backend.PlayImpact(in impact);
        }

        public static bool PlayOneShot(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            float scale = 1f)
        {
            var backend = ResolveBackend();
            return backend != null && backend.PlayOneShot(key, position, rotation, priority, scale);
        }

        public static VfxHandle Acquire(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            IVfxGrantListener listener = null)
        {
            var backend = ResolveBackend();
            return backend == null ? default : backend.Acquire(key, position, rotation, priority, listener);
        }

        public static void Move(VfxHandle handle, Vector3 position, Quaternion rotation)
        {
            var backend = ResolveBackend();
            if (backend != null) backend.Move(handle, position, rotation);
        }

        public static void SetScale(VfxHandle handle, float scale)
        {
            var backend = ResolveBackend();
            if (backend != null) backend.SetScale(handle, scale);
        }

        public static void SetRate(VfxHandle handle, float rate01)
        {
            var backend = ResolveBackend();
            if (backend != null) backend.SetRate(handle, rate01);
        }

        public static void Release(VfxHandle handle, float fadeOutSeconds = 0.5f)
        {
            var backend = ResolveBackend();
            if (backend != null) backend.Release(handle, fadeOutSeconds);
        }

        public static bool IsVisible(VfxHandle handle)
        {
            var backend = ResolveBackend();
            return backend != null && backend.IsVisible(handle);
        }

        public static bool RequestLight(VfxHandle handle, VfxPriority priority)
        {
            var backend = ResolveBackend();
            return backend != null && backend.RequestLight(handle, priority);
        }

        public static bool HasLight(VfxHandle handle)
        {
            var backend = ResolveBackend();
            return backend != null && backend.HasLight(handle);
        }

        public static VfxKey Key(string id)
        {
            var backend = ResolveBackend();
            return backend == null ? default : backend.Key(id);
        }

        private static IVfxBackend ResolveBackend()
        {
            if (!WorldSessionGate.IsAllowed) return null;

            var backend = _backend;
            if (backend != null)
            {
                if (backend is UnityEngine.Object unityObject && unityObject == null) _backend = null;
                else return backend;
            }

            var factory = _backendFactory;
            if (factory == null) return null;

            backend = factory();
            _backend = backend;
            return backend;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForSubsystemRegistration()
        {
            _backendFactory = null;
            _backend = null;
            _soundSink = null;
            _waterProbe = null;
            _footstepListener = null;
            WheelRegistry.Clear();
        }
    }
}
