// GodotCellStreamer.cs — keeps square world cells loaded within a radius of the focus: builds the nearest missing
// cells first under a per-frame budget and frees cells past radius + hysteresis. No allocations per frame.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotCellStreamer
    {
        private readonly struct Pending
        {
            public readonly int Gx, Gz;
            public readonly float D2;
            public Pending(int gx, int gz, float d2) { Gx = gx; Gz = gz; D2 = d2; }
        }

        private static readonly Comparison<Pending> ByDistance = (a, b) => a.D2.CompareTo(b.D2);

        private readonly float _cell, _radius, _dropRadius;
        private readonly int _budget, _maxGx, _maxGz;
        private readonly Func<int, int, Node3D> _build;
        private readonly Action<int, int, bool> _onChanged;
        private readonly Dictionary<long, Node3D> _live = new();
        private readonly List<Pending> _pending = new(256);
        private readonly List<long> _drop = new(64);
        private Vector2 _lastFocus = new(float.MaxValue, float.MaxValue);

        public GodotCellStreamer(float cellSize, float radius, int buildsPerFrame, Vector2 worldMax,
            Func<int, int, Node3D> build, Action<int, int, bool> onChanged = null)
        {
            _cell = cellSize;
            _radius = radius;
            _dropRadius = radius + cellSize;
            _budget = buildsPerFrame;
            _maxGx = (int)MathF.Ceiling(worldMax.X / cellSize) - 1;
            _maxGz = (int)MathF.Ceiling(worldMax.Y / cellSize) - 1;
            _build = build;
            _onChanged = onChanged;
        }

        public bool Busy => _pending.Count > 0;
        public int LiveCount => _live.Count;
        internal bool IsCellLive(long key) => _live.ContainsKey(key);
        public float CellSize => _cell;

        public void Update(Vector2 focus, bool buildAll = false)
        {
            if (focus.DistanceSquaredTo(_lastFocus) > _cell * _cell * 0.0625f)
            {
                _lastFocus = focus;
                Replan(focus);
            }
            var n = buildAll ? _pending.Count : Math.Min(_budget, _pending.Count);
            for (var i = 0; i < n; i++) BuildCell(_pending[i]);
            _pending.RemoveRange(0, n);
        }

        public Node3D Get(int gx, int gz) => _live.TryGetValue(Key(gx, gz), out var n) ? n : null;

        public void Clear()
        {
            foreach (var node in _live.Values) node?.QueueFree();
            _live.Clear();
            _pending.Clear();
            _lastFocus = new Vector2(float.MaxValue, float.MaxValue);
        }

        private static long Key(int gx, int gz) => ((long)gx << 32) | (uint)gz;

        private void BuildCell(in Pending p)
        {
            var key = Key(p.Gx, p.Gz);
            if (_live.ContainsKey(key)) return;
            _live[key] = _build(p.Gx, p.Gz);
            _onChanged?.Invoke(p.Gx, p.Gz, true);
        }

        private void Replan(Vector2 focus)
        {
            DropFar(focus);
            _pending.Clear();
            var r = (int)MathF.Ceiling(_radius / _cell);
            var fgx = (int)MathF.Floor(focus.X / _cell);
            var fgz = (int)MathF.Floor(focus.Y / _cell);
            for (var gx = Math.Max(0, fgx - r); gx <= Math.Min(_maxGx, fgx + r); gx++)
            for (var gz = Math.Max(0, fgz - r); gz <= Math.Min(_maxGz, fgz + r); gz++)
            {
                var d2 = CellDistSq(gx, gz, focus);
                if (d2 > _radius * _radius || _live.ContainsKey(Key(gx, gz))) continue;
                _pending.Add(new Pending(gx, gz, d2));
            }
            _pending.Sort(ByDistance);
        }

        private void DropFar(Vector2 focus)
        {
            _drop.Clear();
            foreach (var key in _live.Keys)
            {
                if (CellDistSq((int)(key >> 32), (int)(uint)key, focus) > _dropRadius * _dropRadius) _drop.Add(key);
            }
            foreach (var key in _drop)
            {
                _live[key]?.QueueFree();
                _live.Remove(key);
                _onChanged?.Invoke((int)(key >> 32), (int)(uint)key, false);
            }
        }

        // Distance from the focus to the nearest point of the cell.
        private float CellDistSq(int gx, int gz, Vector2 f)
        {
            var dx = MathF.Max(0f, MathF.Max(gx * _cell - f.X, f.X - (gx + 1) * _cell));
            var dz = MathF.Max(0f, MathF.Max(gz * _cell - f.Y, f.Y - (gz + 1) * _cell));
            return dx * dx + dz * dz;
        }
    }
}
