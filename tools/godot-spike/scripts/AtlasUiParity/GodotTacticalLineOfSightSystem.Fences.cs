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
        private void TryLoadOpaqueFences()
        {
            if (_fencesLoaded) return;
            _fencesLoaded = true;
            var scenePath = _host?.AssetPaths?.SceneJsonPath;
            if (string.IsNullOrWhiteSpace(scenePath)) return;
            var fencePath = Path.Combine(Path.GetDirectoryName(scenePath) ?? "", "placements", "placements-fences.json");
            if (!File.Exists(fencePath)) return;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(fencePath));
                if (!doc.RootElement.TryGetProperty("polylines", out var lines) || lines.ValueKind != JsonValueKind.Array) return;
                foreach (var line in lines.EnumerateArray())
                {
                    var prefab = line.TryGetProperty("prefab", out var pf) && pf.ValueKind == JsonValueKind.String ? pf.GetString() : "";
                    if (prefab.Contains("chain", StringComparison.OrdinalIgnoreCase) || prefab.Contains("low", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!line.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue;
                    bool hasPrev = false; float px = 0f, pz = 0f;
                    foreach (var pt in pts.EnumerateArray())
                    {
                        if (pt.GetArrayLength() < 3) continue;
                        float x = pt[0].GetSingle(), z = pt[2].GetSingle();
                        if (hasPrev && (x - px) * (x - px) + (z - pz) * (z - pz) > 0.04f) AddFenceSegment(new SightSegment(px, pz, x, z));
                        px = x; pz = z; hasPrev = true;
                    }
                }
            }
            catch (Exception ex) { GD.PrintErr($"[TacticalLOS] fence load skipped: {ex.Message}"); }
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
