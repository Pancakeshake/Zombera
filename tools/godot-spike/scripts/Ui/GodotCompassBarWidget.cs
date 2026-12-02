// GodotCompassBarWidget.cs — Milestone G21: Sleek 420x34 zero-allocation custom-drawn (_Draw)
// Crimson Containment top-center tactical compass strip mounted on Flush HUD (toggles with [N]).
// Tracks ZomberaCameraController.YawRad with cardinal/intercardinal ticks and collision-free live
// distance POI markers: RTS Waypoint (emerald diamond), Bunkers (amber shield), Base (gold square), Outbreak (crimson chevron).

using System;
using System.Collections.Generic;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed record CompassBarSelfTestResult(bool Ok, int BearingDeg, int PoiMarkers)
    {
        public string FormatSmokeLine() => $"[CompassBar] SelfTest={(Ok ? "PASS" : "FAIL")} BearingDeg={BearingDeg} PoiMarkers={PoiMarkers}";
    }

    public sealed partial class GodotCompassBarWidget : Control
    {
        private const float BarW = 420f, BarH = 34f, HalfW = BarW * 0.5f, HalfFovDeg = 75f, PxPerDeg = HalfW / HalfFovDeg;
        private const float RefreshIntervalSec = 0.08f;

        private static readonly string[] Cardinals = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        private static readonly Color ColBg = new(0.043f, 0.047f, 0.058f, 0.90f);
        private static readonly Color ColTick = new(0.75f, 0.78f, 0.84f, 0.42f), ColTickMaj = new(0.90f, 0.92f, 0.96f, 0.82f);
        private static readonly Color ColWp = new(0.18f, 0.94f, 0.58f, 1f), ColBnk = new(1.0f, 0.56f, 0.16f, 1f);
        private static readonly Color ColBase = new(0.96f, 0.76f, 0.24f, 1f), ColOutbreak = new(0.95f, 0.22f, 0.28f, 1f);

        private enum PoiKind : byte { GpsWaypoint, Waypoint, Bunker, Base, Outbreak }
        private readonly struct PoiMarker
        {
            public readonly PoiKind Kind; public readonly float BearingDeg; public readonly string Tag;
            public PoiMarker(PoiKind kind, float bearingDeg, string tag) { Kind = kind; BearingDeg = bearingDeg; Tag = tag; }
        }

        private readonly List<PoiMarker> _pois = new(12);
        private readonly List<Vector2> _bunkerPts = new(8), _zombiePts = new(128);
        private readonly Vector2[] _diamond = new Vector2[4], _shield = new Vector2[5], _chev = new Vector2[3];
        private readonly float[] _usedL = new float[14], _usedR = new float[14];

        private ZomberaMain _host;
        private PanelContainer _frame;
        private CompassCanvas _canvas;
        private float _bearingDeg, _accumSec;

        public float CurrentBearingDeg => _bearingDeg;
        public int ActivePoiCount => _pois.Count;

        public void Initialize(ZomberaMain host)
        {
            _host = host; Name = "TacticalCompassHost"; MouseFilter = MouseFilterEnum.Ignore; SetAnchorsPreset(LayoutPreset.FullRect);
            var hudLayer = host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
            if (hudLayer != null) hudLayer.AddChild(this);
            else { var fb = new CanvasLayer { Name = "TacticalCompassLayer", Layer = 3 }; host.AddChild(fb); fb.AddChild(this); }

            _frame = new PanelContainer
            {
                Name = "TacticalCompassPanel", AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0f, AnchorBottom = 0f,
                OffsetLeft = -(BarW * 0.5f + 4f), OffsetRight = BarW * 0.5f + 4f, OffsetTop = 48f, OffsetBottom = 48f + BarH + 6f,
                MouseFilter = MouseFilterEnum.Ignore
            };
            _frame.AddThemeStyleboxOverride("panel", CT.MakeBox(ColBg, CT.Crimson, 1, 2, 4, 2, 2));
            AddChild(_frame);
            _canvas = new CompassCanvas(this) { CustomMinimumSize = new Vector2(BarW, BarH), ClipContents = true };
            _frame.AddChild(_canvas);
            SyncFromCamera(); RefreshPois();
        }

        public void Tick(float dt)
        {
            if (_host == null || _frame == null) return;
            SyncVisibility();
            if (!_frame.Visible) return;
            SyncFromCamera();
            _accumSec += dt;
            if (_accumSec >= RefreshIntervalSec) { _accumSec = 0f; RefreshPois(); }
            _canvas.QueueRedraw();
        }

        public CompassBarSelfTestResult RunHeadlessSelfTest()
        {
            if (_host == null) return new CompassBarSelfTestResult(false, 0, 0);
            SyncFromCamera(); RefreshPois();
            var cardOk = MathF.Abs(BearingToXZ(0f, -10f) - 0f) < 0.01f && MathF.Abs(BearingToXZ(10f, 0f) - 90f) < 0.01f
                && MathF.Abs(BearingToXZ(0f, 10f) - 180f) < 0.01f && MathF.Abs(BearingToXZ(-10f, 0f) - 270f) < 0.01f
                && MathF.Abs(WrapSigned180(350f - 10f) - (-20f)) < 0.01f;
            return new CompassBarSelfTestResult(cardOk && _frame != null && _canvas != null && _pois.Count >= 1, Mathf.RoundToInt(_bearingDeg) % 360, _pois.Count);
        }

        private void SyncVisibility()
        {
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            // Compass stays up independently of the dev-only TacticalMinimap (#07 A3) — only menus/panels hide it.
            _frame.Visible = pt?.IsMenuActive != true && !(pt?.CrimsonUi != null && pt.CrimsonUi.ActivePanelIndex >= 0);
        }

        private void SyncFromCamera() => _bearingDeg = Wrap360(-Mathf.RadToDeg(_host?.CameraController?.YawRad ?? 0f));

        private void RefreshPois()
        {
            _pois.Clear();
            var origin = _host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero;
            var gps = _host?.Waypoints;
            if (gps is { HasWaypoint: true })
            {
                var d = gps.WorldXZ - origin;
                var distStr = GodotWaypointSystem.FormatDistance(d.Length());
                var nm = gps.Label.Length > 16 ? gps.Label.Substring(0, 16).TrimEnd() : gps.Label;
                _pois.Add(new PoiMarker(PoiKind.GpsWaypoint, BearingToXZ(d.X, d.Y), $"{nm.ToUpperInvariant()} {distStr}"));
            }
            var rts = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RtsOverlay;
            if (rts is { MarkerActive: true }) AddPoi(PoiKind.Waypoint, origin, rts.ActiveTargetXZ, "WP");

            _bunkerPts.Clear();
            _host?.Landscaping?.Adapter?.Bunkers?.CopyBunkerPositions(_bunkerPts);
            if (_bunkerPts.Count > 0) AddNearestPoi(PoiKind.Bunker, origin, _bunkerPts, "BNK");

            var pieces = _host?.SimHost?.GetPlaytestState()?.Base?.PlacedPieces;
            if (pieces != null && pieces.Count > 0)
            {
                var sum = Vector2.Zero;
                for (var i = 0; i < pieces.Count; i++) sum += new Vector2(pieces[i].X, pieces[i].Z);
                AddPoi(PoiKind.Base, origin, sum / pieces.Count, "BASE");
            }
            TryAddOutbreakPoi(origin);
        }

        private void TryAddOutbreakPoi(Vector2 origin)
        {
            var ob = _host?.OutbreakHeatmap;
            if (ob != null)
            {
                var cells = ob.HeatCells; var dim = Crowd.GodotOutbreakHeatmapBridge.GridDim;
                var cellM = Crowd.GodotOutbreakHeatmapBridge.CellSizeMeters;
                var ox = ob.CenterX - Crowd.GodotOutbreakHeatmapBridge.SectorSpanMeters * 0.5f;
                var oz = ob.CenterZ - Crowd.GodotOutbreakHeatmapBridge.SectorSpanMeters * 0.5f;
                var bestH = 0.20f; var bestPos = Vector2.Zero; var found = false;
                for (var gz = 0; gz < dim; gz++)
                    for (var gx = 0; gx < dim; gx++)
                    {
                        var h = cells[gz * dim + gx]; if (h <= bestH) continue;
                        bestH = h; bestPos = new Vector2(ox + (gx + 0.5f) * cellM, oz + (gz + 0.5f) * cellM); found = true;
                    }
                if (found) { AddPoi(PoiKind.Outbreak, origin, bestPos, "OUTBREAK"); return; }
            }
            _zombiePts.Clear();
            if (_host?.Subsystems?.ActorSystem is GodotRealActorSystem real) real.Characters.CopyRenderedZombieXZ(_zombiePts);
            if (_zombiePts.Count > 0) AddNearestPoi(PoiKind.Outbreak, origin, _zombiePts, "HORDE");
        }

        private void AddNearestPoi(PoiKind kind, Vector2 origin, List<Vector2> pts, string tag)
        {
            var bestD2 = float.MaxValue; var best = pts[0];
            for (var i = 0; i < pts.Count; i++) { var d2 = (pts[i] - origin).LengthSquared(); if (d2 < bestD2) { bestD2 = d2; best = pts[i]; } }
            AddPoi(kind, origin, best, tag);
        }

        private void AddPoi(PoiKind kind, Vector2 origin, Vector2 target, string tag)
        {
            var d = target - origin; var distM = Mathf.RoundToInt(d.Length());
            if (distM >= 2) _pois.Add(new PoiMarker(kind, BearingToXZ(d.X, d.Y), $"{tag} {distM}m"));
        }

        private void DrawCompass(Control c)
        {
            var font = ThemeDB.FallbackFont;
            c.DrawLine(new Vector2(6f, 15.5f), new Vector2(BarW - 6f, 15.5f), new Color(1f, 1f, 1f, 0.08f), 1f);
            var startDeg = MathF.Floor((_bearingDeg - HalfFovDeg) / 5f) * 5f;
            for (var deg = startDeg; deg <= _bearingDeg + HalfFovDeg; deg += 5f)
            {
                var x = HalfW + (deg - _bearingDeg) * PxPerDeg;
                if (x < 4f || x > BarW - 4f) continue;
                var fade = Math.Clamp(1f - MathF.Pow(MathF.Abs(x - HalfW) / HalfW, 3f), 0.15f, 1f);
                var norm = ((int)MathF.Round(deg) % 360 + 360) % 360;
                var isCard = norm % 45 == 0; var isMaj = norm % 15 == 0;
                var col = isCard ? CT.Bone : (isMaj ? ColTickMaj : ColTick);
                c.DrawLine(new Vector2(x, BarH - (isCard ? 7f : (isMaj ? 5f : 3f))), new Vector2(x, BarH), new Color(col.R, col.G, col.B, col.A * fade), isCard ? 1.5f : 1f);
                if (!isCard) continue;
                var lbl = Cardinals[norm / 45]; var lCol = norm == 0 ? CT.CrimsonBright : CT.Bone;
                c.DrawString(font, new Vector2(x - (lbl.Length > 1 ? 7f : 3.5f), BarH - 8.5f), lbl, HorizontalAlignment.Left, -1, norm % 90 == 0 ? 10 : 9, new Color(lCol.R, lCol.G, lCol.B, fade));
            }

            DrawPoiMarkers(c, font);
            var hdg = $"{Mathf.RoundToInt(_bearingDeg) % 360:000}°";
            c.DrawRect(new Rect2(HalfW - 19f, 1f, 38f, 13f), new Color(0.08f, 0.04f, 0.06f, 0.96f), true);
            c.DrawRect(new Rect2(HalfW - 19f, 1f, 38f, 13f), CT.Crimson, false, 1f);
            c.DrawString(font, new Vector2(HalfW - 12f, 11f), hdg, HorizontalAlignment.Left, -1, 10, CT.Bone);
            c.DrawLine(new Vector2(HalfW, 14f), new Vector2(HalfW, 19f), CT.CrimsonBright, 1.6f);
        }

        private void DrawPoiMarkers(Control c, Font font)
        {
            var usedCount = 1;
            _usedL[0] = HalfW - 23f; _usedR[0] = HalfW + 23f;

            for (var i = 0; i < _pois.Count; i++)
            {
                var p = _pois[i];
                var delta = WrapSigned180(p.BearingDeg - _bearingDeg);
                var offEdge = MathF.Abs(delta) > HalfFovDeg - 4f;
                var x = HalfW + Math.Clamp(delta, -(HalfFovDeg - 4f), HalfFovDeg - 4f) * PxPerDeg;
                var col = p.Kind switch { PoiKind.GpsWaypoint => CT.CrimsonBright, PoiKind.Waypoint => ColWp, PoiKind.Bunker => ColBnk, PoiKind.Base => ColBase, _ => ColOutbreak };
                if (offEdge)
                {
                    DrawPoiGlyph(c, p.Kind, new Vector2(x, 7.5f), new Color(col.R, col.G, col.B, p.Kind == PoiKind.GpsWaypoint ? 0.96f : 0.62f));
                    if (p.Kind == PoiKind.GpsWaypoint)
                    {
                        var edgeLbl = delta > 0f ? $"{p.Tag} ▶" : $"◀ {p.Tag}";
                        var ew = font.GetStringSize(edgeLbl, HorizontalAlignment.Left, -1, 9).X;
                        var ex = delta > 0f ? BarW - ew - 14f : 14f;
                        c.DrawString(font, new Vector2(ex, 11f), edgeLbl, HorizontalAlignment.Left, -1, 9, col);
                        if (usedCount < _usedL.Length) { _usedL[usedCount] = ex - 4f; _usedR[usedCount] = ex + ew + 4f; usedCount++; }
                    }
                    continue;
                }

                var totalW = 14f + font.GetStringSize(p.Tag, HorizontalAlignment.Left, -1, 9).X;
                var bx = ResolveBadgeX(x - totalW * 0.5f, totalW, usedCount, out var hasRoom);
                if (hasRoom && usedCount < _usedL.Length)
                {
                    DrawPoiGlyph(c, p.Kind, new Vector2(bx + 5f, 7.5f), col);
                    c.DrawString(font, new Vector2(bx + 12f, 11f), p.Tag, HorizontalAlignment.Left, -1, 9, col);
                    _usedL[usedCount] = bx - 4f; _usedR[usedCount] = bx + totalW + 4f; usedCount++;
                }
                else DrawPoiGlyph(c, p.Kind, new Vector2(x, 7.5f), col);
            }
        }

        private float ResolveBadgeX(float idealX, float w, int usedCount, out bool ok)
        {
            var x0 = Math.Clamp(idealX, 4f, BarW - w - 4f);
            if (FitsSlot(x0, w, usedCount)) { ok = true; return x0; }
            for (var step = 6f; step <= 140f; step += 6f)
            {
                if (FitsSlot(x0 + step, w, usedCount)) { ok = true; return x0 + step; }
                if (FitsSlot(x0 - step, w, usedCount)) { ok = true; return x0 - step; }
            }
            ok = false; return x0;
        }

        private bool FitsSlot(float x, float w, int usedCount)
        {
            if (x < 4f || x + w > BarW - 4f) return false;
            for (var i = 0; i < usedCount; i++) if (x + w > _usedL[i] && x < _usedR[i]) return false;
            return true;
        }

        private void DrawPoiGlyph(Control c, PoiKind kind, Vector2 pt, Color col)
        {
            if (kind == PoiKind.Waypoint || kind == PoiKind.GpsWaypoint)
            {
                var r = kind == PoiKind.GpsWaypoint ? 4.8f : 4.2f;
                _diamond[0] = pt + new Vector2(0, -r); _diamond[1] = pt + new Vector2(r, 0);
                _diamond[2] = pt + new Vector2(0, r); _diamond[3] = pt + new Vector2(-r, 0);
                c.DrawColoredPolygon(_diamond, col);
                if (kind == PoiKind.GpsWaypoint) c.DrawCircle(pt, 1.5f, Colors.White);
            }
            else if (kind == PoiKind.Bunker)
            {
                _shield[0] = pt + new Vector2(-3.8f, -3.8f); _shield[1] = pt + new Vector2(3.8f, -3.8f);
                _shield[2] = pt + new Vector2(3.8f, 0.5f); _shield[3] = pt + new Vector2(0, 4.5f); _shield[4] = pt + new Vector2(-3.8f, 0.5f);
                c.DrawColoredPolygon(_shield, col);
            }
            else if (kind == PoiKind.Base) c.DrawRect(new Rect2(pt.X - 3.4f, pt.Y - 3.4f, 6.8f, 6.8f), col, true);
            else { _chev[0] = pt + new Vector2(-4.2f, -2.6f); _chev[1] = pt + new Vector2(0, 3.6f); _chev[2] = pt + new Vector2(4.2f, -2.6f); c.DrawPolyline(_chev, col, 1.9f, true); }
        }

        private static float BearingToXZ(float dx, float dz) => Wrap360(Mathf.RadToDeg(MathF.Atan2(dx, -dz)));
        private static float Wrap360(float deg) { var m = deg % 360f; return m < 0f ? m + 360f : m; }
        private static float WrapSigned180(float deg) { var m = (deg + 180f) % 360f; if (m < 0f) m += 360f; return m - 180f; }

        private sealed partial class CompassCanvas : Control
        {
            private readonly GodotCompassBarWidget _owner;
            public CompassCanvas(GodotCompassBarWidget owner) { _owner = owner; MouseFilter = MouseFilterEnum.Ignore; }
            public override void _Draw() => _owner.DrawCompass(this);
        }
    }
}
