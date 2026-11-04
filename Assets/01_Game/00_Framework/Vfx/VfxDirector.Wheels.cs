using UnityEngine;
using Zombera.Vfx;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        private VfxWheelEmitters _wheelEmitters;
        private VfxWheelKeys _wheelKeys;
        private VfxKey _wheelSnowKey;

        private void InitializeWheels()
        {
            _wheelKeys = new VfxWheelKeys(
                _keys.GetOrRegister(VfxWheelRules.DustKey),
                _keys.GetOrRegister(VfxWheelRules.SprayKey),
                _keys.GetOrRegister(VfxWheelRules.MudKey));
            _wheelSnowKey = _keys.GetOrRegister(VfxWheelRules.SnowKey);
            _wheelEmitters = new VfxWheelEmitters(
                new WheelEffectSink(this, _wheelSnowKey),
                new WheelSurfaceProbe(this),
                _wheelKeys);
        }

        /// <summary>Four-hertz wheel pass. Selection, surface re-sampling and SetRate all live here.</summary>
        private void TickWheels(float now)
        {
            if (_wheelEmitters == null) return;
            var cameraPosition = _camera != null ? _camera.transform.position : Vector3.zero;
            _wheelEmitters.Tick(now, cameraPosition, Rain, VfxService.WheelSources);
        }

        private void ResetWheels()
        {
            if (_wheelEmitters != null) _wheelEmitters.Reset();
        }

        /// <summary>VfxService-backed operations; handle liveness comes from the director's own slot table.</summary>
        private sealed class WheelEffectSink : IVfxWheelEffectSink
        {
            private readonly VfxDirector _director;
            private readonly VfxKey _snowKey;

            public WheelEffectSink(VfxDirector director, VfxKey snowKey)
            {
                _director = director;
                _snowKey = snowKey;
            }

            public VfxHandle Acquire(VfxKey key, Vector3 position, Quaternion rotation, bool player)
            {
                return VfxService.Acquire(key, position, rotation, PriorityFor(player));
            }

            public void Move(VfxHandle handle, Vector3 position, Quaternion rotation)
            {
                VfxService.Move(handle, position, rotation);
            }

            public void SetRate(VfxHandle handle, float rate01)
            {
                VfxService.SetRate(handle, rate01);
            }

            public void Release(VfxHandle handle, float fadeOutSeconds)
            {
                VfxService.Release(handle, fadeOutSeconds);
            }

            public bool IsLive(VfxHandle handle)
            {
                return _director.TryGetSlot(handle, out _);
            }

            public void PlaySplash(Vector3 position, float strength01, bool player)
            {
                var impact = new VfxImpact(
                    position,
                    Vector3.up,
                    null,
                    SurfaceKind.Water,
                    ImpactClass.Splash,
                    strength01,
                    PriorityFor(player));
                VfxService.PlayImpact(in impact);
            }

            public void PlaySnow(Vector3 position, float strength01, bool player)
            {
                var scale = strength01 > 0.25f ? strength01 : 0.25f;
                VfxService.PlayOneShot(_snowKey, position, Quaternion.identity, PriorityFor(player), scale);
            }

            private static VfxPriority PriorityFor(bool player)
            {
                return player ? VfxPriority.PlayerBase : VfxPriority.Ambient;
            }
        }

        /// <summary>Water probe first, then the vehicle's own sample, then one fallback ground raycast.</summary>
        private sealed class WheelSurfaceProbe : IVfxWheelSurfaceProbe
        {
            private const float GroundRayLength = 2f;
            private readonly VfxDirector _director;
            private readonly RaycastHit[] _hits = new RaycastHit[4];

            public WheelSurfaceProbe(VfxDirector director)
            {
                _director = director;
            }

            public SurfaceKind Resolve(IVfxWheelSource source, out Vector3 point)
            {
                point = source.RearWheelCenter;
                var water = VfxService.WaterProbe;
                if (water != null
                    && water.TrySample(point, out var surfaceHeight, out var depth)
                    && depth > VfxWheelRules.SplashDepth)
                {
                    point = new Vector3(point.x, surfaceHeight, point.z);
                    return SurfaceKind.Water;
                }

                var surface = source.GroundSurface;
                var collider = source.GroundCollider;
                if (collider == null && surface == SurfaceKind.Unknown) collider = FindGround(source, out point);

                var impact = new VfxImpact(
                    point,
                    Vector3.up,
                    collider,
                    surface,
                    ImpactClass.Wheel,
                    1f,
                    VfxPriority.Ambient);
                var kind = _director._surfaces.Resolve(in impact, out var resolvedPoint, out _);
                point = resolvedPoint;
                return kind;
            }

            private Collider FindGround(IVfxWheelSource source, out Vector3 point)
            {
                point = source.RearWheelCenter;
                var origin = point + Vector3.up * 0.5f;
                var count = Physics.RaycastNonAlloc(
                    origin,
                    Vector3.down,
                    _hits,
                    GroundRayLength,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);
                for (var i = 0; i < count; i++)
                {
                    var hit = _hits[i];
                    if (hit.collider == null) continue;
                    var root = source.SourceTransform;
                    if (root != null && hit.collider.transform.IsChildOf(root)) continue;
                    point = hit.point;
                    return hit.collider;
                }

                return null;
            }
        }
    }
}
