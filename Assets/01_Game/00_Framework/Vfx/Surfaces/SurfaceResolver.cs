using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Resolves a surface in the exact §3.5 order: explicit, water probe, marker, physics material,
    ///     terrain layer, Unity layer, fallback. Rain promotes Dirt/Grass to Mud.
    /// </summary>
    public sealed class SurfaceResolver
    {
        private readonly VfxSettings _settings;
        private readonly ColliderSurfaceCache _colliders;
        private readonly TerrainSurfaceCache _terrains;

        public SurfaceResolver(
            VfxSettings settings,
            ColliderSurfaceCache colliders,
            TerrainSurfaceCache terrains)
        {
            _settings = settings;
            _colliders = colliders;
            _terrains = terrains;
        }

        public SurfaceKind Resolve(in VfxImpact impact, out Vector3 point, out Vector3 normal)
        {
            point = impact.Point;
            normal = impact.Normal;

            if (impact.Surface != SurfaceKind.Unknown) return VfxSurfaceRules.ApplyRain(impact.Surface, Rain);

            if (TryWater(in impact, out var waterPoint))
            {
                point = waterPoint;
                normal = Vector3.up;
                return SurfaceKind.Water;
            }

            var collider = impact.Collider;
            var kind = collider == null ? SurfaceKind.Unknown : ResolveCollider(collider, point);
            if (kind == SurfaceKind.Unknown && collider != null) kind = _settings.LayerKind(collider.gameObject.layer);
            if (kind == SurfaceKind.Unknown) kind = _settings.FallbackSurface;
            return VfxSurfaceRules.ApplyRain(kind, Rain);
        }

        private static float Rain => GameEnvironment.Rain01;

        private bool TryWater(in VfxImpact impact, out Vector3 point)
        {
            point = impact.Point;
            if (impact.Class != ImpactClass.Bullet
                && impact.Class != ImpactClass.Pellet
                && impact.Class != ImpactClass.Splash)
            {
                return false;
            }

            var probe = VfxService.WaterProbe;
            if (probe == null || !probe.TrySample(impact.Point, out var surfaceHeight, out var depth)) return false;
            if (depth <= 0f) return false;

            point = new Vector3(impact.Point.x, surfaceHeight, impact.Point.z);
            return true;
        }

        private SurfaceKind ResolveCollider(Collider collider, Vector3 point)
        {
            var id = collider.GetInstanceID();
            if (_colliders.TryGet(id, out var cached)) return cached;

            var kind = SurfaceKind.Unknown;
            var marker = collider.GetComponentInParent<SurfaceMarker>();
            if (marker != null) kind = marker.Kind;
            else kind = ResolveMaterialName(collider);

            if (kind == SurfaceKind.Unknown && collider.sharedMaterial != null)
                kind = VfxSurfaceRules.PhysicsMaterialToKind(collider.sharedMaterial.name);

            if (kind == SurfaceKind.Unknown && collider is TerrainCollider terrainCollider)
            {
                var terrain = terrainCollider.GetComponent<Terrain>();
                kind = _terrains.Sample(terrain, point);
            }

            _colliders.Set(id, kind);
            return kind;
        }

        private static SurfaceKind ResolveMaterialName(Collider collider)
        {
            var renderer = collider.GetComponentInParent<Renderer>();
            if (renderer == null || renderer.sharedMaterial == null) return SurfaceKind.Unknown;
            return VfxMaterialNameRules.Match(renderer.sharedMaterial.name);
        }
    }
}
