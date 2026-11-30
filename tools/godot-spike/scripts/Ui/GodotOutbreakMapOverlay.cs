// GodotOutbreakMapOverlay.cs — Custom-drawn (_Draw) translucent 50m outbreak heatmap & animated
// noise-wave ring layer mounted cleanly over GodotSeedMapControl on the Crimson F4 World Map.

using System;
using Godot;
using Zombera.GodotSpike.Crowd;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotOutbreakMapOverlay : Control
    {
        private static readonly Color HeatAmber = new(0.95f, 0.66f, 0.16f, 1.0f);
        private static readonly Color HeatCrimson = new(0.86f, 0.17f, 0.23f, 1.0f);
        private static readonly Color HeatMagenta = new(0.78f, 0.10f, 0.56f, 1.0f);
        private static readonly Color NoiseRingColor = new(0.98f, 0.34f, 0.38f, 0.90f);

        private GodotSeedMapControl _map;
        private GodotOutbreakHeatmapBridge _bridge;
        private float _animAccum, _pulsePhase;
        private bool _heatmapEnabled = true;

        public bool HeatmapEnabled
        {
            get => _heatmapEnabled;
            set { _heatmapEnabled = value; Visible = value; QueueRedraw(); }
        }

        public GodotOutbreakMapOverlay()
        {
            Name = "OutbreakHeatmapOverlay";
            MouseFilter = MouseFilterEnum.Ignore;
            ClipContents = true;
            SetAnchorsPreset(LayoutPreset.FullRect);
        }

        public void Bind(GodotSeedMapControl map, GodotOutbreakHeatmapBridge bridge)
        {
            _map = map;
            _bridge = bridge;
            QueueRedraw();
        }

        public override void _Process(double delta)
        {
            if (!_heatmapEnabled || !IsVisibleInTree() || _bridge == null) return;
            _animAccum += (float)delta;
            if (_animAccum < 0.06f) return;
            _animAccum = 0f;
            _pulsePhase = (_pulsePhase + 0.18f) % Mathf.Tau;
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (!_heatmapEnabled || _map == null || _bridge == null) return;
            var rect = _map.GetCurrentMapRect();
            if (rect.Size.X < 16f || rect.Size.Y < 16f) return;

            DrawHeatCells(rect);
            DrawNoiseWaveRings(rect);
            DrawLegendChip(rect);
        }

        private void DrawHeatCells(Rect2 rect)
        {
            var heat = _bridge.HeatCells;
            var dim = GodotOutbreakHeatmapBridge.GridDim;
            var cellW = rect.Size.X / dim;
            var cellH = rect.Size.Y / dim;

            for (var gz = 0; gz < dim; gz++)
            {
                var y = rect.Position.Y + gz * cellH;
                for (var gx = 0; gx < dim; gx++)
                {
                    var h = heat[gz * dim + gx];
                    if (h < 0.06f) continue;
                    var col = SampleHeatColor(h);
                    var cellRect = new Rect2(rect.Position.X + gx * cellW + 1f, y + 1f, MathF.Max(2f, cellW - 2f), MathF.Max(2f, cellH - 2f));
                    DrawRect(cellRect, col, true);
                    if (h >= GodotOutbreakHeatmapBridge.SurgeHeatThreshold)
                        DrawRect(cellRect, new Color(HeatMagenta.R, HeatMagenta.G, HeatMagenta.B, 0.72f), false, 1.4f);
                }
            }
        }

        private void DrawNoiseWaveRings(Rect2 rect)
        {
            var events = _bridge.NoiseEvents;
            if (events == null || events.Count == 0) return;

            for (var i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                var center = new Vector2(rect.Position.X + ev.NormX * rect.Size.X, rect.Position.Y + ev.NormZ * rect.Size.Y);
                var fade = Math.Clamp(1f - ev.AgeSec / MathF.Max(1f, ev.MaxAgeSec), 0.15f, 1f);
                var maxR = Math.Clamp((ev.RadiusMeters / GodotOutbreakHeatmapBridge.SectorSpanMeters) * rect.Size.X, 18f, 110f);
                var wave1 = ((ev.AgeSec * 0.75f + _pulsePhase * 0.15f) % 1f) * maxR;
                var wave2 = ((ev.AgeSec * 0.75f + 0.5f + _pulsePhase * 0.15f) % 1f) * maxR;

                DrawArc(center, wave1, 0f, Mathf.Tau, 28, new Color(NoiseRingColor.R, NoiseRingColor.G, NoiseRingColor.B, fade * 0.85f), 2.0f, true);
                DrawArc(center, wave2, 0f, Mathf.Tau, 28, new Color(HeatMagenta.R, HeatMagenta.G, HeatMagenta.B, fade * 0.55f), 1.4f, true);
                DrawCircle(center, 4.5f, new Color(1f, 0.92f, 0.86f, fade));

                var font = ThemeDB.FallbackFont;
                if (font != null)
                {
                    var tag = $"{ev.Label.ToUpperInvariant()} {ev.Decibels:F0} dB";
                    var sz = font.GetStringSize(tag, HorizontalAlignment.Left, -1, 10);
                    var pill = new Rect2(center.X - sz.X * 0.5f - 6f, center.Y - 26f, sz.X + 12f, 17f);
                    DrawRect(pill, new Color(0.043f, 0.051f, 0.063f, fade * 0.88f), true);
                    DrawRect(pill, new Color(NoiseRingColor.R, NoiseRingColor.G, NoiseRingColor.B, fade * 0.90f), false, 1f);
                    DrawString(font, new Vector2(pill.Position.X + 6f, pill.Position.Y + 12f), tag, HorizontalAlignment.Left, -1, 10, new Color(0.98f, 0.94f, 0.90f, fade));
                }
            }
        }

        private void DrawLegendChip(Rect2 rect)
        {
            var chip = new Rect2(rect.End.X - 186f, rect.Position.Y + 10f, 176f, 24f);
            DrawRect(chip, new Color(0.043f, 0.051f, 0.063f, 0.86f), true);
            DrawRect(chip, new Color(0.784f, 0.196f, 0.196f, 0.85f), false, 1f);
            DrawRect(new Rect2(chip.Position.X + 8f, chip.Position.Y + 7f, 10f, 10f), HeatAmber, true);
            DrawRect(new Rect2(chip.Position.X + 22f, chip.Position.Y + 7f, 10f, 10f), HeatCrimson, true);
            DrawRect(new Rect2(chip.Position.X + 36f, chip.Position.Y + 7f, 10f, 10f), HeatMagenta, true);
            var font = ThemeDB.FallbackFont;
            if (font != null)
                DrawString(font, new Vector2(chip.Position.X + 54f, chip.Position.Y + 16f), "50m OUTBREAK HEAT", HorizontalAlignment.Left, -1, 10, new Color(0.91f, 0.90f, 0.86f, 0.95f));
        }

        private static Color SampleHeatColor(float h)
        {
            Color c = h < 0.45f
                ? HeatAmber.Lerp(HeatCrimson, h / 0.45f)
                : HeatCrimson.Lerp(HeatMagenta, (h - 0.45f) / 0.55f);
            c.A = Math.Clamp(0.14f + h * 0.42f, 0.14f, 0.56f);
            return c;
        }
    }
}
