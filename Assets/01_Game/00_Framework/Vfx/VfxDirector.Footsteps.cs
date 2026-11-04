// Footsteps partial: surface/depth mapping, near-band gate and the movement one-shot.
using UnityEngine;
using Zombera.Core;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        public void OnFootstep(Vector3 position, Collider ground, bool zombie)
        {
            if (!WorldSessionGate.IsAllowed) return;

            var distance = CameraDistance(position);
            if (zombie && distance > 15f) return;
            if (distance > VfxLodPolicy.DefaultNearDistance) return;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Accepted near-band requests are the listener's proof even when the surface has no key (e.g. concrete).
            _devFootstepsPlayed++;
#endif
            var surface = ResolveFootstepSurface(position, ground, out var waterDepth);
            // The ripple is pushed before the key lookup so a missing splash key still leaves a ring on the water.
            if (surface == SurfaceKind.Water)
                _ripples.Push(position, Time.time, VfxRippleRules.FootstepStrength(zombie));
            var keyId = VfxFootstepRules.KeyFor(surface, waterDepth);
            if (string.IsNullOrEmpty(keyId)) return;

            var key = _keys.GetOrRegister(keyId);
            var definition = ResolveDefinition(key, position, out _);
            if (definition == null || distance > definition.NearDistance) return;

            var priority = zombie ? VfxPriority.Ambient : VfxPriority.ActiveCombat;
            PlayOneShot(key, position, Quaternion.identity, priority, 1f);
        }

        private SurfaceKind ResolveFootstepSurface(Vector3 position, Collider ground, out float waterDepth)
        {
            waterDepth = 0f;
            var probe = VfxService.WaterProbe;
            if (probe != null && probe.TrySample(position, out _, out waterDepth)
                && waterDepth >= VfxFootstepRules.SplashDepth)
            {
                return SurfaceKind.Water;
            }

            var impact = new VfxImpact(
                position,
                Vector3.up,
                ground,
                SurfaceKind.Unknown,
                ImpactClass.Splash,
                1f,
                VfxPriority.Ambient);
            return _surfaces.Resolve(in impact, out _, out _);
        }
    }
}
