// Exercises the streamed standing and cut batches on both sides of the near-grass handoff.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        private bool CheckCutHandoff(Vector2 originalFocus)
        {
            foreach (var pair in _visibleTufts)
            {
                if ((pair.Value.Batch & 2) == 0)
                    return CheckCutHandoffCell(pair.Key, pair.Value.Transform.Origin, originalFocus);
            }
            return false;
        }

        private bool CheckCutHandoffCell(long key, Vector3 root, Vector2 originalFocus)
        {
            var rootXZ = new Vector2(root.X, root.Z);
            var overlap = rootXZ + Vector2.Right * ((UnderstoryStart + UnderstoryEnd) * 0.5f);
            var savedCuts = new HashSet<long>(_cutMeadowCells);
            try
            {
                RebuildAllRings(overlap);
                if (!_visibleTufts.ContainsKey(key) || !HeroBufferContains(root)) return false;
                CutStandingCell(key);
                RebuildAllRings(overlap);
                bool stubble = _visibleTufts.TryGetValue(key, out var tuft) && (tuft.Batch & 2) != 0 && !HeroBufferContains(root);
                RebuildAllRings(rootXZ + Vector2.Right * (WaysideOuterRadius + 1f));
                return stubble && !_visibleTufts.ContainsKey(key) && !HeroBufferContains(root);
            }
            finally
            {
                _cutCells.Remove(key);
                _cutMeadowCells.Clear();
                _cutMeadowCells.UnionWith(savedCuts);
                RebuildAllRings(originalFocus);
            }
        }

        private bool HeroBufferContains(Vector3 root)
        {
            for (int i = 0; i < ActiveHeroInstances; i++)
            {
                int offset = i * RingStride;
                if (_heroBuffer[offset + 3] == root.X && _heroBuffer[offset + 11] == root.Z) return true;
            }
            return false;
        }
    }
}
