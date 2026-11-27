using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed partial class WorldBuilderService
    {
        private readonly List<MeshCollider> _transitWalkSurfaces = new();
        private readonly List<MeshCollider> _railWalkSurfaces = new();

        public float FerrySeaLevel => Profile?.Hydrology?.SeaLevelWorldY ?? 0f;
        internal void RegisterTransitWalkSurface(MeshCollider surface, bool railway)
        {
            _transitWalkSurfaces.Add(surface);
            if (railway)
                _railWalkSurfaces.Add(surface);
        }

        internal void UnregisterTransitWalkSurface(MeshCollider surface)
        {
            _transitWalkSurfaces.Remove(surface);
            _railWalkSurfaces.Remove(surface);
        }

        public bool HasRailWalkSurface(Bounds bounds)
        {
            foreach (var surface in _railWalkSurfaces)
                if (WalkSurfaceIntersects(surface, bounds))
                    return true;
            return false;
        }

        public void AppendTransitWalkNavSources(Bounds planarBounds, List<NavMeshBuildSource> sources)
        {
            foreach (var pier in _transitWalkSurfaces)
            {
                if (!WalkSurfaceIntersects(pier, planarBounds))
                    continue;
                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Mesh,
                    sourceObject = pier.sharedMesh,
                    transform = pier.transform.localToWorldMatrix,
                    area = 0
                });
            }
        }

        private static bool WalkSurfaceIntersects(MeshCollider surface, Bounds bounds)
        {
            if (surface == null || !surface.enabled || surface.sharedMesh == null)
                return false;
            var mesh = surface.sharedMesh.bounds;
            var center = surface.transform.localToWorldMatrix.MultiplyPoint3x4(mesh.center);
            var radius = mesh.extents.magnitude * surface.transform.lossyScale.magnitude;
            return center.x + radius >= bounds.min.x && center.x - radius <= bounds.max.x &&
                center.z + radius >= bounds.min.z && center.z - radius <= bounds.max.z;
        }
    }
}
