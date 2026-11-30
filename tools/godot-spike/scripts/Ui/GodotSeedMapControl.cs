// GodotSeedMapControl.cs — Reusable custom-drawn (_Draw) interactive vector world map
// shared by Step 02 (GodotSeedPickerView) and F4 WORLD MAP. Zero per-frame allocations in _Draw().

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct SeedSiteEntry(string Name, string Type, float NormX, float NormZ);

    public sealed partial class GodotSeedMapControl : Control
    {
        private readonly record struct PolylineRecord(int Start, int Count, bool IsHighway, float Width);
        private readonly record struct LakeRecord(float Cx, float Cz, float Rx, float Rz);
        private readonly record struct SegmentRecord(float X1, float Z1, float X2, float Z2, bool IsBridge);

        private readonly List<SeedSiteEntry> _sites = new(24);
        private readonly List<PolylineRecord> _roads = new(64);
        private readonly List<PolylineRecord> _rivers = new(16);
        private readonly List<LakeRecord> _lakes = new(8);
        private readonly List<SegmentRecord> _crossings = new(16);
        private readonly Vector2[] _scratchLine = new Vector2[512];

        private Vector2[] _roadPts = Array.Empty<Vector2>();
        private Vector2[] _riverPts = Array.Empty<Vector2>();
        private Texture2D _reliefTex;
        private int _mapStyle;
        private float _zoom = 1.0f, _pulseAccum, _pulsePhase;
        private Vector2 _panOffset = Vector2.Zero, _dragStartPos;
        private bool _dragging, _movedDuringDrag;

        public event Action<string, Vector2, string> SiteSelected;

        public string ActiveSeedId { get; private set; } = "seed-1";
        public string SelectedSiteName { get; private set; } = "";
        public Vector2 SelectedNormXZ { get; private set; } = new(0.5f, 0.5f);
        public string CountsText { get; private set; } = "";
        public IReadOnlyList<SeedSiteEntry> Sites => _sites;
        public int MapStyle { get => _mapStyle; set { _mapStyle = Math.Clamp(value, 0, 2); QueueRedraw(); } }

        public GodotSeedMapControl()
        {
            Name = "GodotSeedMapControl";
            ClipContents = true;
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = CursorShape.PointingHand;
        }

        public void LoadSeed(string repoRoot, string seedId)
        {
            ActiveSeedId = string.IsNullOrWhiteSpace(seedId) ? "seed-1" : seedId.Trim();
            _reliefTex = GodotCrimsonTheme.LoadArt(repoRoot, $"SeedMaps/{ActiveSeedId}-relief.png");
            ParseSeedJson(Path.Combine(GodotCrimsonTheme.ResolveToolkitRoot(repoRoot), "Art", "SeedMaps", $"{ActiveSeedId}.json"));
            ResetView();
            if (_sites.Count > 0) { SelectedSiteName = _sites[0].Name; SelectedNormXZ = new Vector2(_sites[0].NormX, _sites[0].NormZ); }
            QueueRedraw();
        }

        public void ResetView() { _zoom = 1.0f; _panOffset = Vector2.Zero; QueueRedraw(); }
        public Rect2 GetCurrentMapRect() => ComputeMapRect();

        public bool SelectSiteByName(string siteName, bool fireEvent = false)
        {
            for (var i = 0; i < _sites.Count; i++)
            {
                if (!_sites[i].Name.Equals(siteName, StringComparison.OrdinalIgnoreCase)) continue;
                var s = _sites[i];
                SelectedSiteName = s.Name;
                SelectedNormXZ = new Vector2(s.NormX, s.NormZ);
                if (fireEvent) SiteSelected?.Invoke(s.Name, SelectedNormXZ, s.Type);
                QueueRedraw();
                return true;
            }
            return false;
        }

        public override void _Process(double delta)
        {
            if (!IsVisibleInTree()) return;
            _pulseAccum += (float)delta;
            if (_pulseAccum < 0.05f) return;
            _pulseAccum = 0f;
            _pulsePhase = (_pulsePhase + 0.22f) % Mathf.Tau;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton mb) { HandleMouseButton(mb); return; }
            if (@event is InputEventMouseMotion mm && _dragging)
            {
                if ((mm.Position - _dragStartPos).LengthSquared() > 25f) _movedDuringDrag = true;
                _panOffset += mm.Relative;
                ClampPan();
                QueueRedraw();
            }
        }

        private void HandleMouseButton(InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed) { ApplyZoom(1.22f, mb.Position); return; }
            if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed) { ApplyZoom(1f / 1.22f, mb.Position); return; }
            if (mb.ButtonIndex != MouseButton.Left) return;
            if (mb.Pressed) { _dragging = true; _movedDuringDrag = false; _dragStartPos = mb.Position; return; }
            _dragging = false;
            if (!_movedDuringDrag) TryPickSiteAt(mb.Position);
        }

        private void ApplyZoom(float factor, Vector2 cursor)
        {
            var oldRect = ComputeMapRect();
            var norm = new Vector2((cursor.X - oldRect.Position.X) / MathF.Max(1f, oldRect.Size.X), (cursor.Y - oldRect.Position.Y) / MathF.Max(1f, oldRect.Size.Y));
            _zoom = Math.Clamp(_zoom * factor, 1.0f, 8.0f);
            var newSide = MathF.Min(Size.X, Size.Y) * _zoom;
            _panOffset = (cursor - norm * newSide) - (Size * 0.5f - new Vector2(newSide * 0.5f, newSide * 0.5f));
            ClampPan();
            QueueRedraw();
        }

        private void ClampPan()
        {
            var maxPan = MathF.Max(0f, MathF.Min(Size.X, Size.Y) * (_zoom - 1f) * 0.55f);
            _panOffset = new Vector2(Math.Clamp(_panOffset.X, -maxPan, maxPan), Math.Clamp(_panOffset.Y, -maxPan, maxPan));
        }

        private void TryPickSiteAt(Vector2 screenPos)
        {
            var rect = ComputeMapRect();
            var bestIdx = -1;
            var bestDistSq = 18f * 18f;
            for (var i = 0; i < _sites.Count; i++)
            {
                var dSq = NormToScreen(rect, _sites[i].NormX, _sites[i].NormZ).DistanceSquaredTo(screenPos);
                if (dSq < bestDistSq) { bestDistSq = dSq; bestIdx = i; }
            }
            if (bestIdx < 0) return;
            var hit = _sites[bestIdx];
            SelectedSiteName = hit.Name;
            SelectedNormXZ = new Vector2(hit.NormX, hit.NormZ);
            SiteSelected?.Invoke(hit.Name, SelectedNormXZ, hit.Type);
            QueueRedraw();
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero, Size), _mapStyle == 2 ? new Color(0.14f, 0.13f, 0.11f) : GodotCrimsonTheme.Obsidian, true);
            var rect = ComputeMapRect();
            if (_reliefTex != null)
            {
                var tint = _mapStyle == 1 ? new Color(0.36f, 0.42f, 0.50f) : (_mapStyle == 2 ? new Color(0.95f, 0.90f, 0.78f) : Colors.White);
                DrawTextureRect(_reliefTex, rect, false, tint);
            }
            DrawWaterAndRoads(rect);
            DrawCrossingsAndSites(rect);
            DrawSelectedPin(rect);
            DrawRect(rect, GodotCrimsonTheme.Hairline, false, 1f);
        }

        private void DrawWaterAndRoads(Rect2 rect)
        {
            var waterCol = _mapStyle == 1 ? new Color(0.18f, 0.36f, 0.54f, 0.85f) : new Color(0.24f, 0.46f, 0.64f, 0.88f);
            for (var i = 0; i < _lakes.Count; i++)
                DrawCircle(NormToScreen(rect, _lakes[i].Cx, _lakes[i].Cz), MathF.Max(3f, _lakes[i].Rx * rect.Size.X * 0.48f), waterCol);

            var riverW = Math.Clamp(2.0f * MathF.Sqrt(_zoom), 1.6f, 5.5f);
            for (var i = 0; i < _rivers.Count; i++) DrawCachedPolyline(rect, _riverPts, _rivers[i], waterCol, riverW);

            var hwyCol = _mapStyle == 1 ? GodotCrimsonTheme.CrimsonBright : new Color(0.92f, 0.66f, 0.26f, 0.94f);
            var artCol = _mapStyle == 2 ? new Color(0.36f, 0.28f, 0.20f, 0.85f) : new Color(0.84f, 0.82f, 0.76f, 0.78f);
            for (var i = 0; i < _roads.Count; i++)
            {
                var r = _roads[i];
                DrawCachedPolyline(rect, _roadPts, r, r.IsHighway ? hwyCol : artCol, Math.Clamp((r.IsHighway ? 2.4f : 1.3f) * MathF.Sqrt(_zoom), 1.1f, 5.0f));
            }
        }

        private void DrawCrossingsAndSites(Rect2 rect)
        {
            for (var i = 0; i < _crossings.Count; i++)
            {
                var s = _crossings[i];
                DrawLine(NormToScreen(rect, s.X1, s.Z1), NormToScreen(rect, s.X2, s.Z2), s.IsBridge ? GodotCrimsonTheme.AmberWarn : new Color(0.55f, 0.82f, 0.92f, 0.85f), 2.2f, true);
            }

            var font = ThemeDB.FallbackFont;
            var labelCol = _mapStyle == 2 ? new Color(0.12f, 0.10f, 0.08f) : GodotCrimsonTheme.Bone;
            for (var i = 0; i < _sites.Count; i++)
            {
                var s = _sites[i];
                var pt = NormToScreen(rect, s.NormX, s.NormZ);
                var radius = s.Type == "Metropolis" ? 6.5f : (s.Type == "City" ? 5.2f : (s.Type == "Town" ? 4.0f : 3.2f));
                DrawCircle(pt, radius + 1.5f, GodotCrimsonTheme.Obsidian);
                DrawCircle(pt, radius, s.Type == "Landmark" ? GodotCrimsonTheme.AmberWarn : GodotCrimsonTheme.Bone);
                if (font != null) DrawString(font, pt + new Vector2(radius + 4f, 4f), s.Name, HorizontalAlignment.Left, -1f, 11, labelCol);
            }
        }

        private void DrawSelectedPin(Rect2 rect)
        {
            var pt = NormToScreen(rect, SelectedNormXZ.X, SelectedNormXZ.Y);
            DrawArc(pt, 10f + 4.5f * MathF.Sin(_pulsePhase), 0f, Mathf.Tau, 28, GodotCrimsonTheme.CrimsonBright, 2.0f, true);
            DrawArc(pt, 5.5f, 0f, Mathf.Tau, 20, Colors.White, 1.5f, true);
            DrawLine(pt + new Vector2(-15f, 0f), pt + new Vector2(-7f, 0f), GodotCrimsonTheme.CrimsonBright, 1.8f, true);
            DrawLine(pt + new Vector2(7f, 0f), pt + new Vector2(15f, 0f), GodotCrimsonTheme.CrimsonBright, 1.8f, true);
            DrawLine(pt + new Vector2(0f, -15f), pt + new Vector2(0f, -7f), GodotCrimsonTheme.CrimsonBright, 1.8f, true);
            DrawLine(pt + new Vector2(0f, 7f), pt + new Vector2(0f, 15f), GodotCrimsonTheme.CrimsonBright, 1.8f, true);
        }

        private void DrawCachedPolyline(Rect2 rect, Vector2[] pts, PolylineRecord rec, Color col, float width)
        {
            var n = Math.Min(rec.Count, _scratchLine.Length);
            if (n < 2) return;
            for (var i = 0; i < n; i++) _scratchLine[i] = NormToScreen(rect, pts[rec.Start + i].X, pts[rec.Start + i].Y);
            DrawPolyline(_scratchLine.AsSpan(0, n), col, width, true);
        }

        private Rect2 ComputeMapRect()
        {
            var side = MathF.Min(Size.X, Size.Y) * _zoom;
            return new Rect2((Size - new Vector2(side, side)) * 0.5f + _panOffset, new Vector2(side, side));
        }

        private static Vector2 NormToScreen(Rect2 rect, float nx, float nz) =>
            new(rect.Position.X + nx * rect.Size.X, rect.Position.Y + (1f - nz) * rect.Size.Y);

        private void ParseSeedJson(string jsonPath)
        {
            _sites.Clear(); _roads.Clear(); _rivers.Clear(); _lakes.Clear(); _crossings.Clear();
            _roadPts = Array.Empty<Vector2>(); _riverPts = Array.Empty<Vector2>();
            CountsText = ActiveSeedId.ToUpperInvariant();
            if (!File.Exists(jsonPath)) return;

            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;
            var w = MathF.Max(1f, ReadF(root, "worldW", 12000f));
            var h = MathF.Max(1f, ReadF(root, "worldH", 12000f));
            if (root.TryGetProperty("counts", out var cnt))
                CountsText = $"{ReadInt(cnt, "cities")} Cities · {ReadInt(cnt, "towns")} Towns · {ReadInt(cnt, "buildings"):N0} Buildings";
            if (root.TryGetProperty("sites", out var sitesEl))
                foreach (var s in sitesEl.EnumerateArray())
                    _sites.Add(new SeedSiteEntry(ReadStr(s, "n", "Site"), ReadStr(s, "t", "Town"), ReadF(s, "x", 0f) / w, ReadF(s, "z", 0f) / h));

            _roadPts = ParsePolylines(root, "roads", w, h, _roads);
            _riverPts = ParsePolylines(root, "rivers", w, h, _rivers);
            ParseLakesAndCrossings(root, w, h);
        }

        private static Vector2[] ParsePolylines(JsonElement root, string prop, float w, float h, List<PolylineRecord> outRecs)
        {
            if (!root.TryGetProperty(prop, out var arr)) return Array.Empty<Vector2>();
            var flat = new List<Vector2>(512);
            foreach (var item in arr.EnumerateArray())
            {
                if (!item.TryGetProperty("p", out var pArr) || pArr.ValueKind != JsonValueKind.Array) continue;
                var start = flat.Count;
                for (var i = 0; i + 1 < pArr.GetArrayLength(); i += 2) flat.Add(new Vector2(pArr[i].GetSingle() / w, pArr[i + 1].GetSingle() / h));
                if (flat.Count - start >= 2) outRecs.Add(new PolylineRecord(start, flat.Count - start, ReadStr(item, "c", "") == "H", ReadF(item, "w", 6f)));
            }
            return flat.ToArray();
        }

        private void ParseLakesAndCrossings(JsonElement root, float w, float h)
        {
            if (root.TryGetProperty("lakes", out var lakesEl))
                foreach (var lk in lakesEl.EnumerateArray())
                    _lakes.Add(new LakeRecord(ReadF(lk, "cx", 0f) / w, ReadF(lk, "cz", 0f) / h, ReadF(lk, "bw", 400f) / w, ReadF(lk, "bh", 400f) / h));
            ParseSegments(root, "tunnels", w, h, false);
            ParseSegments(root, "crossings", w, h, true);
        }

        private void ParseSegments(JsonElement root, string prop, float w, float h, bool isBridge)
        {
            if (!root.TryGetProperty(prop, out var arr)) return;
            foreach (var s in arr.EnumerateArray())
                _crossings.Add(new SegmentRecord(ReadF(s, "x1", 0f) / w, ReadF(s, "z1", 0f) / h, ReadF(s, "x2", 0f) / w, ReadF(s, "z2", 0f) / h, isBridge));
        }

        private static string ReadStr(JsonElement e, string k, string d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? d : d;
        private static int ReadInt(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var r) ? r : 0;
        private static float ReadF(JsonElement e, string k, float d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var r) ? r : d;
    }
}
