// GodotTacticalLineOfSightSystem.Fences.cs — Spatial-hashed opaque fence sight-blocker loader
// for GodotTacticalLineOfSightSystem (loads privacy/wall fences from placements-fences.json).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike.AtlasUiParity
{
    public sealed partial class GodotTacticalLineOfSightSystem
    {
        private StreetFenceLayout _sightFences;
        private void TryLoadOpaqueFences()
        {
            var layout=StreetFenceLayout.For(_scene?.Buildings);
            if (ReferenceEquals(layout,_sightFences)) return;
            _sightFences=layout;
            _allFences.Clear(); _fenceGrid.Clear();
            _lastCacheCenter=new Vector2(float.NaN,float.NaN);
            if (layout == null) return;
            foreach (var span in layout.Spans)
                if (span.Opaque) AddFenceSegment(new SightSegment(span.A.X,span.A.Y,span.B.X,span.B.Y));
        }

        private void AddFenceSegment(SightSegment seg)
        {
            var idx = _allFences.Count;
            _allFences.Add(seg);
            var minX = (int)MathF.Floor(MathF.Min(seg.Ax, seg.Bx) / 32f);
            var maxX = (int)MathF.Floor(MathF.Max(seg.Ax, seg.Bx) / 32f);
            var minZ = (int)MathF.Floor(MathF.Min(seg.Az, seg.Bz) / 32f);
            var maxZ = (int)MathF.Floor(MathF.Max(seg.Az, seg.Bz) / 32f);
            for (var gz = minZ; gz <= maxZ; gz++)
                for (var gx = minX; gx <= maxX; gx++)
                {
                    var key = ((long)gx << 32) | (uint)gz;
                    if (!_fenceGrid.TryGetValue(key, out var list)) { list = new List<int>(8); _fenceGrid[key] = list; }
                    list.Add(idx);
                }
        }

        private void CollectNearbyFences(Vector2 center, float radiusM)
        {
            if (_allFences.Count == 0) return;
            _seenFenceScratch.Clear();
            var minX = (int)MathF.Floor((center.X - radiusM) / 32f);
            var maxX = (int)MathF.Floor((center.X + radiusM) / 32f);
            var minZ = (int)MathF.Floor((center.Y - radiusM) / 32f);
            var maxZ = (int)MathF.Floor((center.Y + radiusM) / 32f);
            for (var gz = minZ; gz <= maxZ; gz++)
                for (var gx = minX; gx <= maxX; gx++)
                {
                    if (!_fenceGrid.TryGetValue(((long)gx << 32) | (uint)gz, out var list)) continue;
                    for (var i = 0; i < list.Count; i++)
                        if (_seenFenceScratch.Add(list[i])) _localBlockers.Add(_allFences[list[i]]);
                }
        }
    }
}
