// Only interacted openings replace their baked leaf. The city and its shadows share the same mask.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class ActiveEntranceMask
    {
        internal readonly record struct Opening(Vector3 Origin, float Yaw, float Width, float Height, bool IsWindow);
        private List<Opening> _current = new(16);
        private List<Opening> _next = new(16);
        private int _proxyOpeningCount, _streamRevision = -1;
        private const int MinIndexedOpenings = 9;
        private readonly List<int> _indices = new(256);
        private List<int>[] _cellDoors = Array.Empty<List<int>>(), _cellWindows = Array.Empty<List<int>>();
        private Color[] _headers = Array.Empty<Color>();
        private int _headerCount;
        internal int LargestWindowCell { get; private set; }
        internal int VerticalSlices { get; private set; }
        private float[] _values = Array.Empty<float>();
        internal float[] PixelValuesForReview => _values;
        private byte[] _bytes = Array.Empty<byte>();
        private Image _pixels;
        private ImageTexture _texture;

        internal void Sync(IReadOnlyList<EnterableBuildingProxy> proxies, ShaderMaterial material,
            List<Opening> streamedWindows = null, int streamRevision = 0)
        {
            _next.Clear();
            for (int i = 0; i < proxies.Count; i++) Collect(proxies[i], streamedWindows == null);
            if (_streamRevision == streamRevision && _next.Count == _proxyOpeningCount && SamePrefix(_next.Count)) return;
            _proxyOpeningCount = _next.Count;
            _streamRevision = streamRevision;
            if (streamedWindows != null) _next.AddRange(streamedWindows);
            if (_current.Count == _next.Count && SamePrefix(_next.Count)) return;
            (_current, _next) = (_next, _current);
            material.SetShaderParameter("active_entrance_count", _current.Count);
            if (_current.Count == 0) return;
            var min = Vector3.One * float.MaxValue;
            var max = Vector3.One * float.MinValue;
            foreach (var d in _current)
            {
                float r = d.Width * 0.5f + 0.3f;
                min = min.Min(d.Origin - new Vector3(r, 0.1f, r));
                max = max.Max(d.Origin + new Vector3(r, d.Height + 0.1f, r));
            }
            int side = _current.Count > 256 ? 16 : 8;
            bool indexed = _current.Count >= MinIndexedOpenings;
            var scale = indexed ? new Vector2(side / (max.X - min.X), side / (max.Z - min.Z)) : Vector2.Zero;
            VerticalSlices = indexed ? Math.Clamp(Mathf.CeilToInt((max.Y - min.Y) / 3.5f), 1, 32) : 1;
            float yScale = VerticalSlices / (max.Y - min.Y);
            int rows = _current.Count;
            LargestWindowCell = rows;
            if (indexed) rows = BuildGrid(min, scale, yScale, side);
            WriteTexture(material, rows, indexed);
            material.SetShaderParameter("opening_bounds_min", min);
            material.SetShaderParameter("opening_bounds_max", max);
            material.SetShaderParameter("opening_grid_scale", scale);
            material.SetShaderParameter("opening_grid_side", side);
            material.SetShaderParameter("opening_floor_scale", yScale);
            material.SetShaderParameter("opening_floor_count", VerticalSlices);
        }

        private int BuildGrid(Vector3 min, Vector2 scale, float yScale, int side)
        {
            _indices.Clear();
            _headerCount = side * side * VerticalSlices;
            if (_headers.Length < _headerCount)
            {
                Array.Resize(ref _headers, _headerCount);
                Array.Resize(ref _cellDoors, _headerCount);
                Array.Resize(ref _cellWindows, _headerCount);
            }
            for (int cell = 0; cell < _headerCount; cell++) { _cellDoors[cell]?.Clear(); _cellWindows[cell]?.Clear(); }
            for (int i = 0; i < _current.Count; i++) PlaceOpening(i, min, scale, yScale, side);
            LargestWindowCell = 0;
            for (int cell = 0; cell < _headerCount; cell++)
            {
                int begin = _indices.Count;
                if (_cellDoors[cell] != null) _indices.AddRange(_cellDoors[cell]);
                int windows = _indices.Count;
                if (_cellWindows[cell] != null) _indices.AddRange(_cellWindows[cell]);
                LargestWindowCell = Math.Max(LargestWindowCell, _indices.Count - windows);
                _headers[cell] = new Color(_headerCount + begin, windows - begin, _headerCount + windows, _indices.Count - windows);
            }
            return _headerCount + _indices.Count;
        }

        private void PlaceOpening(int i, Vector3 min, Vector2 scale, float yScale, int side)
        {
            var o = _current[i];
            float r = o.Width * 0.5f + 0.302f;
            var d = o.Origin - min;
            int x0 = Cell(d.X - r, scale.X, side), x1 = Cell(d.X + r, scale.X, side);
            int z0 = Cell(d.Z - r, scale.Y, side), z1 = Cell(d.Z + r, scale.Y, side);
            int y0 = Cell(d.Y - 0.061f, yScale, VerticalSlices), y1 = Cell(d.Y + o.Height + 0.061f, yScale, VerticalSlices);
            var cells = o.IsWindow ? _cellWindows : _cellDoors;
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++) AddRow(cells, side * (z + side * y), x0, x1, i);

            static int Cell(float coord, float step, int count) => Math.Clamp(Mathf.FloorToInt(coord * step), 0, count - 1);
            static void AddRow(List<int>[] cells, int start, int first, int last, int opening)
            {
                for (int x = first; x <= last; x++) (cells[start + x] ??= new List<int>(4)).Add(opening);
            }
        }

        private void WriteTexture(ShaderMaterial material, int rows, bool indexed)
        {
            // Two adjacent texels per logical row, packed horizontally so towers never hit a 1D texture limit.
            int pairs = rows < 128 ? 1 : 64;
            int height = (rows + pairs - 1) / pairs;
            bool resize = _pixels == null || _pixels.GetWidth() != pairs * 2 || _pixels.GetHeight() < height;
            if (resize)
            {
                height = Mathf.NearestPo2(height);
                _pixels = Image.CreateEmpty(2 * pairs, height, false, Image.Format.Rgbaf);
                _values = new float[height * pairs * 8];
                _bytes = new byte[_values.Length * sizeof(float)];
            }
            int offset = indexed ? _headerCount : 0;
            for (int i = 0; i < offset; i++) Write(i * 8, _headers[i]);
            for (int row = offset; row < rows; row++)
            {
                var d = _current[indexed ? _indices[row - offset] : row];
                Write(row * 8, new Color(d.Origin.X, d.Origin.Y, d.Origin.Z, d.Width * 0.5f));
                Write(row * 8 + 4, new Color(MathF.Sin(d.Yaw), MathF.Cos(d.Yaw), d.Height, d.IsWindow ? 1f : 0f));
            }
            Buffer.BlockCopy(_values, 0, _bytes, 0, _bytes.Length);
            _pixels.SetData(pairs * 2, _pixels.GetHeight(), false, Image.Format.Rgbaf, _bytes);
            material.SetShaderParameter("opening_texture_pairs", pairs);
            if (!resize) { _texture.Update(_pixels); return; }
            _texture = ImageTexture.CreateFromImage(_pixels);
            material.SetShaderParameter("active_entrances", _texture);

            void Write(int index, Color c)
            {
                _values[index] = c.R; _values[index + 1] = c.G; _values[index + 2] = c.B; _values[index + 3] = c.A;
            }
        }

        private void Collect(EnterableBuildingProxy proxy, bool collectWindows)
        {
            if (proxy.Perimeter == null) return;
            float blend = proxy.CutawayBlend > 0.01f ? proxy.CutawayBlend : proxy.RoofCutawayActive ? 1f : 0f;
            foreach (var door in proxy.Doors)
            {
                if (blend <= 0.35f && door.State == EnterableDoorState.Closed && door.PlankCount == 0 && MathF.Abs(door.CurrentAngleRad) <= 0.02f) continue;
                _next.Add(new(door.WorldPos, proxy.YawRad + door.LocalYawRad, door.WidthM, door.HeightM, false));
            }
            if (!collectWindows || !proxy.Perimeter.HasWindowAnchors) return;
            foreach (var pane in proxy.Windows)
            {
                if (pane.State == EnterableWindowState.Intact && pane.PlankCount == 0) continue;
                _next.Add(new(pane.WorldPos + Vector3.Up * pane.SillY, proxy.YawRad + pane.LocalYawRad,
                    pane.WidthM, pane.HeightM, true));
            }
        }

        private bool SamePrefix(int count)
        {
            for (int i = 0; i < count; i++) if (_current[i] != _next[i]) return false;
            return true;
        }
    }
}
