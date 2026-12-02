// GodotTacticalMinimap.cs — Milestone G16: Zero-allocation custom-drawn (_Draw) 200x200 Crimson
// Containment dev-only tactical radar (top-right, HIDDEN by default, toggle Ctrl+Shift+N, zoom 60/120/240 m).
// Renders cached nearby roads & buildings, outbreak heat underlay, player/squad/zombie/base/bunker/
// floodlight markers, active RTS waypoint ring; LMB pans camera, RMB dispatches live RTS MoveTo.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed record TacticalMinimapSelfTestResult(bool Ok, int Roads, int Buildings, int ZoomM)
    {
        public string FormatSmokeLine() => $"[TacticalMinimap] SelfTest={(Ok ? "PASS" : "FAIL")} Roads={Roads} Buildings={Buildings} ZoomM={ZoomM}";
    }

    public sealed partial class GodotTacticalMinimap : Control
    {
        private const float MapPx = 200f, HalfPx = MapPx * 0.5f, RefreshIntervalSec = 0.12f, CacheMoveThresholdSq = 400f;
        private static readonly float[] ZoomRadiiM = { 60f, 120f, 240f };

        private static readonly Color ColBg = new(0.043f, 0.047f, 0.058f, 0.96f), ColGrid = new(1f, 1f, 1f, 0.065f);
        private static readonly Color ColRoad = new(0.38f, 0.43f, 0.50f, 0.92f), ColRoadMajor = new(0.55f, 0.61f, 0.70f, 0.96f);
        private static readonly Color ColBldgFill = new(0.15f, 0.18f, 0.23f, 0.94f), ColBldgEdge = new(0.35f, 0.40f, 0.48f, 0.90f);
        private static readonly Color ColPlayer = new(0.22f, 0.90f, 0.50f, 1f), ColSquad = new(0.24f, 0.78f, 0.98f, 1f);
        private static readonly Color ColZombie = new(0.92f, 0.19f, 0.26f, 0.96f), ColBase = new(0.95f, 0.68f, 0.22f, 0.98f);
        private static readonly Color ColBunker = new(1.0f, 0.50f, 0.14f, 1f), ColFlood = new(1.0f, 0.92f, 0.54f, 0.96f);
        private static readonly Color ColRts = new(0.18f, 0.94f, 0.58f, 0.96f);

        private readonly List<RoadPolyline> _cachedRoads = new(256);
        private readonly List<WorldSimBuildingMeta> _cachedBuildings = new(256);
        private readonly List<Vector2> _basePts = new(32), _bunkerPts = new(8), _floodPts = new(8), _zombiePts = new(128);
        private readonly Vector2[] _quadPts = new Vector2[4], _quadLoop = new Vector2[5];
        private readonly Vector2[] _arrowPts = new Vector2[3], _arrowLoop = new Vector2[4];

        private ZomberaMain _host;
        private PanelContainer _frame;
        private MinimapCanvas _canvas;
        private Label _zoomLbl, _coordLbl;
        private int _zoomIdx = 1;
        private bool _userEnabled; // #07 A3: hidden by default in real play; dev-only radar via Ctrl+Shift+N.
        private Vector2 _centerXZ, _cacheCenterXZ = new(float.NaN, float.NaN);
        private Vector2? _ownedHomeXZ;
        private float _cacheZoomM = -1f, _accumSec, _pulseSec, _playerYawRad;

        public bool IsUserEnabled => _userEnabled;
        public float ZoomRadiusMeters => ZoomRadiiM[_zoomIdx];
        public int CachedRoadCount => _cachedRoads.Count;
        public int CachedBuildingCount => _cachedBuildings.Count;

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            Name = "TacticalMinimapHost";
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);

            var hudLayer = host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
            if (hudLayer != null) hudLayer.AddChild(this);
            else { var fb = new CanvasLayer { Name = "TacticalMinimapLayer", Layer = 3 }; host.AddChild(fb); fb.AddChild(this); }

            BuildFramedWidget();
            _centerXZ = host.CityCenter;
            RefreshSpatialCache(force: true);
        }

        public void SetEnabled(bool enabled) { _userEnabled = enabled; SyncVisibility(); }
        public void SetOwnedHomeMarker(Vector2? worldXZ) { _ownedHomeXZ = worldXZ; _canvas?.QueueRedraw(); }

        public bool HandleInput(InputEvent ev, bool isPlayingState)
        {
            if (ev is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.N
                && key.CtrlPressed && key.ShiftPressed && isPlayingState)
            {
                _userEnabled = !_userEnabled;
                SyncVisibility();
                return true;
            }
            return false;
        }

        public void Tick(float dt)
        {
            if (_host == null || _frame == null) return;
            _pulseSec += dt;
            SyncVisibility();
            if (!_frame.Visible) return;

            _accumSec += dt;
            if (_accumSec < RefreshIntervalSec) return;
            _accumSec = 0f;

            var cam = _host.CameraController;
            var actors = _host.Subsystems?.ActorSystem;
            if (cam != null) _centerXZ = cam.TargetXZ;
            _playerYawRad = actors?.PlayerRoot != null ? actors.PlayerRoot.Rotation.Y : (cam != null ? cam.YawRad + MathF.PI : 0f);

            RefreshSpatialCache(force: false);
            RefreshDynamicMarkers();
            UpdateLabels();
            _canvas.QueueRedraw();
        }

        public TacticalMinimapSelfTestResult RunHeadlessSelfTest()
        {
            if (_host == null) return new TacticalMinimapSelfTestResult(false, 0, 0, 120);
            _centerXZ = _host.CityCenter;
            _zoomIdx = 1;
            RefreshSpatialCache(force: true);
            RefreshDynamicMarkers();

            var probeWorld = _centerXZ + new Vector2(36f, -28f);
            var roundTripOk = (MapToWorld(WorldToMap(probeWorld.X, probeWorld.Y)) - probeWorld).Length() < 0.05f;
            AdjustZoom(-1); var z60 = (int)ZoomRadiusMeters;
            AdjustZoom(2); var z240 = (int)ZoomRadiusMeters;
            AdjustZoom(-1); var z120 = (int)ZoomRadiusMeters;
            var ok = roundTripOk && z60 == 60 && z240 == 240 && z120 == 120 && _frame != null && _canvas != null;
            return new TacticalMinimapSelfTestResult(ok, _cachedRoads.Count, _cachedBuildings.Count, z120);
        }

        private void BuildFramedWidget()
        {
            _frame = new PanelContainer
            {
                Name = "TacticalMinimapPanel", AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 0f, AnchorBottom = 0f,
                OffsetLeft = -222f, OffsetRight = -10f, OffsetTop = 48f, OffsetBottom = 300f, MouseFilter = MouseFilterEnum.Stop
            };
            _frame.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelDeep, CT.Crimson, 1, 2, 6, 5, 2));
            AddChild(_frame);

            var vbox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            vbox.AddThemeConstantOverride("separation", 3);
            _frame.AddChild(vbox);

            var hdr = new HBoxContainer(); hdr.AddThemeConstantOverride("separation", 4);
            vbox.AddChild(hdr);
            var title = CT.MakeLabel("TACTICAL · DEV", 10, CT.CrimsonBright);
            title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            hdr.AddChild(title);
            _zoomLbl = CT.MakeLabel("120m", 10, CT.Bone);
            hdr.AddChild(_zoomLbl);

            var zOut = CT.MakeCompactButton("-", false, 11, 18); zOut.CustomMinimumSize = new Vector2(20, 18);
            zOut.Pressed += () => AdjustZoom(1); hdr.AddChild(zOut);
            var zIn = CT.MakeCompactButton("+", false, 11, 18); zIn.CustomMinimumSize = new Vector2(20, 18);
            zIn.Pressed += () => AdjustZoom(-1); hdr.AddChild(zIn);

            _canvas = new MinimapCanvas(this) { CustomMinimumSize = new Vector2(MapPx, MapPx), ClipContents = true };
            vbox.AddChild(_canvas);
            _coordLbl = CT.MakeLabel("X:0  Z:0", 10, CT.Muted);
            vbox.AddChild(_coordLbl);
        }

        private void SyncVisibility()
        {
            if (_frame == null || _host == null) return;
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var menuOpen = pt?.IsMenuActive == true;
            var panelOpen = pt?.CrimsonUi != null && pt.CrimsonUi.ActivePanelIndex >= 0;
            _frame.Visible = _userEnabled && !menuOpen && !panelOpen;
        }

        private void AdjustZoom(int stepDelta)
        {
            _zoomIdx = Math.Clamp(_zoomIdx + stepDelta, 0, ZoomRadiiM.Length - 1);
            RefreshSpatialCache(force: true);
            UpdateLabels();
            _canvas?.QueueRedraw();
        }

        private void RefreshSpatialCache(bool force)
        {
            var zoom = ZoomRadiusMeters;
            var dx = _centerXZ.X - _cacheCenterXZ.X; var dz = _centerXZ.Y - _cacheCenterXZ.Y;
            if (!force && MathF.Abs(zoom - _cacheZoomM) < 0.1f && dx * dx + dz * dz < CacheMoveThresholdSq) return;

            _cacheCenterXZ = _centerXZ; _cacheZoomM = zoom;
            _cachedRoads.Clear(); _cachedBuildings.Clear();
            var scene = _host?.WorldScene;
            if (scene == null) return;

            var queried = scene.QueryPolylinesNear(_centerXZ.X, _centerXZ.Y, zoom + 45f);
            for (var i = 0; i < queried.Count; i++) _cachedRoads.Add(queried[i]);
            if (scene.Buildings == null) return;
            var rPad = zoom + 28f;
            for (var i = 0; i < scene.Buildings.Count; i++)
            {
                var b = scene.Buildings[i];
                if (MathF.Abs(b.X - _centerXZ.X) <= rPad && MathF.Abs(b.Z - _centerXZ.Y) <= rPad) _cachedBuildings.Add(b);
            }
        }

        private void RefreshDynamicMarkers()
        {
            _basePts.Clear(); _bunkerPts.Clear(); _floodPts.Clear(); _zombiePts.Clear();
            var pieces = _host?.SimHost?.GetPlaytestState()?.Base?.PlacedPieces;
            if (pieces != null) for (var i = 0; i < pieces.Count; i++) _basePts.Add(new Vector2(pieces[i].X, pieces[i].Z));
            _host?.Landscaping?.Adapter?.Bunkers?.CopyBunkerPositions(_bunkerPts);
            _host?.Fortifications?.CopyFloodlightPositions(_floodPts);
            if (_host?.Subsystems?.ActorSystem is GodotRealActorSystem realActors) realActors.Characters.CopyRenderedZombieXZ(_zombiePts);
            if (_zombiePts.Count == 0 && _host?.LastFrame?.Zombies != null)
                for (var i = 0; i < _host.LastFrame.Zombies.Count; i++) _zombiePts.Add(new Vector2(_host.LastFrame.Zombies[i].X, _host.LastFrame.Zombies[i].Z));
        }

        private void UpdateLabels()
        {
            if (_zoomLbl != null) _zoomLbl.Text = $"{(int)ZoomRadiusMeters}m";
            if (_coordLbl == null) return;
            _coordLbl.Text = $"X:{Mathf.RoundToInt(_centerXZ.X)}  Z:{Mathf.RoundToInt(_centerXZ.Y)}  ·  Z:{_zombiePts.Count}  B:{_basePts.Count + _bunkerPts.Count}";
        }

        private Vector2 WorldToMap(float wx, float wz) =>
            new(HalfPx + (wx - _centerXZ.X) * (HalfPx / ZoomRadiusMeters), HalfPx + (wz - _centerXZ.Y) * (HalfPx / ZoomRadiusMeters));

        private Vector2 MapToWorld(Vector2 localPx) =>
            new(_centerXZ.X + (localPx.X - HalfPx) * (ZoomRadiusMeters / HalfPx), _centerXZ.Y + (localPx.Y - HalfPx) * (ZoomRadiusMeters / HalfPx));

        private void HandleCanvasClick(InputEventMouseButton mb)
        {
            if (!mb.Pressed) return;
            var worldXZ = MapToWorld(mb.Position);
            if (mb.ButtonIndex == MouseButton.Left)
            {
                var cam = _host?.CameraController;
                if (cam != null) { cam.JumpTo(worldXZ, cam.Distance); _centerXZ = worldXZ; RefreshSpatialCache(false); UpdateLabels(); _canvas.QueueRedraw(); }
                return;
            }
            if (mb.ButtonIndex == MouseButton.Right)
            {
                var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
                var y = _host?.Landscaping?.SampleModifiedHeight(worldXZ.X, worldXZ.Y) ?? (_host?.WorldScene?.Terrain?.Sample(worldXZ.X, worldXZ.Y) ?? 0f);
                pt?.RtsOverlay?.IssueMoveOrder(new Vector3(worldXZ.X, y, worldXZ.Y), "MoveTo", pt.RtsOverlay.SelectedSquadIndex, _host?.SimHost, pt.AudioBridge);
                _canvas.QueueRedraw();
            }
            else if (mb.ButtonIndex == MouseButton.WheelUp) AdjustZoom(-1);
            else if (mb.ButtonIndex == MouseButton.WheelDown) AdjustZoom(1);
        }

        private void DrawMinimap(Control c)
        {
            c.DrawRect(new Rect2(0, 0, MapPx, MapPx), ColBg, true);
            DrawOutbreakUnderlay(c); DrawGrid(c); DrawRoads(c); DrawBuildings(c);
            DrawFortificationsAndRts(c); DrawGpsWaypoint(c); DrawActors(c); DrawNorthAndBorder(c);
        }

        private void DrawOutbreakUnderlay(Control c)
        {
            var ob = _host?.OutbreakHeatmap;
            if (ob == null) return;
            var cells = ob.HeatCells;
            var cellM = Crowd.GodotOutbreakHeatmapBridge.CellSizeMeters;
            var dim = Crowd.GodotOutbreakHeatmapBridge.GridDim;
            var ox = ob.CenterX - Crowd.GodotOutbreakHeatmapBridge.SectorSpanMeters * 0.5f;
            var oz = ob.CenterZ - Crowd.GodotOutbreakHeatmapBridge.SectorSpanMeters * 0.5f;
            var cellPx = (cellM / ZoomRadiusMeters) * HalfPx;

            for (var gz = 0; gz < dim; gz++)
                for (var gx = 0; gx < dim; gx++)
                {
                    var h = cells[gz * dim + gx];
                    if (h < 0.12f) continue;
                    var p = WorldToMap(ox + gx * cellM, oz + gz * cellM);
                    if (p.X + cellPx < 0f || p.X > MapPx || p.Y + cellPx < 0f || p.Y > MapPx) continue;
                    c.DrawRect(new Rect2(p.X, p.Y, cellPx + 0.5f, cellPx + 0.5f), new Color(0.86f, 0.14f, 0.20f, Math.Clamp(h * 0.34f, 0.05f, 0.34f)), true);
                }
        }

        private void DrawGrid(Control c)
        {
            var stepPx = (50f / ZoomRadiusMeters) * HalfPx;
            var ox = ((HalfPx - ((_centerXZ.X % 50f) / ZoomRadiusMeters) * HalfPx) % stepPx + stepPx) % stepPx;
            var oz = ((HalfPx - ((_centerXZ.Y % 50f) / ZoomRadiusMeters) * HalfPx) % stepPx + stepPx) % stepPx;
            for (var x = ox; x < MapPx; x += stepPx) c.DrawLine(new Vector2(x, 0), new Vector2(x, MapPx), ColGrid, 1f);
            for (var y = oz; y < MapPx; y += stepPx) c.DrawLine(new Vector2(0, y), new Vector2(MapPx, y), ColGrid, 1f);
            c.DrawArc(new Vector2(HalfPx, HalfPx), HalfPx * 0.48f, 0f, MathF.Tau, 32, ColGrid, 1f);
            c.DrawArc(new Vector2(HalfPx, HalfPx), HalfPx * 0.92f, 0f, MathF.Tau, 40, ColGrid, 1f);
        }

        private void DrawRoads(Control c)
        {
            for (var i = 0; i < _cachedRoads.Count; i++)
            {
                var poly = _cachedRoads[i];
                var pts = poly.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var major = poly.widthMeters >= 8.0f;
                var col = major ? ColRoadMajor : ColRoad;
                var w = major ? 2.8f : 1.8f;
                var prev = WorldToMap(pts[0].x, pts[0].y);
                for (var p = 1; p < pts.Count; p++)
                {
                    var cur = WorldToMap(pts[p].x, pts[p].y);
                    c.DrawLine(prev, cur, col, w, true);
                    prev = cur;
                }
            }
        }

        private void DrawBuildings(Control c)
        {
            var scale = HalfPx / ZoomRadiusMeters;
            for (var i = 0; i < _cachedBuildings.Count; i++)
            {
                var b = _cachedBuildings[i];
                var ctr = WorldToMap(b.X, b.Z);
                var hw = MathF.Max(2.2f, b.Width * 0.5f * scale); var hd = MathF.Max(2.2f, b.Depth * 0.5f * scale);
                var cs = MathF.Cos(b.YawRad); var sn = MathF.Sin(b.YawRad);
                _quadPts[0] = ctr + new Vector2(-hw * cs + hd * sn, -hw * sn - hd * cs);
                _quadPts[1] = ctr + new Vector2(hw * cs + hd * sn, hw * sn - hd * cs);
                _quadPts[2] = ctr + new Vector2(hw * cs - hd * sn, hw * sn + hd * cs);
                _quadPts[3] = ctr + new Vector2(-hw * cs - hd * sn, -hw * sn + hd * cs);
                for (var k = 0; k < 4; k++) _quadLoop[k] = _quadPts[k];
                _quadLoop[4] = _quadPts[0];
                c.DrawColoredPolygon(_quadPts, ColBldgFill);
                c.DrawPolyline(_quadLoop, ColBldgEdge, 1f);
            }
        }

        private void DrawFortificationsAndRts(Control c)
        {
            for (var i = 0; i < _basePts.Count; i++) { var p = WorldToMap(_basePts[i].X, _basePts[i].Y); c.DrawRect(new Rect2(p.X - 3.2f, p.Y - 3.2f, 6.4f, 6.4f), ColBase, true); }
            for (var i = 0; i < _bunkerPts.Count; i++)
            {
                var p = WorldToMap(_bunkerPts[i].X, _bunkerPts[i].Y);
                c.DrawRect(new Rect2(p.X - 4.8f, p.Y - 4.8f, 9.6f, 9.6f), ColBunker, false, 1.5f);
                c.DrawCircle(p, 2.4f, ColBunker);
            }
            for (var i = 0; i < _floodPts.Count; i++) { var p = WorldToMap(_floodPts[i].X, _floodPts[i].Y); c.DrawCircle(p, 2.8f, ColFlood); }
            if (_ownedHomeXZ.HasValue)
            {
                var hp = WorldToMap(_ownedHomeXZ.Value.X, _ownedHomeXZ.Value.Y);
                c.DrawRect(new Rect2(hp.X - 4.5f, hp.Y - 4.5f, 9f, 9f), ColPlayer, false, 1.8f);
                c.DrawCircle(hp, 2.6f, ColBase);
            }

            var rts = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RtsOverlay;
            if (rts is not { MarkerActive: true }) return;
            var tgt = WorldToMap(rts.ActiveTargetXZ.X, rts.ActiveTargetXZ.Y);
            var pulseR = 5.5f + (MathF.Sin(_pulseSec * 5f) * 0.5f + 0.5f) * 4.5f;
            c.DrawLine(new Vector2(HalfPx, HalfPx), tgt, new Color(ColRts.R, ColRts.G, ColRts.B, 0.55f), 1.3f, true);
            c.DrawArc(tgt, pulseR, 0f, MathF.Tau, 24, ColRts, 1.6f, true);
            c.DrawCircle(tgt, 2.6f, ColRts);
        }

        private void DrawGpsWaypoint(Control c)
        {
            var wp = _host?.Waypoints;
            if (wp is not { HasWaypoint: true }) return;
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            var fromPx = pr != null ? WorldToMap(pr.GlobalPosition.X, pr.GlobalPosition.Z) : new Vector2(HalfPx, HalfPx);
            var wpPx = WorldToMap(wp.WorldPos.X, wp.WorldPos.Z);
            var delta = wpPx - fromPx;
            var len = delta.Length();
            if (len < 1f) return;

            var dir = delta / len;
            var inBounds = wpPx.X >= 9f && wpPx.X <= MapPx - 9f && wpPx.Y >= 9f && wpPx.Y <= MapPx - 9f;
            var endPx = inBounds ? wpPx : ClampToMinimapEdge(fromPx, dir, 10f);
            var segLen = fromPx.DistanceTo(endPx);
            var col = CT.CrimsonBright;
            for (var d = 0f; d < segLen; d += 10f)
                c.DrawLine(fromPx + dir * d, fromPx + dir * MathF.Min(segLen, d + 5.5f), new Color(col.R, col.G, col.B, 0.85f), 1.6f, true);

            if (inBounds)
            {
                var pulse = 6.5f + (MathF.Sin(_pulseSec * 5f) * 0.5f + 0.5f) * 3.5f;
                c.DrawArc(wpPx, pulse, 0f, MathF.Tau, 20, col, 1.5f, true);
                _quadPts[0] = wpPx + new Vector2(0f, -5.2f); _quadPts[1] = wpPx + new Vector2(5.2f, 0f);
                _quadPts[2] = wpPx + new Vector2(0f, 5.2f); _quadPts[3] = wpPx + new Vector2(-5.2f, 0f);
                c.DrawColoredPolygon(_quadPts, col);
                c.DrawCircle(wpPx, 1.8f, Colors.White);
                return;
            }

            var right = new Vector2(-dir.Y, dir.X);
            _arrowPts[0] = endPx + dir * 5.5f;
            _arrowPts[1] = endPx - dir * 4.5f + right * 4.8f;
            _arrowPts[2] = endPx - dir * 4.5f - right * 4.8f;
            c.DrawColoredPolygon(_arrowPts, col);
            var dist = GodotWaypointSystem.FormatDistance(wp.ComputeDistanceMetersXZ(pr != null ? new Vector2(pr.GlobalPosition.X, pr.GlobalPosition.Z) : _centerXZ));
            var tx = Math.Clamp(endPx.X - 18f, 4f, MapPx - 42f);
            var ty = Math.Clamp(endPx.Y + (endPx.Y < 24f ? 14f : -8f), 14f, MapPx - 6f);
            c.DrawRect(new Rect2(tx - 2f, ty - 10f, 40f, 12f), new Color(0.06f, 0.03f, 0.05f, 0.88f), true);
            c.DrawString(ThemeDB.FallbackFont, new Vector2(tx, ty), dist, HorizontalAlignment.Left, -1, 9, Colors.White);
        }

        private static Vector2 ClampToMinimapEdge(Vector2 from, Vector2 dir, float pad)
        {
            var tMin = float.MaxValue;
            if (dir.X > 1e-4f) tMin = MathF.Min(tMin, (MapPx - pad - from.X) / dir.X);
            else if (dir.X < -1e-4f) tMin = MathF.Min(tMin, (pad - from.X) / dir.X);
            if (dir.Y > 1e-4f) tMin = MathF.Min(tMin, (MapPx - pad - from.Y) / dir.Y);
            else if (dir.Y < -1e-4f) tMin = MathF.Min(tMin, (pad - from.Y) / dir.Y);
            return from + dir * MathF.Max(0f, tMin);
        }

        private void DrawActors(Control c)
        {
            for (var i = 0; i < _zombiePts.Count; i++) c.DrawCircle(WorldToMap(_zombiePts[i].X, _zombiePts[i].Y), 2.5f, ColZombie);
            var f = _host?.LastFrame;
            if (f?.Squad != null)
                for (var i = 0; i < f.Squad.Count; i++)
                {
                    var p = WorldToMap(f.Squad[i].X, f.Squad[i].Z);
                    c.DrawCircle(p, 4.2f, ColBg); c.DrawCircle(p, 3.0f, ColSquad);
                }

            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            var ctr = pr != null ? WorldToMap(pr.GlobalPosition.X, pr.GlobalPosition.Z) : new Vector2(HalfPx, HalfPx);
            var fwd = new Vector2(MathF.Sin(_playerYawRad), MathF.Cos(_playerYawRad));
            var right = new Vector2(-fwd.Y, fwd.X);
            _arrowPts[0] = ctr + fwd * 7.5f; _arrowPts[1] = ctr - fwd * 5.0f + right * 4.8f; _arrowPts[2] = ctr - fwd * 5.0f - right * 4.8f;
            for (var k = 0; k < 3; k++) _arrowLoop[k] = _arrowPts[k];
            _arrowLoop[3] = _arrowPts[0];
            c.DrawColoredPolygon(_arrowPts, ColPlayer);
            c.DrawPolyline(_arrowLoop, Colors.White, 1.1f, true);
        }

        private static void DrawNorthAndBorder(Control c)
        {
            c.DrawRect(new Rect2(HalfPx - 8f, 3f, 16f, 14f), new Color(0.06f, 0.05f, 0.07f, 0.90f), true);
            c.DrawString(ThemeDB.FallbackFont, new Vector2(HalfPx - 4f, 14f), "N", HorizontalAlignment.Left, -1, 11, CT.CrimsonBright);
            c.DrawRect(new Rect2(0.5f, 0.5f, MapPx - 1f, MapPx - 1f), CT.Hairline, false, 1f);
        }

        private sealed partial class MinimapCanvas : Control
        {
            private readonly GodotTacticalMinimap _owner;
            public MinimapCanvas(GodotTacticalMinimap owner) { _owner = owner; MouseFilter = MouseFilterEnum.Stop; }
            public override void _Draw() => _owner.DrawMinimap(this);
            public override void _GuiInput(InputEvent @event)
            {
                if (@event is InputEventMouseButton mb) { _owner.HandleCanvasClick(mb); AcceptEvent(); }
            }
        }
    }
}
