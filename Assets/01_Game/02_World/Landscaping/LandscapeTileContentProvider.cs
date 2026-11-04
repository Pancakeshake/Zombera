// Adapts LandscapeTileRegistry to the streaming NavMesh's per-tile content contract.
// Both methods are called from the NavMesh tile pipeline, so they only touch the
// registry and a reused list - never the NavMesh, terrain or a scene search.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.NavMeshRegions;

namespace Zombera.World.Landscaping
{
    public sealed class LandscapeTileContentProvider : INavMeshTileContentProvider
    {
        private readonly LandscapeTileRegistry _registry;
        private readonly List<WorldAabb> _regions = new(8);

        public LandscapeTileContentProvider(LandscapeTileRegistry registry)
        {
            _registry = registry;
        }

        public bool IsTileContentFinal(Rect tileWorldRectXZ)
        {
            LandscapeTileMapping.FromRect(tileWorldRectXZ.xMin, tileWorldRectXZ.yMin,
                                          tileWorldRectXZ.width, tileWorldRectXZ.height,
                                          out int tileX, out int tileZ);
            return _registry.IsTileContentFinal(tileX, tileZ);
        }

        public void CopyDirtyRegions(Rect tileWorldRectXZ, List<Bounds> into)
        {
            if (into == null)
            {
                return;
            }

            LandscapeTileMapping.FromRect(tileWorldRectXZ.xMin, tileWorldRectXZ.yMin,
                                          tileWorldRectXZ.width, tileWorldRectXZ.height,
                                          out int tileX, out int tileZ);
            _regions.Clear();
            _registry.CopyDirtyRegions(tileX, tileZ, _regions);
            for (int i = 0; i < _regions.Count; i++)
            {
                WorldAabb region = _regions[i];
                into.Add(new Bounds(
                    new Vector3((region.MinX + region.MaxX) * 0.5f,
                                (region.MinY + region.MaxY) * 0.5f,
                                (region.MinZ + region.MaxZ) * 0.5f),
                    new Vector3(region.Width, region.Height, region.Depth)));
            }
        }
    }
}
