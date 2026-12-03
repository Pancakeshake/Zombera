// Publishes a focus-local height and shading-normal window from the triangles used by streamed and edited terrain.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class GodotTerrainContactMap : Node3D
    {
        internal GodotCoastalBluffs Bluffs { get; set; }
        private const int Side = 193, SnapM = 16;
        private const int TileM = (int)GodotTerrainAndWaterBuilder.TileM;
        private const int StepM = (int)GodotTerrainAndWaterBuilder.StepM;
        private const int TileSide = TileM / StepM + 1;
        private const int EditM = GodotEditableTerrainChunk.CellsPerSide;

        private static readonly Vector4 Missing = new(0f, 0f, 0f, -1f);
        private static readonly StringName GroundMap = "contact_ground_map", GroundBounds = "contact_ground_bounds";
        private static readonly StringName ShoreMap = "contact_shore_map", ShoreBounds = "contact_shore_bounds";
        private static readonly StringName GroundWetness = "contact_ground_wetness";
        private static ulong _activeId;
        internal GodotInlandWater Freshwater { private get; set; }
        internal GodotCoastField Coast { get; set; }

        internal bool TrySampleCoast(float x, float z, out float inlandMetres, out float exposure)
        {
            inlandMetres = float.PositiveInfinity;
            exposure = 0f;
            return Coast?.TrySample(x, z, out inlandMetres, out exposure) == true;
        }

        private readonly Dictionary<Vector2I, (Vector3[] Vertices, Vector3[] Normals)> _tiles = new();
        private readonly Dictionary<Vector2I, GodotEditableTerrainChunk> _edited = new();
        private readonly byte[] _pixels = new byte[Side * Side * 16];
        private ImageTexture _texture;
        private Vector2I _origin;
        private bool _dirty = true;
        internal event Action<Rect2?> GroundChanged;

        private static readonly StringName MeadowTurf = "contact_meadow_turf";
        private static readonly StringName SoilAlbedo = "contact_soil_albedo", SandAlbedo = "contact_sand_albedo";

        private static readonly StringName GravelAlbedo = "contact_gravel_albedo";
        internal void BindSurfaces(Texture2D shore, Vector4 bounds, Texture2D turf, Texture2D soil, Texture2D sand, Texture2D gravel)
        {
            _activeId = GetInstanceId();
            RenderingServer.GlobalShaderParameterSet(GroundBounds, Vector4.Zero);
            SetWetness(0f);
            RenderingServer.GlobalShaderParameterSet(MeadowTurf, turf);
            RenderingServer.GlobalShaderParameterSet(SoilAlbedo, soil);
            RenderingServer.GlobalShaderParameterSet(SandAlbedo, sand);
            RenderingServer.GlobalShaderParameterSet(GravelAlbedo, gravel);
            RenderingServer.GlobalShaderParameterSet(ShoreMap, shore);
            RenderingServer.GlobalShaderParameterSet(ShoreBounds, bounds);
        }

        internal static void SetWetness(float wetness) => RenderingServer.GlobalShaderParameterSet(GroundWetness, wetness);

        internal bool TrySampleTile(float x, float z, out float height) =>
            TrySampleTile(x, z, out height, out _, false);

        internal bool TrySampleTile(float x, float z, out float height, out Vector3 normal, bool includeNormal = true)
        {
            int tx = Mathf.FloorToInt(x / TileM), tz = Mathf.FloorToInt(z / TileM);
            height = 0f;
            normal = Vector3.Up;
            if (!_tiles.TryGetValue(new Vector2I(tx, tz), out var tile)) return false;
            float u = (x - tx * TileM) / StepM, v = (z - tz * TileM) / StepM;
            int ix = Math.Clamp((int)u, 0, TileSide - 2), iz = Math.Clamp((int)v, 0, TileSide - 2);
            float fx = u - ix, fz = v - iz;
            int i = iz * TileSide + ix;
            var lower = fx + fz <= 1f;
            var anchor = lower ? i : i + TileSide + 1;
            var wx = lower ? fx : 1f - fz;
            var wz = lower ? fz : 1f - fx;
            var wa = 1f - wx - wz;
            height = wa * tile.Vertices[anchor].Y + wx * tile.Vertices[i + 1].Y + wz * tile.Vertices[i + TileSide].Y;
            if (includeNormal)
                normal = (wa * tile.Normals[anchor] + wx * tile.Normals[i + 1] + wz * tile.Normals[i + TileSide]).Normalized();
            return true;
        }

        internal void RememberTile(int x, int z, Vector3[] vertices, Vector3[] normals)
        {
            var tile = new Vector2I(x, z);
            _tiles[tile] = (vertices, normals);
            RefreshEditsOnTile(tile);
            Invalidate(tile, TileM);
        }

        internal void ForgetTile(int x, int z)
        {
            var tile = new Vector2I(x, z);
            _tiles.Remove(tile);
            Invalidate(tile, TileM);
        }

        internal void RefreshEdit(GodotEditableTerrainChunk chunk)
        {
            var tile = new Vector2I(chunk.ChunkX, chunk.ChunkZ);
            if (_edited.TryAdd(tile, chunk)) MarkEditableCell(tile);
            Invalidate(tile, EditM);
        }

        internal void ClearEdits()
        {
            bool hadEdits = _edited.Count != 0;
            _edited.Clear();
            ClearEditableCells();
            _dirty = true;
            if (hadEdits) GroundChanged?.Invoke(null);
        }

        private void Invalidate(Vector2I tile, int size)
        {
            GroundChanged?.Invoke(new Rect2((Vector2)(tile * size), Vector2.One * size));
            var offset = tile * size - _origin;
            if (offset.X < Side && offset.Y < Side && offset.X >= -size && offset.Y >= -size)
                _dirty = true;
        }

        internal bool TrySampleTurf(float x, float z, out float height, out Vector3 normal, out float disturbed)
        {
            disturbed = 0f;
            if (_edited.Count > 0 && _edited.TryGetValue(new Vector2I(Mathf.FloorToInt(x / EditM), Mathf.FloorToInt(z / EditM)), out var chunk))
            {
                chunk.SampleTurf(x, z, out height, out normal, out disturbed);
            }
            else if (!TrySampleTile(x, z, out height, out normal)) return false;
            return Freshwater == null || !Freshwater.TrySample(new Vector2(x, z), out var level) || height >= level;
        }

        internal void RefreshContactWindow(Vector2 focus)
        {
            UploadEditableCells();
            if (!RefreshSamples(focus)) return;
            using var image = Image.CreateFromData(Side, Side, false, Image.Format.Rgbaf, _pixels);
            if (_texture == null)
            {
                _texture = ImageTexture.CreateFromImage(image);
                RenderingServer.GlobalShaderParameterSet(GroundMap, _texture);
            }
            else _texture.Update(image);
            RenderingServer.GlobalShaderParameterSet(GroundBounds, new Vector4(_origin.X, _origin.Y, 1f, Side));
        }

        private bool RefreshSamples(Vector2 focus)
        {
            var origin = new Vector2I(Mathf.RoundToInt(focus.X / SnapM), Mathf.RoundToInt(focus.Y / SnapM)) * SnapM
                - Vector2I.One * (Side / 2);
            if (!_dirty && _origin == origin) return false;
            var previous = _origin;
            _origin = origin;
            var pixels = MemoryMarshal.Cast<byte, Vector4>(_pixels.AsSpan());
            var window = new Rect2I(origin, Vector2I.One * Side);
            var shared = window.Intersection(new Rect2I(previous, window.Size));
            if (_dirty || !shared.HasArea())
                FillArea(pixels, window);
            else
                ShiftWindow(pixels, window, shared, previous);
            _dirty = false;
            return true;
        }

        private void ShiftWindow(Span<Vector4> pixels, Rect2I window, Rect2I shared, Vector2I previous)
        {
            var source = shared.Position - previous;
            var target = shared.Position - _origin;
            // Span.CopyTo handles horizontal overlap. Traverse rows in the safe direction for vertical overlap.
            for (var i = 0; i < shared.Size.Y; i++)
            {
                var row = target.Y <= source.Y ? i : shared.Size.Y - 1 - i;
                pixels.Slice((row + source.Y) * Side + source.X, shared.Size.X)
                    .CopyTo(pixels.Slice((row + target.Y) * Side + target.X, shared.Size.X));
            }
            // At most one horizontal and one vertical strip have area.
            FillArea(pixels, new Rect2I(window.Position.X, window.Position.Y, Side, target.Y));
            FillArea(pixels, new Rect2I(window.Position.X, shared.End.Y, Side, window.End.Y - shared.End.Y));
            FillArea(pixels, new Rect2I(window.Position.X, shared.Position.Y, target.X, shared.Size.Y));
            FillArea(pixels, new Rect2I(shared.End.X, shared.Position.Y, window.End.X - shared.End.X, shared.Size.Y));
        }

        private void FillArea(Span<Vector4> pixels, Rect2I area)
        {
            if (!area.HasArea()) return;
            var first = area.Position - _origin;
            for (var row = 0; row < area.Size.Y; row++)
                pixels.Slice((first.Y + row) * Side + first.X, area.Size.X).Fill(Missing);
            FillAreaFromTiles(pixels, area, TileM, edited: false);
            if (_edited.Count > 0) FillAreaFromTiles(pixels, area, EditM, edited: true);
        }

        private void FillAreaFromTiles(Span<Vector4> pixels, Rect2I area, int span, bool edited)
        {
            // Tile edges share vertices. Include the preceding tile when a strip starts exactly on its far edge.
            var start = (Vector2)(area.Position - Vector2I.One) / span;
            var end = (Vector2)(area.End - Vector2I.One) / span;
            for (var gz = Mathf.FloorToInt(start.Y); gz <= Mathf.FloorToInt(end.Y); gz++)
            for (var gx = Mathf.FloorToInt(start.X); gx <= Mathf.FloorToInt(end.X); gx++)
            {
                var key = new Vector2I(gx, gz);
                if (edited)
                {
                    if (_edited.TryGetValue(key, out var chunk)) WriteEdit(pixels, area, key * span, chunk);
                }
                else if (_tiles.TryGetValue(key, out var tile))
                    WriteTile(pixels, area, key * span, tile.Vertices, tile.Normals);
            }
        }

        private void WriteTile(Span<Vector4> pixels, Rect2I area, Vector2I corner, Vector3[] vertices, Vector3[] normals)
        {
            var start = (area.Position - corner).Max(Vector2I.Zero);
            var end = (area.End - Vector2I.One - corner).Min(Vector2I.One * TileM);
            for (var z = start.Y; z <= end.Y; z++)
            for (var x = start.X; x <= end.X; x++)
            {
                var cellX = Math.Min(x / StepM, TileSide - 2);
                var cellZ = Math.Min(z / StepM, TileSide - 2);
                var fx = x / (float)StepM - cellX;
                var fz = z / (float)StepM - cellZ;
                var i = cellZ * TileSide + cellX;
                var anchor = fx + fz <= 1f ? i : i + TileSide + 1;
                var alongX = i + 1;
                var alongZ = i + TileSide;
                float wx = anchor == i ? fx : 1f - fz;
                float wz = anchor == i ? fz : 1f - fx;
                var weight = 1f - wx - wz;
                var h = weight * vertices[anchor].Y + wx * vertices[alongX].Y + wz * vertices[alongZ].Y;
                var n = (weight * normals[anchor] + wx * normals[alongX] + wz * normals[alongZ]).Normalized();
                pixels[(corner.Y + z - _origin.Y) * Side + corner.X + x - _origin.X] = new Vector4(h, n.X, n.Z, 0f);
            }
        }

        private void WriteEdit(Span<Vector4> pixels, Rect2I area, Vector2I corner, GodotEditableTerrainChunk chunk)
        {
            var start = (area.Position - corner).Max(Vector2I.Zero);
            var end = (area.End - Vector2I.One - corner).Min(Vector2I.One * EditM);
            for (var z = start.Y; z <= end.Y; z++)
            for (var x = start.X; x <= end.X; x++)
            {
                var index = (corner.Y + z - _origin.Y) * Side + corner.X + x - _origin.X;
                var h = chunk.GetVertexHeight(x, z);
                if (chunk.GetColliderHeight(x, z) < h - 0.01f)
                {
                    pixels[index] = Missing;
                    continue;
                }
                var n = chunk.GetVertexNormal(x, z);
                pixels[index] = new Vector4(h, n.X, n.Z, chunk.GetVertexColor(x, z).B);
            }
        }

        public override void _ExitTree()
        {
            if (_activeId == GetInstanceId())
            {
                RenderingServer.GlobalShaderParameterSet(GroundBounds, Vector4.Zero);
                RenderingServer.GlobalShaderParameterSet(GroundMap, default(Rid));
                RenderingServer.GlobalShaderParameterSet(MeadowTurf, default(Rid));
                RenderingServer.GlobalShaderParameterSet(SoilAlbedo, default(Rid));
                RenderingServer.GlobalShaderParameterSet(SandAlbedo, default(Rid));
                RenderingServer.GlobalShaderParameterSet(GravelAlbedo, default(Rid));
                RenderingServer.GlobalShaderParameterSet(ShoreMap, default(Rid));
                RenderingServer.GlobalShaderParameterSet(ShoreBounds, Vector4.Zero);
                SetWetness(0f);
                _activeId = 0;
            }
            _tiles.Clear();
            _edited.Clear();
            _editableCellsTexture?.Dispose();
            _editableCells?.Dispose();
            _texture?.Dispose();
        }
    }
}
