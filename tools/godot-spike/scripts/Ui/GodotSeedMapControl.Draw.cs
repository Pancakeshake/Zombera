// GodotSeedMapControl.Draw.cs — Zero-allocation _Draw() rendering passes for
// GodotSeedMapControl: water, ocean sea lanes & coastal ports, dual-stroke highways & town
// streets, dashed railways & stations, bridges & tunnels, decluttered labels, live markers & legend.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedMapControl
    {
        private readonly Vector2[] _wpDiamond = new Vector2[4];
        private static readonly Color PropLockedDot = new(0.46f, 0.48f, 0.52f, 0.80f);
        private static readonly Color PropLockedRing = new(0.08f, 0.08f, 0.10f, 0.88f);
        private static readonly Color PropEligibleDot = new(0.84f, 0.96f, 0.88f, 0.94f);
        private static readonly Color PropExactDot = new(0.24f, 0.92f, 0.54f, 0.98f);
        private static readonly Color PropSelectedGold = new(0.98f, 0.78f, 0.24f, 1.00f);
        private static readonly Color PropTagBg = new(0.05f, 0.04f, 0.06f, 0.92f);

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

            if (rect.Size.X <= 0) return;
            DrawSetTransform(rect.Position, 0f, rect.Size);
            DrawRoadTier(3, new Color(0.65f, 0.46f, 0.28f, 0.88f), 1.15f * z, rect);
            DrawRoadTier(0, localCol, Math.Clamp(0.65f * z, 0.6f, 1.8f), rect);
            DrawRoadTier(1, artCol, Math.Clamp(1.5f * z, 1.25f, 3.4f), rect);
            float width = Math.Clamp(2.5f * z, 2.1f, 5.2f);
            DrawRoadTier(2, hwyCase, width + 2f, rect);
            DrawRoadTier(2, hwyCore, width, rect);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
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
            var live=GodotRailway.TryGet(_liveScene,out var railway) ? railway.Stations : null;
            int count=live?.Count ?? _railStations.Count;
            for (var i = 0; i < count; i++)
            {
                var normalized=live==null ? _railStations[i] : RailMapPoint(live[i].Position);
                var p = NormToScreen(rect, normalized.X, normalized.Y);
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

        private void DrawPropertyPins(Rect2 rect)
        {
            if (_propertyPins.Count == 0) return;
            var selectedIdx = -1;
            for (var i = 0; i < _propertyPins.Count; i++)
            {
                var p = _propertyPins[i];
                if (p.BuildingIndex == _selectedPropertyBuildingIdx) { selectedIdx = i; continue; }
                if (p.Eligible) continue;
                var pt = NormToScreen(rect, p.NormX, p.NormZ);
                DrawCircle(pt, 4.1f, PropLockedRing);
                DrawCircle(pt, 2.6f, PropLockedDot);
                DrawLine(pt + new Vector2(-2.0f, -2.0f), pt + new Vector2(2.0f, 2.0f), PropLockedRing, 1.1f, true);
            }
            for (var i = 0; i < _propertyPins.Count; i++)
            {
                var p = _propertyPins[i];
                if (!p.Eligible || p.BuildingIndex == _selectedPropertyBuildingIdx) continue;
                var pt = NormToScreen(rect, p.NormX, p.NormZ);
                DrawCircle(pt, 5.4f, GodotCrimsonTheme.Obsidian);
                DrawCircle(pt, 3.6f, p.ExactMatch ? PropExactDot : PropEligibleDot);
                if (p.ExactMatch) DrawArc(pt, 6.2f, 0f, Mathf.Tau, 18, PropExactDot, 1.1f, true);
            }
            if (selectedIdx >= 0) DrawSelectedPropertyPin(rect, _propertyPins[selectedIdx]);
        }

        private void DrawSelectedPropertyPin(Rect2 rect, MapPropertyPin p)
        {
            var pt = NormToScreen(rect, p.NormX, p.NormZ);
            var pulse = 9.5f + 3.5f * MathF.Sin(_pulsePhase);
            DrawArc(pt, pulse, 0f, Mathf.Tau, 24, GodotCrimsonTheme.CrimsonBright, 2.0f, true);
            DrawCircle(pt, 6.6f, GodotCrimsonTheme.Obsidian);
            DrawCircle(pt, 4.6f, PropSelectedGold);
            DrawCircle(pt, 2.2f, PropExactDot);

            var font = ThemeDB.FallbackFont;
            if (font == null || string.IsNullOrEmpty(p.ShortTag)) return;
            var tw = font.GetStringSize(p.ShortTag, HorizontalAlignment.Left, -1, 10).X + 14f;
            var bx = Math.Clamp(pt.X + 12f, rect.Position.X + 6f, Math.Max(rect.Position.X + 6f, rect.End.X - tw - 6f));
            var by = Math.Clamp(pt.Y - 11f, rect.Position.Y + 6f, Math.Max(rect.Position.Y + 6f, rect.End.Y - 22f));
            DrawRect(new Rect2(bx, by, tw, 18f), PropTagBg, true);
            DrawRect(new Rect2(bx, by, tw, 18f), PropSelectedGold, false, 1.2f);
            DrawString(font, new Vector2(bx + 7f, by + 13f), p.ShortTag, HorizontalAlignment.Left, -1f, 10, Colors.White);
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

        private void DrawGpsWaypointRoute(Rect2 rect)
        {
            if (_waypoints is not { HasWaypoint: true }) return;
            var wpNx = Math.Clamp(_waypoints.WorldPos.X / _worldW, 0.01f, 0.99f);
            var wpNz = Math.Clamp(_waypoints.WorldPos.Z / _worldH, 0.01f, 0.99f);
            var wpPt = NormToScreen(rect, wpNx, wpNz);
            var originXZ = _livePlayerXZ ?? new Vector2(_worldW * 0.5f, _worldH * 0.5f);
            var fromPt = NormToScreen(rect, Math.Clamp(originXZ.X / _worldW, 0.01f, 0.99f), Math.Clamp(originXZ.Y / _worldH, 0.01f, 0.99f));

            var crimson = GodotCrimsonTheme.CrimsonBright;
            DrawDashedLineSegment(fromPt, wpPt, GodotCrimsonTheme.Obsidian, 4.2f, 9f, 6f);
            DrawDashedLineSegment(fromPt, wpPt, crimson, 2.2f, 9f, 6f);

            var pulse = 9f + 4.5f * (MathF.Sin(_pulsePhase * 1.4f) * 0.5f + 0.5f);
            DrawArc(wpPt, pulse, 0f, Mathf.Tau, 28, new Color(crimson.R, crimson.G, crimson.B, 0.85f), 2.0f, true);
            _wpDiamond[0] = wpPt + new Vector2(0f, -7.5f); _wpDiamond[1] = wpPt + new Vector2(7.5f, 0f);
            _wpDiamond[2] = wpPt + new Vector2(0f, 7.5f); _wpDiamond[3] = wpPt + new Vector2(-7.5f, 0f);
            DrawColoredPolygon(_wpDiamond, crimson);
            DrawCircle(wpPt, 2.6f, Colors.White);

            var font = ThemeDB.FallbackFont;
            if (font == null) return;
            var distStr = GodotWaypointSystem.FormatDistance(_waypoints.ComputeDistanceMetersXZ(originXZ));
            var tag = $"◆ {_waypoints.Label.ToUpperInvariant()} · {distStr}";
            var tw = font.GetStringSize(tag, HorizontalAlignment.Left, -1, 10).X + 12f;
            var bx = Math.Clamp(wpPt.X + 12f, rect.Position.X + 6f, rect.End.X - tw - 6f);
            var by = Math.Clamp(wpPt.Y - 12f, rect.Position.Y + 6f, rect.End.Y - 22f);
            DrawRect(new Rect2(bx, by, tw, 18f), new Color(0.06f, 0.03f, 0.05f, 0.92f), true);
            DrawRect(new Rect2(bx, by, tw, 18f), crimson, false, 1.2f);
            DrawString(font, new Vector2(bx + 6f, by + 13f), tag, HorizontalAlignment.Left, -1f, 10, Colors.White);
        }

        private void DrawDashedLineSegment(Vector2 a, Vector2 b, Color col, float width, float dashPx, float gapPx)
        {
            var len = a.DistanceTo(b);
            if (len < 1f) return;
            var dir = (b - a) / len;
            var step = dashPx + gapPx;
            for (var d = 0f; d < len; d += step)
                DrawLine(a + dir * d, a + dir * MathF.Min(len, d + dashPx), col, width, true);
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
