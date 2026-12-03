// Only terrain tiles touched by a road or railway bore test its actual swept clearance.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        private readonly Dictionary<Vector2I, List<int>> _tunnelTiles = new();
        partial void AppendRailMouths(List<RoadCrossing> bores);

        internal void BindTunnelProfiles(ShaderMaterial material)
        {
            var bores = new List<RoadCrossing>(RoadTunnels);
            bores.AddRange(_openCuts);
            AppendRailMouths(bores);
            if (bores.Count == 0) return;
            _tunnelTiles.Clear();
            using var profiles = Image.CreateEmpty(2, bores.Count, false, Image.Format.Rgbaf);
            for (int i = 0; i < bores.Count; i++)
            {
                var s = bores[i];
                // Carry the open excavation under the spandrel so soil meets the back of the visible face.
                if (s.IsApproach)
                {
                    float depth = 0.5f * (GodotCrossingMesh.HeadwallFront + GodotCrossingMesh.HeadwallBack);
                    s = s with { A = s.A + (s.A - s.B) * (depth / s.Start.DistanceTo(s.End)) };
                }
                float half = s.Width * 0.5f + (s.IsApproach ? GodotCrossingMesh.CutEdge : 0f);
                float ceiling = s.IsApproach ? -1f : GodotCrossingMesh.Spring + GodotCrossingMesh.Vault;
                profiles.SetPixel(0, i, new Color(s.A.X, s.A.Y, s.A.Z, half));
                profiles.SetPixel(1, i, new Color(s.B.X, s.B.Y, s.B.Z, ceiling));
                IndexBore(s, i);
            }
            material.SetShaderParameter("road_bores", ImageTexture.CreateFromImage(profiles));
            BindTunnelTiles(material);
        }

        private void IndexBore(RoadCrossing span, int index)
        {
            float cell = GodotTerrainAndWaterBuilder.TileM;
            int steps = Math.Max(1, Mathf.CeilToInt(span.Start.DistanceTo(span.End) / (cell * 0.5f)));
            Vector2 previous = span.Start;
            for (int i = 1; i <= steps; i++)
            {
                var next = span.Start.Lerp(span.End, i / (float)steps);
                var area = new Rect2(previous, next - previous).Abs().Grow(span.Width * 0.5f + 1f);
                AddBoreTiles(BoreCell(area.Position), BoreCell(area.End), index);
                previous = next;
            }
        }

        private void AddBoreTiles(Vector2I lo, Vector2I hi, int index)
        {
            for (int z = lo.Y; z <= hi.Y; z++)
                for (int x = lo.X; x <= hi.X; x++)
                {
                    var key = new Vector2I(x, z);
                    if (!_tunnelTiles.TryGetValue(key, out var list)) _tunnelTiles[key] = list = new();
                    if (list.Count == 0 || list[^1] != index) list.Add(index);
                }
        }

        private static Vector2I BoreCell(Vector2 p) => (Vector2I)(p / GodotTerrainAndWaterBuilder.TileM).Floor();

        private void BindTunnelTiles(ShaderMaterial material)
        {
            Vector2I lo = new(int.MaxValue, int.MaxValue), hi = new(int.MinValue, int.MinValue);
            int slots = 1;
            foreach (var (tile, indices) in _tunnelTiles)
            {
                lo = lo.Min(tile); hi = hi.Max(tile);
                slots = Math.Max(slots, indices.Count + 1);
            }
            using var lookup = Image.CreateEmpty((hi.X - lo.X + 1) * slots, hi.Y - lo.Y + 1, false, Image.Format.Rf);
            lookup.Fill(Colors.Black);
            foreach (var (tile, indices) in _tunnelTiles)
            {
                int x = (tile.X - lo.X) * slots, z = tile.Y - lo.Y;
                lookup.SetPixel(x, z, new Color(indices.Count, 0, 0));
                for (int i = 0; i < indices.Count; i++) lookup.SetPixel(x + i + 1, z, new Color(indices[i], 0, 0));
            }
            material.SetShaderParameter("bore_tiles", ImageTexture.CreateFromImage(lookup));
            material.SetShaderParameter("bore_grid", new Vector4(lo.X, lo.Y, slots, 1f / GodotTerrainAndWaterBuilder.TileM));
        }

        internal void MarkTunnelTile(MeshInstance3D node, Rect2 tile)
        {
            var lo = BoreCell(tile.Position); var hi = BoreCell(tile.End - Vector2.One * 0.01f);
            for (int z = lo.Y; z <= hi.Y; z++)
                for (int x = lo.X; x <= hi.X; x++)
                {
                    if (!_tunnelTiles.ContainsKey(new Vector2I(x, z))) continue;
                    node.SetInstanceShaderParameter("has_road_bores", true);
                    return;
                }
        }
    }
}
