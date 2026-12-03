// Checks both grass rings at fixed world positions as graded turf is streamed, disturbed and restored.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        private bool CheckGroundLifecycle()
        {
            if (_scene?.Terrain == null) return false;
            var map = new GodotTerrainContactMap();
            var probe = new GodotTerrainGrassSystem { _scene = _scene, _terrainTiles = map,
                _lastGuardCenter = Vector2.Zero, _lastRingCenter = Vector2.Zero };
            map.GroundChanged += probe.OnGroundChanged;
            try
            {
                const int side = (int)(GodotTerrainAndWaterBuilder.TileM / GodotTerrainAndWaterBuilder.StepM) + 1;
                var vertices = new Vector3[side * side];
                var normals = new Vector3[vertices.Length];
                var up = new Vector3(-0.25f, 1f, 0f).Normalized();
                Array.Fill(normals, up);
                for (var i = 0; i < vertices.Length; i++)
                    vertices[i].Y = 10f + (i % side) * GodotTerrainAndWaterBuilder.StepM * 0.25f;
                bool absent = !probe.ProbeGrassCell(true).Eligible;
                map.RememberTile(0, 0, vertices, normals);
                var hero = probe.ProbeGrassCell(true);
                var meadow = probe.ProbeGrassCell(false);
                bool rooted = ProbeFitsSlope(hero, up) && ProbeFitsSlope(meadow, up);

                var chunk = new GodotEditableTerrainChunk(0, 0);
                chunk.Initialize(map, (x, _) => x < 16f ? (8f + x * 0.25f, -2f, (byte)255) : (10f + x * 0.25f, 0f, (byte)0), map);
                map.RefreshEdit(chunk);
                bool excavated = !probe.ProbeGrassCell(true).Eligible && ProbeFitsSlope(probe.ProbeGrassCell(false), up);
                chunk.RebuildDirtyWorldRect(0, 0, 32, 32, (x, _) => x < 16f
                    ? (11f + x * 0.25f, 1f, (byte)0) : (10f + x * 0.25f, 0f, (byte)255));
                map.RefreshEdit(chunk);
                bool fillAndPaint = !probe.ProbeGrassCell(true).Eligible && !probe.ProbeGrassCell(false).Eligible;
                map.ClearEdits();
                bool restored = probe.ProbeGrassCell(true).Transform == hero.Transform && probe.ProbeGrassCell(false).Transform == meadow.Transform;
                map.ForgetTile(0, 0);
                return absent && rooted && excavated && fillAndPaint && restored && !probe.ProbeGrassCell(true).Eligible;
            }
            finally { map.Free(); }
        }

        private Placement ProbeGrassCell(bool hero)
        {
            const int x = 13, z = 12;
            var sample = RingRoot(x, z, hero ? HeroStepM : MeadowStepM, hero);
            return CachedPlacement(x, z, sample, hero);
        }

        private static bool ProbeFitsSlope(Placement cell, Vector3 up)
        {
            var p = cell.Transform.Origin;
            return cell.Eligible && Mathf.IsEqualApprox(p.Y, 10f + p.X * 0.25f)
                && cell.Transform.Basis.Y.Normalized().Dot(up) > 0.99999f;
        }
    }
}
