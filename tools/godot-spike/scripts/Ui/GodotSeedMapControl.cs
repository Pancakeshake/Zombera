// GodotSeedMapControl.cs — Reusable custom-drawn (_Draw) interactive pad-free topographic
// & full-route vector atlas shared by Step 02 (GodotSeedPickerView) and [F4] WORLD MAP.
// Zero per-frame allocations in _Draw(). Live world routes, rail, sea lanes & drawing live in .Routes.cs.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly record struct SeedSiteEntry(string Name, string Type, float NormX, float NormZ);

    public readonly record struct MapPropertyPin(
        int BuildingIndex, string Address, string TownName, string ShortTag,
        float NormX, float NormZ, int RequiredWealthTier, bool Eligible, bool ExactMatch);

    public readonly record struct WorldMapRoutesSelfTestResult(
        bool Ok, string ReliefSource, string CanonicalSeed, int Highways, int TownRoads,
        int Railways, int Ports, int SeaLanes, int Bridges, int Tunnels, bool HillshadeOk)
    {
        public string FormatSmokeLine() =>
            $"[WorldMapRoutes] SelfTest={(Ok ? "PASS" : "FAIL")} Relief={ReliefSource} Seed={CanonicalSeed} " +
            $"Highways={Highways} TownRoads={TownRoads} Rail={Railways} Ports={Ports} SeaLanes={SeaLanes} " +
            $"Bridges={Bridges} Tunnels={Tunnels} HillshadeOk={HillshadeOk}";
    }

    public sealed partial class GodotSeedMapControl : Control
    {
        public static readonly string[] LayerLabels = { "ROADS", "RAIL", "PORTS & SEA", "BRIDGES", "TOWNS" };

        private readonly record struct PolylineRecord(int Start, int Count, byte Tier, float Width); // 0=local, 1=arterial, 2=highway
        private readonly record struct LakeRecord(float Cx, float Cz, float Rx, float Rz);
        private readonly record struct SegmentRecord(float X1, float Z1, float X2, float Z2, bool IsBridge);
        private readonly record struct PortEntry(string Name, float NormX, float NormZ);

        private readonly List<SeedSiteEntry> _sites = new(64);
        private readonly List<PolylineRecord> _roads = new(4096);
        private readonly List<PolylineRecord> _rivers = new(16);
        private readonly List<PolylineRecord> _railways = new(16);
        private readonly List<PolylineRecord> _seaLanes = new(12);
        private readonly List<LakeRecord> _lakes = new(8);
        private readonly List<SegmentRecord> _crossings = new(48);
        private readonly List<PortEntry> _ports = new(12);
        private readonly List<Vector2> _railStations = new(16);
        private readonly List<Rect2> _labelBoxes = new(64);
        private readonly List<MapPropertyPin> _propertyPins = new(32);
        private readonly Vector2[] _scratchLine = new Vector2[512];
        private readonly bool[] _layers = { true, true, true, true, true };
        private int _selectedPropertyBuildingIdx = -1;
        private Vector2? _pendingFocusNorm;
        private float _pendingFocusZoom = 1.0f;

        private Vector2[] _roadPts = Array.Empty<Vector2>();
        private Vector2[] _riverPts = Array.Empty<Vector2>();
        private Vector2[] _railPts = Array.Empty<Vector2>();
        private Vector2[] _seaPts = Array.Empty<Vector2>();
        private float[] _jsonElev = Array.Empty<float>();
        private int _jsonElevRes;
        private float _worldW = 12000f, _worldH = 12000f;
        private Texture2D _reliefTex;
        private LoadedWorldSimScene _liveScene;
        private ResolvedGameStart _liveGameStart;
        private GodotWaypointSystem _waypoints;
        private Vector2? _livePlayerXZ;
        private int _mapStyle;
        private float _zoom = 1.0f, _pulseAccum, _pulsePhase;
        private Vector2 _panOffset = Vector2.Zero, _dragStartPos;
        private bool _dragging, _movedDuringDrag;

        public event Action<string, Vector2, string> SiteSelected;
        public event Action<Vector2, string, string> WaypointClicked;
        public event Action<int> PropertyPinClicked;

        public bool EnableWaypointClick { get; set; }
        public float WorldWidthM => _worldW;
        public float WorldHeightM => _worldH;

        public string ActiveSeedId { get; private set; } = "seed-1";
        public string CanonicalSeedId { get; private set; } = "seed-1";
        public string ReliefSourceKind { get; private set; } = "none";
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

        public bool IsLayerEnabled(int layerIdx) => layerIdx >= 0 && layerIdx < _layers.Length && _layers[layerIdx];

        public bool ToggleLayer(int layerIdx)
        {
            if (layerIdx < 0 || layerIdx >= _layers.Length) return false;
            _layers[layerIdx] = !_layers[layerIdx];
            QueueRedraw();
            return _layers[layerIdx];
        }

        public void LoadSeed(string repoRoot, string seedId, LoadedWorldSimScene liveScene = null)
        {
            ActiveSeedId = string.IsNullOrWhiteSpace(seedId) ? "seed-1" : seedId.Trim();
            CanonicalSeedId = GodotTopographicMapCache.NormalizeSeedId(ActiveSeedId);
            var relief = GodotTopographicMapCache.LoadPadFreeRelief(repoRoot, ActiveSeedId);
            _reliefTex = relief.Texture;
            ReliefSourceKind = relief.SourceKind;
            _liveScene = liveScene;

            ClearAllRouteData();
            if (liveScene != null) BuildFromLiveWorldScene(liveScene);
            else ParseSeedJson(GodotTopographicMapCache.ResolveSeedJsonPath(repoRoot, ActiveSeedId));

            ApplyRealTownNames();
            BuildDerivedRailAndMaritimeNetworks();
            BuildMapRoadBatches();
            UpdateCountsText();
            ResetView();
            if (_sites.Count > 0) { SelectedSiteName = _sites[0].Name; SelectedNormXZ = new Vector2(_sites[0].NormX, _sites[0].NormZ); }
            QueueRedraw();
        }

        public void BindLiveWorldScene(LoadedWorldSimScene scene, ResolvedGameStart gameStart = null, Vector2? playerXZ = null)
        {
            _liveGameStart = gameStart;
            _livePlayerXZ = playerXZ;
            if (scene != null && !ReferenceEquals(_liveScene, scene))
            {
                _liveScene = scene;
                ClearAllRouteData();
                BuildFromLiveWorldScene(scene);
                ApplyRealTownNames();
                BuildDerivedRailAndMaritimeNetworks();
                BuildMapRoadBatches();
                UpdateCountsText();
                if (_sites.Count > 0) { SelectedSiteName = _sites[0].Name; SelectedNormXZ = new Vector2(_sites[0].NormX, _sites[0].NormZ); }
            }
            QueueRedraw();
        }

        public void BindWaypointSystem(GodotWaypointSystem waypoints)
        {
            if (_waypoints != null) _waypoints.WaypointChanged -= OnWaypointSystemChanged;
            _waypoints = waypoints;
            if (_waypoints != null)
            {
                _waypoints.WaypointChanged += OnWaypointSystemChanged;
                PushQuickTargetsToWaypoints();
            }
            QueueRedraw();
        }

        private void OnWaypointSystemChanged()
        {
            if (GodotObject.IsInstanceValid(this)) QueueRedraw();
        }

        public void UpdateLiveMarkers(ResolvedGameStart gameStart, Vector2? playerXZ)
        {
            _liveGameStart = gameStart;
            _livePlayerXZ = playerXZ;
            if (IsVisibleInTree()) QueueRedraw();
        }

        public void ResetView() { _pendingFocusNorm = null; _zoom = 1.0f; _panOffset = Vector2.Zero; QueueRedraw(); }
        public Rect2 GetCurrentMapRect() => ComputeMapRect();

        public void SetPropertyPins(IReadOnlyList<MapPropertyPin> pins, int selectedBuildingIdx, Vector2? selectedNormXZ = null)
        {
            _propertyPins.Clear();
            if (pins != null)
                for (var i = 0; i < pins.Count; i++) _propertyPins.Add(pins[i]);
            _selectedPropertyBuildingIdx = selectedBuildingIdx;
            if (selectedNormXZ.HasValue)
                SelectedNormXZ = new Vector2(Math.Clamp(selectedNormXZ.Value.X, 0.01f, 0.99f), Math.Clamp(selectedNormXZ.Value.Y, 0.01f, 0.99f));
            QueueRedraw();
        }

        public void ClearPropertyPins()
        {
            _propertyPins.Clear();
            _selectedPropertyBuildingIdx = -1;
            QueueRedraw();
        }

        public void FocusOnNormalizedPoint(float normX, float normZ, float targetZoom = 3.0f, string label = null)
        {
            var nx = Math.Clamp(normX, 0.01f, 0.99f);
            var nz = Math.Clamp(normZ, 0.01f, 0.99f);
            SelectedNormXZ = new Vector2(nx, nz);
            if (!string.IsNullOrWhiteSpace(label)) SelectedSiteName = label;
            var z = Math.Clamp(targetZoom, 1.0f, 8.0f);
            if (Size.X < 10f || Size.Y < 10f)
            {
                _pendingFocusNorm = SelectedNormXZ;
                _pendingFocusZoom = z;
                QueueRedraw();
                return;
            }
            ApplyFocusNow(nx, nz, z);
            QueueRedraw();
        }

        private void ApplyFocusNow(float nx, float nz, float zoom)
        {
            _zoom = Math.Clamp(zoom, 1.0f, 8.0f);
            var side = MathF.Min(Size.X, Size.Y) * _zoom;
            _panOffset = new Vector2((0.5f - nx) * side, (nz - 0.5f) * side);
            ClampPan();
        }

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

        public override void _Draw()
        {
            if (_pendingFocusNorm.HasValue && Size.X >= 10f && Size.Y >= 10f)
            {
                var p = _pendingFocusNorm.Value;
                _pendingFocusNorm = null;
                ApplyFocusNow(p.X, p.Y, _pendingFocusZoom);
            }
            DrawRect(new Rect2(Vector2.Zero, Size), _mapStyle == 2 ? new Color(0.14f, 0.13f, 0.11f) : GodotCrimsonTheme.Obsidian, true);
            var rect = ComputeMapRect();
            if (_reliefTex != null)
            {
                var tint = _mapStyle == 1 ? new Color(0.42f, 0.48f, 0.56f) : (_mapStyle == 2 ? new Color(0.95f, 0.90f, 0.78f) : Colors.White);
                DrawTextureRect(_reliefTex, rect, false, tint);
            }
            DrawWaterLayer(rect);
            if (_layers[2]) DrawSeaLanesAndPorts(rect);
            if (_layers[0]) DrawRoadNetwork(rect);
            if (_layers[1]) DrawRailwayNetwork(rect);
            if (_layers[3]) DrawCrossings(rect);
            if (_layers[4]) DrawSitesAndLabels(rect);
            DrawLiveGameplayMarkers(rect);
            DrawFogOfWarOverlay(rect);
            DrawPropertyPins(rect);
            DrawSelectedPin(rect);
            DrawGpsWaypointRoute(rect);
            DrawWaypointPulseBeacon(rect);
            DrawLegendOverlay();
            DrawRect(rect, GodotCrimsonTheme.Hairline, false, 1f);
        }

        private void HandleMouseButton(InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed) { ApplyZoom(1.22f, mb.Position); return; }
            if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed) { ApplyZoom(1f / 1.22f, mb.Position); return; }
            if (mb.ButtonIndex != MouseButton.Left) return;
            if (mb.Pressed) { _dragging = true; _movedDuringDrag = false; _dragStartPos = mb.Position; return; }
            _dragging = false;
            if (!_movedDuringDrag)
            {
                if (EnableWaypointClick) TryPlotWaypointAt(mb.Position);
                else TryPickSiteAt(mb.Position);
            }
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
            if (TryPickPropertyPinAt(rect, screenPos)) return;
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

        private bool TryPickPropertyPinAt(Rect2 rect, Vector2 screenPos)
        {
            if (_propertyPins.Count == 0) return false;
            var bestEligible = -1; var bestEligSq = 16f * 16f;
            var bestLocked = -1; var bestLockSq = 14f * 14f;
            for (var i = 0; i < _propertyPins.Count; i++)
            {
                var p = _propertyPins[i];
                var dSq = NormToScreen(rect, p.NormX, p.NormZ).DistanceSquaredTo(screenPos);
                if (p.Eligible && dSq < bestEligSq) { bestEligSq = dSq; bestEligible = i; }
                else if (!p.Eligible && dSq < bestLockSq) { bestLockSq = dSq; bestLocked = i; }
            }
            var hitIdx = bestEligible >= 0 ? bestEligible : bestLocked;
            if (hitIdx < 0) return false;
            PropertyPinClicked?.Invoke(_propertyPins[hitIdx].BuildingIndex);
            return true;
        }

        private void ApplyRealTownNames()
        {
            for (var i = 0; i < _sites.Count; i++)
            {
                var s = _sites[i];
                var real = GodotTownNameResolver.ResolveDisplayName(CanonicalSeedId, s.Name, i);
                if (real != s.Name) _sites[i] = s with { Name = real };
            }
        }

        private void ClearAllRouteData()
        {
            _sites.Clear(); _roads.Clear(); _rivers.Clear(); _lakes.Clear(); _crossings.Clear();
            _railways.Clear(); _seaLanes.Clear(); _ports.Clear(); _railStations.Clear();
            _propertyPins.Clear(); _selectedPropertyBuildingIdx = -1; _pendingFocusNorm = null;
            _roadPts = Array.Empty<Vector2>(); _riverPts = Array.Empty<Vector2>();
            _railPts = Array.Empty<Vector2>(); _seaPts = Array.Empty<Vector2>();
            _jsonElev = Array.Empty<float>(); _jsonElevRes = 0;
            _worldW = 12000f; _worldH = 12000f;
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
            if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;
            _worldW = MathF.Max(1f, ReadF(root, "worldW", 12000f));
            _worldH = MathF.Max(1f, ReadF(root, "worldH", 12000f));
            if (root.TryGetProperty("sites", out var sitesEl))
                foreach (var s in sitesEl.EnumerateArray())
                    _sites.Add(new SeedSiteEntry(ReadStr(s, "n", "Site"), ReadStr(s, "t", "Town"), ReadF(s, "x", 0f) / _worldW, ReadF(s, "z", 0f) / _worldH));

            var roadFlat = new List<Vector2>(2048);
            ParseJsonRoadsAndStreets(root, roadFlat);
            _roadPts = roadFlat.ToArray();
            _riverPts = ParseSimplePolylines(root, "rivers", _rivers);
            ParseLakesCrossingsAndElev(root);
        }

        private void ParseJsonRoadsAndStreets(JsonElement root, List<Vector2> flat)
        {
            if (root.TryGetProperty("roads", out var roadsEl))
            {
                foreach (var item in roadsEl.EnumerateArray())
                {
                    if (!item.TryGetProperty("p", out var pArr) || pArr.ValueKind != JsonValueKind.Array) continue;
                    var start = flat.Count;
                    for (var i = 0; i + 1 < pArr.GetArrayLength(); i += 2)
                        flat.Add(new Vector2(pArr[i].GetSingle() / _worldW, pArr[i + 1].GetSingle() / _worldH));
                    if (flat.Count - start >= 2)
                        _roads.Add(new PolylineRecord(start, flat.Count - start, (byte)(ReadStr(item, "c", "") == "H" ? 2 : 1), ReadF(item, "w", 6f)));
                }
            }
            if (!root.TryGetProperty("streets", out var stEl)) return;
            foreach (var s in stEl.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Array || s.GetArrayLength() < 4) continue;
                var start = flat.Count;
                flat.Add(new Vector2(s[0].GetSingle() / _worldW, s[1].GetSingle() / _worldH));
                flat.Add(new Vector2(s[2].GetSingle() / _worldW, s[3].GetSingle() / _worldH));
                _roads.Add(new PolylineRecord(start, 2, 0, s.GetArrayLength() >= 5 ? s[4].GetSingle() : 6f));
            }
        }

        private Vector2[] ParseSimplePolylines(JsonElement root, string prop, List<PolylineRecord> outRecs)
        {
            if (!root.TryGetProperty(prop, out var arr)) return Array.Empty<Vector2>();
            var flat = new List<Vector2>(256);
            foreach (var item in arr.EnumerateArray())
            {
                if (!item.TryGetProperty("p", out var pArr) || pArr.ValueKind != JsonValueKind.Array) continue;
                var start = flat.Count;
                for (var i = 0; i + 1 < pArr.GetArrayLength(); i += 2)
                    flat.Add(new Vector2(pArr[i].GetSingle() / _worldW, pArr[i + 1].GetSingle() / _worldH));
                if (flat.Count - start >= 2) outRecs.Add(new PolylineRecord(start, flat.Count - start, 0, ReadF(item, "w", 6f)));
            }
            return flat.ToArray();
        }

        private void ParseLakesCrossingsAndElev(JsonElement root)
        {
            if (root.TryGetProperty("lakes", out var lakesEl))
                foreach (var lk in lakesEl.EnumerateArray())
                    _lakes.Add(new LakeRecord(ReadF(lk, "cx", 0f) / _worldW, ReadF(lk, "cz", 0f) / _worldH, ReadF(lk, "bw", 400f) / _worldW, ReadF(lk, "bh", 400f) / _worldH));
            ParseSegments(root, "tunnels", false);
            ParseSegments(root, "crossings", true);
            _jsonElevRes = ReadInt(root, "elevRes");
            if (_jsonElevRes > 2 && root.TryGetProperty("elev", out var elevEl) && elevEl.ValueKind == JsonValueKind.Array)
            {
                _jsonElev = new float[elevEl.GetArrayLength()];
                var idx = 0;
                foreach (var v in elevEl.EnumerateArray()) _jsonElev[idx++] = v.GetSingle();
            }
        }

        private void ParseSegments(JsonElement root, string prop, bool isBridge)
        {
            if (!root.TryGetProperty(prop, out var arr)) return;
            foreach (var s in arr.EnumerateArray())
                _crossings.Add(new SegmentRecord(ReadF(s, "x1", 0f) / _worldW, ReadF(s, "z1", 0f) / _worldH, ReadF(s, "x2", 0f) / _worldW, ReadF(s, "z2", 0f) / _worldH, isBridge));
        }

        private static string ReadStr(JsonElement e, string k, string d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? d : d;
        private static int ReadInt(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var r) ? r : 0;
        private static float ReadF(JsonElement e, string k, float d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var r) ? r : d;
    }
}
