// GodotSeedMapControl.Draw.cs — Zero-allocation _Draw() rendering passes for
// GodotSeedMapControl: water, ocean sea lanes & coastal ports, dual-stroke highways & town
// streets, dashed railways & stations, bridges & tunnels, decluttered labels, live markers & legend.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedMapControl
    {
        private void DrawWaterLayer(Rect2 rect)
        {
            var waterCol = _mapStyle == 1 ? new Color(0.20f, 0.42f, 0.62f, 0.85f) : new Color(0.24f, 0.50f, 0.72f, 0.90f);
            for (var i = 0; i < _lakes.Count; i++)
                DrawCircle(NormToScreen(rect, _lakes[i].Cx, _lakes[i].Cz), MathF.Max(3f, _lakes[i].Rx * rect.Size.X * 0.48f), waterCol);
            var riverW = Math.Clamp(2.2f * MathF.Sqrt(_zoom), 1.8f, 5.5f);
            for (var i = 0; i < _rivers.Count; i++) DrawCachedPolyline(rect, _riverPts, _rivers[i], waterCol, riverW);
        }

        private void DrawRoadNetwork(Rect2 rect)
        {
            var z = MathF.Sqrt(_zoom);
            var localAlpha = Math.Clamp(0.52f + (_zoom - 1f) * 0.14f, 0.52f, 0.88f);
            var localCol = _mapStyle == 2 ? new Color(0.32f, 0.26f, 0.18f, localAlpha) : new Color(0.94f, 0.92f, 0.86f, localAlpha);
            var artCol = _mapStyle == 2 ? new Color(0.26f, 0.20f, 0.14f, 0.88f) : new Color(0.95f, 0.90f, 0.78f, 0.88f);
            var hwyCase = new Color(0.09f, 0.07f, 0.05f, 0.92f);
            var hwyCore = _mapStyle == 1 ? GodotCrimsonTheme.CrimsonBright : new Color(0.98f, 0.74f, 0.24f, 0.98f);

            for (var i = 0; i < _roads.Count; i++)
                if (_roads[i].Tier == 0) DrawCachedPolyline(rect, _roadPts, _roads[i], localCol, Math.Clamp(0.95f * z, 0.85f, 2.4f));
            for (var i = 0; i < _roads.Count; i++)
                if (_roads[i].Tier == 1) DrawCachedPolyline(rect, _roadPts, _roads[i], artCol, Math.Clamp(1.5f * z, 1.25f, 3.4f));
            for (var i = 0; i < _roads.Count; i++)
            {
                if (_roads[i].Tier != 2) continue;
                var w = Math.Clamp(2.5f * z, 2.1f, 5.2f);
                DrawCachedPolyline(rect, _roadPts, _roads[i], hwyCase, w + 2.0f);
                DrawCachedPolyline(rect, _roadPts, _roads[i], hwyCore, w);
            }
        }

        private void DrawRailwayNetwork(Rect2 rect)
        {
            var bedCol = new Color(0.10f, 0.11f, 0.14f, 0.94f);
            var dashCol = new Color(0.95f, 0.97f, 1.00f, 0.94f);
            var w = Math.Clamp(2.3f * MathF.Sqrt(_zoom), 2.0f, 4.0f);
            for (var i = 0; i < _railways.Count; i++)
            {
                DrawCachedPolyline(rect, _railPts, _railways[i], bedCol, w + 1.0f);
                DrawDashedPolyline(rect, _railPts, _railways[i], dashCol, w * 0.55f, 7f, 6f);
            }
            for (var i = 0; i < _railStations.Count; i++)
            {
                var p = NormToScreen(rect, _railStations[i].X, _railStations[i].Y);
                DrawCircle(p, 4.2f, bedCol); DrawCircle(p, 2.6f, dashCol);
            }
        }

        private void DrawSeaLanesAndPorts(Rect2 rect)
        {
            _labelBoxes.Clear();
            var seaCol = new Color(0.24f, 0.88f, 0.98f, 0.88f);
            var portCol = new Color(0.22f, 0.92f, 1.00f, 1.00f);
            for (var i = 0; i < _seaLanes.Count; i++) DrawDashedPolyline(rect, _seaPts, _seaLanes[i], seaCol, 1.9f, 8f, 6f);
            var font = ThemeDB.FallbackFont;
            for (var i = 0; i < _ports.Count; i++)
            {
                var p = NormToScreen(rect, _ports[i].NormX, _ports[i].NormZ);
                DrawCircle(p, 5.8f, GodotCrimsonTheme.Obsidian);
                DrawArc(p, 4.4f, 0f, Mathf.Tau, 16, portCol, 1.8f, true);
                DrawLine(p + new Vector2(0f, -3.4f), p + new Vector2(0f, 3.4f), portCol, 1.4f, true);
                DrawLine(p + new Vector2(-2.8f, 0.5f), p + new Vector2(2.8f, 0.5f), portCol, 1.4f, true);
                if (font != null) TryDrawDeclutteredLabel(font, p + new Vector2(7f, 4f), _ports[i].Name, 10, portCol);
            }
        }

        private void DrawCrossings(Rect2 rect)
        {
            var bridgeCol = new Color(1.00f, 0.72f, 0.18f, 0.98f);
            var tunnelCol = new Color(0.45f, 0.88f, 1.00f, 0.98f);
            for (var i = 0; i < _crossings.Count; i++)
            {
                var s = _crossings[i];
                var a = NormToScreen(rect, s.X1, s.Z1);
                var b = NormToScreen(rect, s.X2, s.Z2);
                DrawLine(a, b, GodotCrimsonTheme.Obsidian, 4.8f, true);
                DrawLine(a, b, s.IsBridge ? bridgeCol : tunnelCol, 2.6f, true);
            }
        }

        private void DrawSitesAndLabels(Rect2 rect)
        {
            if (!_layers[2]) _labelBoxes.Clear();
            var font = ThemeDB.FallbackFont;
            var labelCol = _mapStyle == 2 ? new Color(0.12f, 0.10f, 0.08f) : GodotCrimsonTheme.Bone;
            for (var i = 0; i < _sites.Count; i++)
            {
                var s = _sites[i];
                var major = s.Type == "Metropolis" || s.Type == "City" || s.Type == "Town" || s.Type == "Landmark";
                if (!major && _zoom < 1.55f) continue;
                var pt = NormToScreen(rect, s.NormX, s.NormZ);
                var r = s.Type == "Metropolis" ? 6.2f : (s.Type == "City" ? 4.8f : (s.Type == "Town" ? 3.8f : 3.0f));
                DrawCircle(pt, r + 1.6f, GodotCrimsonTheme.Obsidian);
                DrawCircle(pt, r, s.Type == "Landmark" ? GodotCrimsonTheme.AmberWarn : GodotCrimsonTheme.Bone);
                if (font != null) TryDrawDeclutteredLabel(font, pt + new Vector2(r + 4f, 4f), s.Name, major ? 11 : 10, labelCol);
            }
        }

        private void DrawLiveGameplayMarkers(Rect2 rect)
        {
            var font = ThemeDB.FallbackFont;
            if (_liveGameStart != null && _liveGameStart.OwnsHome)
            {
                var hp = NormToScreen(rect, _liveGameStart.OwnedBuildingX / _worldW, _liveGameStart.OwnedBuildingZ / _worldH);
                var gold = new Color(0.98f, 0.78f, 0.22f, 1f);
                DrawCircle(hp, 7.2f, GodotCrimsonTheme.Obsidian); DrawCircle(hp, 5.2f, gold);
                if (font != null) DrawShadowLabel(font, hp + new Vector2(8f, 4f), "SAFEHOUSE", 10, gold);
            }
            if (_liveGameStart?.OwnedVehicles != null)
            {
                var carCol = new Color(0.38f, 0.74f, 1.0f, 1f);
                for (var i = 0; i < _liveGameStart.OwnedVehicles.Count; i++)
                {
                    var vp = NormToScreen(rect, _liveGameStart.OwnedVehicles[i].X / _worldW, _liveGameStart.OwnedVehicles[i].Z / _worldH);
                    DrawCircle(vp, 4.4f, GodotCrimsonTheme.Obsidian); DrawCircle(vp, 2.8f, carCol);
                }
            }
            if (_livePlayerXZ.HasValue)
            {
                var pp = NormToScreen(rect, _livePlayerXZ.Value.X / _worldW, _livePlayerXZ.Value.Y / _worldH);
                var green = new Color(0.18f, 0.92f, 0.46f, 1f);
                DrawArc(pp, 8.5f + 3.0f * MathF.Sin(_pulsePhase), 0f, Mathf.Tau, 24, green, 2.0f, true);
                DrawCircle(pp, 4.6f, GodotCrimsonTheme.Obsidian); DrawCircle(pp, 3.2f, green);
                if (font != null) DrawShadowLabel(font, pp + new Vector2(9f, -6f), "YOU", 10, green);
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

        private void DrawLegendOverlay()
        {
            var font = ThemeDB.FallbackFont;
            if (font == null || Size.X < 340f || Size.Y < 240f) return;
            var box = new Rect2(Size.X - 246f, Size.Y - 46f, 234f, 34f);
            DrawRect(box, new Color(0.04f, 0.04f, 0.06f, 0.88f), true);
            DrawRect(box, GodotCrimsonTheme.Hairline, false, 1f);
            DrawLegendChip(font, box.Position + new Vector2(8f, 12f), new Color(0.98f, 0.74f, 0.24f), "HWY");
            DrawLegendChip(font, box.Position + new Vector2(62f, 12f), new Color(0.95f, 0.97f, 1f), "RAIL");
            DrawLegendChip(font, box.Position + new Vector2(118f, 12f), new Color(0.24f, 0.88f, 0.98f), "SEA/PORT");
            DrawLegendChip(font, box.Position + new Vector2(8f, 26f), new Color(0.94f, 0.92f, 0.86f), "STREET");
            DrawLegendChip(font, box.Position + new Vector2(78f, 26f), new Color(1.00f, 0.72f, 0.18f), "BRIDGE");
            DrawLegendChip(font, box.Position + new Vector2(148f, 26f), new Color(0.45f, 0.88f, 1f), "TUNNEL");
        }

        private void DrawLegendChip(Font font, Vector2 p, Color col, string lbl)
        {
            DrawLine(p + new Vector2(0f, -3f), p + new Vector2(12f, -3f), col, 2.4f, true);
            DrawString(font, p + new Vector2(15f, 0f), lbl, HorizontalAlignment.Left, -1f, 9, GodotCrimsonTheme.Bone);
        }

        private void DrawCachedPolyline(Rect2 rect, Vector2[] pts, PolylineRecord rec, Color col, float width)
        {
            var n = Math.Min(rec.Count, _scratchLine.Length);
            if (n < 2) return;
            for (var i = 0; i < n; i++) _scratchLine[i] = NormToScreen(rect, pts[rec.Start + i].X, pts[rec.Start + i].Y);
            DrawPolyline(_scratchLine.AsSpan(0, n), col, width, true);
        }

        private void DrawDashedPolyline(Rect2 rect, Vector2[] pts, PolylineRecord rec, Color col, float width, float dashPx, float gapPx)
        {
            var cycle = dashPx + gapPx; var dist = 0f;
            for (var i = 0; i + 1 < rec.Count; i++)
            {
                var a = NormToScreen(rect, pts[rec.Start + i].X, pts[rec.Start + i].Y);
                var b = NormToScreen(rect, pts[rec.Start + i + 1].X, pts[rec.Start + i + 1].Y);
                var segLen = a.DistanceTo(b);
                if (segLen < 0.5f) continue;
                var dir = (b - a) / segLen; var pos = 0f;
                while (pos < segLen)
                {
                    var phase = dist % cycle;
                    var step = phase < dashPx ? MathF.Min(dashPx - phase, segLen - pos) : MathF.Min(cycle - phase, segLen - pos);
                    if (phase < dashPx && step > 0.4f) DrawLine(a + dir * pos, a + dir * (pos + step), col, width, true);
                    pos += step; dist += step;
                }
            }
        }

        private void TryDrawDeclutteredLabel(Font font, Vector2 pos, string text, int size, Color col)
        {
            var box = new Rect2(pos.X - 2f, pos.Y - size, Math.Max(46f, text.Length * 6.3f), size + 4f);
            for (var i = 0; i < _labelBoxes.Count; i++) if (_labelBoxes[i].Intersects(box)) return;
            _labelBoxes.Add(box);
            DrawShadowLabel(font, pos, text, size, col);
        }

        private void DrawShadowLabel(Font font, Vector2 pos, string text, int size, Color col)
        {
            DrawString(font, pos + new Vector2(1f, 1f), text, HorizontalAlignment.Left, -1f, size, GodotCrimsonTheme.Obsidian);
            DrawString(font, pos, text, HorizontalAlignment.Left, -1f, size, col);
        }
    }
}
