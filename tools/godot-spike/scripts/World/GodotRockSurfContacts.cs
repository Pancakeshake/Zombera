// Stream exact rock and cliff waterlines into a sparse, world-anchored texture shared by coastal materials.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    internal readonly record struct GodotSurfEdge(Vector2 A, Vector2 B, Vector2 Seaward);

    internal sealed partial class GodotRockSurfContacts : IDisposable
    {
        internal const int PageMetres = 24;
        internal const int Interior = 96;
        internal const int Side = Interior + 2;
        internal const float Texel = (float)PageMetres / Interior;
        internal const float Reach = 6f;
        private readonly Vector2 _origin;
        private readonly ShaderMaterial[] _materials;
        private readonly Image _table, _empty;
        private readonly ImageTexture _index;
        private Texture2DArray _atlas;
        private readonly Dictionary<Vector2I, Page> _pages = new();
        private readonly Dictionary<Vector2I, List<Feature>> _rocks = new(), _cliffs = new();
        private readonly HashSet<Vector2I> _dirty = new();
        private readonly Stack<int> _free = new();
        private int _nextSlot, _capacity;
        private bool _disposed;

        private sealed class Page
        {
            internal readonly List<Feature> Features = new();
            internal int Slot = -1;
            internal Image Image;
        }

        internal GodotRockSurfContacts(Vector2 origin, Vector2 extent, params ShaderMaterial[] materials)
        {
            _origin = origin;
            _materials = materials;
            int w = Math.Max(1, Mathf.CeilToInt(extent.X / PageMetres));
            int h = Math.Max(1, Mathf.CeilToInt(extent.Y / PageMetres));
            _table = Image.CreateEmpty(w, h, false, Image.Format.Rg8);
            _table.Fill(Colors.Black);
            _index = ImageTexture.CreateFromImage(_table);
            _empty = Image.CreateEmpty(Side, Side, false, Image.Format.Rgba8);
            _empty.Fill(new Color(1f, 0.5f, 0.5f, 0f));
            var bounds = new Vector4(origin.X, origin.Y, 1f / (w * PageMetres), 1f / (h * PageMetres));
            foreach (var material in materials)
            {
                material?.SetShaderParameter("rock_surf_index", _index);
                material?.SetShaderParameter("rock_surf_bounds", bounds);
            }
            RebuildAtlas(1);
        }

        internal void AddPersistentContour(Vector2[] ring)
        {
            if (Feature.Contour(ring) is { } feature) Register(feature, true);
        }

        internal void ReplaceTileContours(Vector2I tile, IReadOnlyList<Vector2[]> outlines)
        {
            Remove(tile, _rocks);
            foreach (var ring in outlines)
                if (Feature.Contour(ring) is { } feature) Add(tile, _rocks, feature);
        }

        internal void ReplaceCliffEdges(Vector2I tile, IReadOnlyList<GodotSurfEdge> edges)
        {
            Remove(tile, _cliffs);
            foreach (var edge in edges)
                if (Feature.Cliff(edge) is { } feature) Add(tile, _cliffs, feature);
        }

        internal void RemoveTileContours(Vector2I tile)
        {
            Remove(tile, _rocks);
            Remove(tile, _cliffs);
        }

        private void Add(Vector2I tile, Dictionary<Vector2I, List<Feature>> owners, Feature feature)
        {
            if (!owners.TryGetValue(tile, out var list)) owners[tile] = list = new();
            list.Add(feature);
            Register(feature, true);
        }

        private void Remove(Vector2I tile, Dictionary<Vector2I, List<Feature>> owners)
        {
            if (!owners.Remove(tile, out var list)) return;
            foreach (var feature in list) Register(feature, false);
        }

        private void Register(Feature feature, bool add)
        {
            // Include adjacent page gutters so bilinear filtering agrees on both sides of a boundary.
            var bounds = feature.Bounds.Grow(Reach + Texel);
            var min = PageAt(bounds.Position).Max(Vector2I.Zero);
            var max = PageAt(bounds.End).Min(new Vector2I(_table.GetWidth() - 1, _table.GetHeight() - 1));
            for (int z = min.Y; z <= max.Y; z++)
            for (int x = min.X; x <= max.X; x++)
            {
                var key = new Vector2I(x, z);
                if (!_pages.TryGetValue(key, out var page)) _pages[key] = page = new();
                if (add) page.Features.Add(feature);
                else page.Features.Remove(feature);
                _dirty.Add(key);
            }
        }

        private Vector2I PageAt(Vector2 p) => (Vector2I)((p - _origin) / PageMetres).Floor();

        internal void Flush()
        {
            if (_dirty.Count == 0) return;
            var keys = new List<Vector2I>(_dirty.Count);
            bool reindex = false;
            foreach (var key in _dirty)
            {
                var page = _pages[key];
                if (page.Features.Count > 0) keys.Add(key);
                else reindex |= ReleasePage(key, page);
            }
            var pixels = new byte[keys.Count][];
            void Bake(int i) => pixels[i] = Rasterize(_origin + (Vector2)keys[i] * PageMetres, _pages[keys[i]].Features);
            if (keys.Count > 3) Parallel.For(0, keys.Count, Bake);
            else for (int i = 0; i < keys.Count; i++) Bake(i);
            bool resize = _pages.Count > _capacity;
            for (int i = 0; i < keys.Count; i++) reindex |= Publish(keys[i], pixels[i], resize);
            if (resize) RebuildAtlas(Mathf.NearestPo2(_pages.Count));
            if (reindex) _index.Update(_table);
            _dirty.Clear();
        }

        private bool ReleasePage(Vector2I key, Page page)
        {
            _pages.Remove(key);
            if (page.Slot < 0) return false;
            _free.Push(page.Slot);
            _table.SetPixel(key.X, key.Y, Colors.Black);
            page.Image.Dispose();
            return true;
        }

        private bool Publish(Vector2I key, byte[] pixels, bool resizing)
        {
            var page = _pages[key];
            bool assign = page.Slot < 0;
            if (assign)
            {
                page.Slot = _free.Count > 0 ? _free.Pop() : _nextSlot++;
                int code = page.Slot + 1;
                _table.SetPixel(key.X, key.Y, Color.Color8((byte)(code & 255), (byte)(code >> 8), 0));
            }
            page.Image?.Dispose();
            page.Image = Image.CreateFromData(Side, Side, false, Image.Format.Rgba8, pixels);
            if (!resizing) _atlas.UpdateLayer(page.Image, page.Slot);
            return assign;
        }

        private void RebuildAtlas(int capacity)
        {
            var layers = new Godot.Collections.Array<Image>();
            layers.Resize(capacity);
            for (int i = 0; i < capacity; i++) layers[i] = _empty;
            foreach (var page in _pages.Values) layers[page.Slot] = page.Image;
            var atlas = new Texture2DArray();
            if (atlas.CreateFromImages(layers) != Error.Ok)
                throw new InvalidOperationException($"Could not create {capacity} coastal contact texture layers");
            foreach (var material in _materials) material?.SetShaderParameter("rock_surf_pages", atlas);
            _atlas?.Dispose();
            _atlas = atlas;
            _capacity = capacity;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var material in _materials)
            {
                // A newly loaded world may already have rebound the shared bedrock material.
                if (!GodotObject.IsInstanceValid(material) || material.GetShaderParameter("rock_surf_index").AsGodotObject() != _index) continue;
                material.SetShaderParameter("rock_surf_index", default(Variant));
                material.SetShaderParameter("rock_surf_pages", default(Variant));
                material.SetShaderParameter("rock_surf_bounds", Vector4.Zero);
            }
            foreach (var page in _pages.Values) page.Image?.Dispose();
            _table.Dispose();
            _index.Dispose();
            _empty.Dispose();
            _atlas.Dispose();
        }
    }
}
