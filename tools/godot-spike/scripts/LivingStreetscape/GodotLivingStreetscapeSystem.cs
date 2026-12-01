// GodotLivingStreetscapeSystem.cs — Milestone G55 WorldBuilder 55-Stage Living Streetscape:
// Stage 25 live orthogonal traffic light FSMs synced to G38 city power grid (Day-14 FlashingRedOutage),
// Stages 24/26 road markings, street signs & hillside curve guardrails, Stages 27/31/42 parks,
// footpaths & wilderness POIs, and Stage 29 sagging catenary overhead power spans.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        public const int MaxSignals = 48;
        public const int MaxSigns = 160;
        public const int MaxGuardrails = 160;
        public const int MaxPois = 96;
        public const int MaxPowerSpans = 120;
        private const int CatenarySubdivisions = 6;
        private const int WireStrandsPerSpan = 2;
        private const int LensesPerJunction = 6;
        private const float PoleHeightM = 7.4f;
        private const float PoleSpacingM = 36.0f;

        private readonly List<TrafficSignalJunction> _signals = new(MaxSignals);
        private readonly List<StreetSignRecord> _signs = new(MaxSigns);
        private readonly List<GuardrailSegmentRecord> _guardrails = new(MaxGuardrails);
        private readonly List<ParkAndWildernessPoiRecord> _pois = new(MaxPois);
        private readonly List<OverheadPowerSpan> _powerSpans = new(MaxPowerSpans);
        private readonly List<Vector3> _utilityPoles = new(MaxPowerSpans + 32);

        private ZomberaMain _host;
        private Node3D _root;
        private MultiMesh _signalLampMm, _structureMm, _signAndGuardrailMm, _poiMm, _powerWireMm;
        private float _outageFlashClockSec;
        private bool _lastFlashOn = true, _gridPowered = true, _powerWireEnergized = true, _subscribedUtilities;

        public IReadOnlyList<TrafficSignalJunction> Signals => _signals;
        public IReadOnlyList<StreetSignRecord> Signs => _signs;
        public IReadOnlyList<GuardrailSegmentRecord> Guardrails => _guardrails;
        public IReadOnlyList<ParkAndWildernessPoiRecord> Pois => _pois;
        public IReadOnlyList<OverheadPowerSpan> PowerSpans => _powerSpans;
        public bool IsCityGridPowered => _gridPowered;

        public void Initialize(ZomberaMain host, Node3D parent)
        {
            _host = host;
            ClearAll();
            _gridPowered = host?.UtilitiesSystem?.Grid?.PowerGridActive ?? true;
            _powerWireEnergized = _gridPowered;
            SubscribeUtilities();

            var scene = host?.WorldScene;
            var center = host?.CityCenter ?? Vector2.Zero;
            var roads = CollectUrbanRoads(scene, center);

            DetectTrafficSignals(roads, center);
            BuildSignsAndGuardrails(roads);
            BuildParksAndWildernessPois(scene, center);
            BuildOverheadPowerSpans(roads);

            if (parent != null)
            {
                BuildBatchedVisuals(parent);
                RefreshSignalLampMultiMesh();
            }
        }

        public void Tick(float dt)
        {
            if (dt <= 0f || _signals.Count == 0) return;
            var clampedDt = Math.Clamp(dt, 0.001f, 0.25f);

            var livePower = _host?.UtilitiesSystem?.Grid?.PowerGridActive ?? _gridPowered;
            var gridChanged = livePower != _gridPowered;
            if (gridChanged) SetCityPowerGrid(livePower);

            var anyPhaseChanged = gridChanged;
            for (var i = 0; i < _signals.Count; i++)
            {
                var j = _signals[i];
                j.TimerSec = (j.TimerSec + clampedDt) % StreetscapeSignalTiming.FullCycleSec;
                j.IsGridPowered = _gridPowered;
                StreetscapeSignalTiming.EvaluateOrthogonalPhases(j.TimerSec, _gridPowered, out var ns, out var ew);
                if (ns != j.NsPhase || ew != j.EwPhase)
                {
                    j.NsPhase = ns;
                    j.EwPhase = ew;
                    anyPhaseChanged = true;
                }
                _signals[i] = j;
            }

            if (!_gridPowered)
            {
                _outageFlashClockSec += clampedDt;
                var flashOn = ((int)(_outageFlashClockSec / StreetscapeSignalTiming.OutageFlashHalfSec) & 1) == 0;
                if (flashOn != _lastFlashOn) { _lastFlashOn = flashOn; anyPhaseChanged = true; }
            }

            if (anyPhaseChanged) RefreshSignalLampMultiMesh();
        }

        public StreetSignalPhase QuerySignalPhase(Vector2 xz, bool isNorthSouth)
        {
            if (_signals.Count == 0)
                return _gridPowered ? StreetSignalPhase.Green : StreetSignalPhase.FlashingRedOutage;

            var bestIdx = 0;
            var bestD2 = float.MaxValue;
            for (var i = 0; i < _signals.Count; i++)
            {
                var d2 = _signals[i].PosXZ.DistanceSquaredTo(xz);
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }
            return isNorthSouth ? _signals[bestIdx].NsPhase : _signals[bestIdx].EwPhase;
        }

        public void SetCityPowerGrid(bool powered)
        {
            _gridPowered = powered;
            for (var i = 0; i < _signals.Count; i++)
            {
                var j = _signals[i];
                j.IsGridPowered = powered;
                StreetscapeSignalTiming.EvaluateOrthogonalPhases(j.TimerSec, powered, out j.NsPhase, out j.EwPhase);
                _signals[i] = j;
            }
            for (var i = 0; i < _powerSpans.Count; i++)
            {
                var span = _powerSpans[i];
                span.Energized = powered;
                _powerSpans[i] = span;
            }
            RefreshSignalLampMultiMesh();
            if (_powerWireEnergized != powered)
            {
                _powerWireEnergized = powered;
                RebuildPowerWireMultiMesh();
            }
        }

        public void Dispose()
        {
            UnsubscribeUtilities();
            ClearAll();
            if (_root != null && GodotObject.IsInstanceValid(_root)) { _root.GetParent()?.RemoveChild(_root); _root.QueueFree(); }
            _root = null; _signalLampMm = null; _structureMm = null; _signAndGuardrailMm = null; _poiMm = null; _powerWireMm = null;
        }

        private void SubscribeUtilities()
        {
            if (_subscribedUtilities || _host?.UtilitiesSystem == null) return;
            _host.UtilitiesSystem.UtilityShutoff += OnUtilityShutoff;
            _subscribedUtilities = true;
        }

        private void UnsubscribeUtilities()
        {
            if (!_subscribedUtilities || _host?.UtilitiesSystem == null) return;
            _host.UtilitiesSystem.UtilityShutoff -= OnUtilityShutoff;
            _subscribedUtilities = false;
        }

        private void OnUtilityShutoff(bool powerActive, bool _) => SetCityPowerGrid(powerActive);

        private readonly struct UrbanRoadPath
        {
            public readonly Vector2[] Points;
            public readonly float WidthM;
            public UrbanRoadPath(Vector2[] points, float widthM) { Points = points; WidthM = widthM; }
        }

        private List<UrbanRoadPath> CollectUrbanRoads(LoadedWorldSimScene scene, Vector2 center)
        {
            var result = new List<UrbanRoadPath>(64);
            var raw = scene?.QueryPolylinesNear(center.X, center.Y, 640f);
            if (raw == null || raw.Count == 0) raw = scene?.Polylines;
            if (raw == null) return result;
            for (var i = 0; i < raw.Count && result.Count < 80; i++)
            {
                var p = raw[i];
                if (p?.pointsXZ == null || p.pointsXZ.Count < 2 || p.isServiceLane) continue;
                var pts = new Vector2[p.pointsXZ.Count];
                for (var k = 0; k < p.pointsXZ.Count; k++) { var v = p.pointsXZ[k]; pts[k] = new Vector2(v.x, v.y); }
                result.Add(new UrbanRoadPath(pts, p.widthMeters));
            }
            return result;
        }

        private void DetectTrafficSignals(List<UrbanRoadPath> roads, Vector2 center)
        {
            for (var i = 0; i < roads.Count && _signals.Count < MaxSignals; i++)
                for (var j = i + 1; j < roads.Count && _signals.Count < MaxSignals; j++)
                    if (TryFindJunctionPoint(roads[i].Points, roads[j].Points, out var hitXZ) && IsFarFromExistingSignal(hitXZ, 32f))
                        AddSignalJunction(hitXZ);

            if (_signals.Count >= 4) return;
            var offsets = new[] { Vector2.Zero, new Vector2(96f, 0f), new Vector2(0f, 96f), new Vector2(-96f, 0f) };
            for (var i = 0; i < offsets.Length && _signals.Count < 4; i++)
            {
                var p = center + offsets[i];
                if (IsFarFromExistingSignal(p, 28f)) AddSignalJunction(p);
            }
        }

        private void AddSignalJunction(Vector2 xz)
        {
            var id = _signals.Count;
            var initialTimer = (id * 5.0f) % StreetscapeSignalTiming.FullCycleSec;
            StreetscapeSignalTiming.EvaluateOrthogonalPhases(initialTimer, _gridPowered, out var ns, out var ew);
            _signals.Add(new TrafficSignalJunction
            {
                JunctionId = id, PosXZ = xz, GroundY = SampleGroundY(xz.X, xz.Y),
                NsPhase = ns, EwPhase = ew, TimerSec = initialTimer, IsGridPowered = _gridPowered
            });
        }

        private bool IsFarFromExistingSignal(Vector2 xz, float minDistM)
        {
            var minSq = minDistM * minDistM;
            for (var i = 0; i < _signals.Count; i++)
                if (_signals[i].PosXZ.DistanceSquaredTo(xz) < minSq) return false;
            return true;
        }

        private void BuildSignsAndGuardrails(List<UrbanRoadPath> roads)
        {
            for (var i = 0; i < _signals.Count && _signs.Count + 2 <= MaxSigns; i++)
            {
                var s = _signals[i];
                AddSign(StreetSignKind.Stop, s.PosXZ + new Vector2(6.5f, 6.5f), 0f);
                AddSign(StreetSignKind.Crosswalk, s.PosXZ + new Vector2(-6.5f, -6.5f), MathF.PI);
            }

            for (var r = 0; r < roads.Count; r++)
            {
                var poly = roads[r];
                var halfW = Math.Clamp(poly.WidthM > 1f ? poly.WidthM * 0.5f : 4.2f, 3.0f, 8.0f);
                ProcessRoadSignsAndGuardrails(poly.Points, halfW, poly.WidthM >= 9.5f);
            }

            if (_guardrails.Count >= 4) return;
            var c = _host?.CityCenter ?? Vector2.Zero;
            for (var i = 0; i < 4; i++)
                AddGuardrail(new Vector2(c.X + 40f + i * 10f, c.Y + 24f), new Vector2(c.X + 50f + i * 10f, c.Y + 26f));
        }

        private void ProcessRoadSignsAndGuardrails(Vector2[] pts, float halfW, bool isArterial)
        {
            for (var k = 0; k < pts.Length - 1; k++)
            {
                var a = pts[k]; var b = pts[k + 1]; var seg = b - a; var len = seg.Length();
                if (len < 6f) continue;
                var dir = seg / len; var right = new Vector2(-dir.Y, dir.X);
                if (k == 0 && _signs.Count < MaxSigns)
                {
                    var kind = isArterial ? StreetSignKind.HighwayExit
                        : ((k + _signs.Count) % 2 == 0 ? StreetSignKind.SpeedLimit : StreetSignKind.OneWay);
                    AddSign(kind, a + dir * MathF.Min(10f, len * 0.5f) + right * (halfW + 1.4f), MathF.Atan2(dir.X, dir.Y));
                }
                if (_guardrails.Count < MaxGuardrails && IsBendOrSlope(pts, k, a, b, dir, right, halfW))
                    AddGuardrail(a + right * (halfW + 0.9f), b + right * (halfW + 0.9f));
            }
        }

        private bool IsBendOrSlope(Vector2[] pts, int k, Vector2 a, Vector2 b, Vector2 dir, Vector2 right, float halfW)
        {
            if (k + 2 < pts.Length)
            {
                var next = pts[k + 2] - b;
                if (next.LengthSquared() > 16f && dir.Dot(next.Normalized()) < 0.965f) return true;
            }
            var mid = (a + b) * 0.5f;
            var yCenter = SampleGroundY(mid.X, mid.Y);
            var yEdge = SampleGroundY(mid.X + right.X * (halfW + 4f), mid.Y + right.Y * (halfW + 4f));
            return MathF.Abs(yEdge - yCenter) >= 0.75f;
        }

        private void BuildParksAndWildernessPois(LoadedWorldSimScene scene, Vector2 center)
        {
            var cities = scene?.Cities;
            var cityCount = cities != null && cities.Count > 0 ? Math.Min(cities.Count, 4) : 1;
            for (var c = 0; c < cityCount && _pois.Count + 4 <= MaxPois; c++)
            {
                var cx = cities != null && cities.Count > 0
                    ? new Vector2(cities[c].Settlement.CenterX, cities[c].Settlement.CenterZ) : center;
                for (var p = 0; p < 4; p++)
                {
                    var ang = p * (MathF.PI * 0.5f) + c * 0.4f;
                    var kind = (p & 1) == 0 ? ParkWildernessPoiKind.CityParkBench : ParkWildernessPoiKind.PicnicShelter;
                    AddPoi(kind, cx + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * (95f + p * 35f), ang);
                }
            }

            for (var i = 0; i < 12 && _pois.Count < MaxPois; i++)
            {
                var ang = i * (MathF.Tau / 12f) + 0.25f;
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                AddPoi(ParkWildernessPoiKind.FootpathTrail, center + dir * (310f + (i % 3) * 65f), ang);
                if (_pois.Count >= MaxPois) break;
                var wildKind = (i % 3 == 0) ? ParkWildernessPoiKind.RangerWatchtower : ParkWildernessPoiKind.CampsiteClearing;
                AddPoi(wildKind, center + dir * (680f + (i % 4) * 145f), ang);
            }
        }

        private void BuildOverheadPowerSpans(List<UrbanRoadPath> roads)
        {
            for (var r = 0; r < roads.Count && _powerSpans.Count < MaxPowerSpans; r++)
            {
                var poly = roads[r];
                if (poly.WidthM > 0.1f && poly.WidthM < 4.8f) continue;
                var halfW = Math.Clamp(poly.WidthM > 1f ? poly.WidthM * 0.5f : 4.2f, 3.0f, 8.0f);
                AppendRoadPowerSpans(poly.Points, halfW + 2.0f);
            }

            if (_powerSpans.Count >= 4) return;
            var c = _host?.CityCenter ?? Vector2.Zero;
            var prev = PoleTopAt(c + new Vector2(-54f, 18f));
            _utilityPoles.Add(prev);
            for (var i = 1; i <= 4; i++)
            {
                var next = PoleTopAt(c + new Vector2(-54f + i * PoleSpacingM, 18f));
                _utilityPoles.Add(next);
                _powerSpans.Add(new OverheadPowerSpan { PoleA = prev, PoleB = next, SagM = 0.85f, Energized = _gridPowered });
                prev = next;
            }
        }

        private void AppendRoadPowerSpans(Vector2[] pts, float offsetM)
        {
            Vector3? prevPole = null;
            var accumDist = 0f;
            var lastRight = Vector2.Right;
            for (var k = 0; k < pts.Length - 1 && _powerSpans.Count < MaxPowerSpans; k++)
            {
                var a = pts[k]; var b = pts[k + 1]; var seg = b - a; var len = seg.Length();
                if (len < 4f) continue;
                var dir = seg / len; var right = new Vector2(-dir.Y, dir.X);
                lastRight = right;
                if (!prevPole.HasValue) { var startTop = PoleTopAt(a + right * offsetM); _utilityPoles.Add(startTop); prevPole = startTop; }
                accumDist += len;
                while (accumDist >= PoleSpacingM && _powerSpans.Count < MaxPowerSpans)
                {
                    accumDist -= PoleSpacingM;
                    var t = Math.Clamp(1f - (accumDist / len), 0f, 1f);
                    var nextTop = PoleTopAt(a.Lerp(b, t) + right * offsetM);
                    _utilityPoles.Add(nextTop);
                    _powerSpans.Add(new OverheadPowerSpan { PoleA = prevPole.Value, PoleB = nextTop, SagM = 0.85f, Energized = _gridPowered });
                    prevPole = nextTop;
                }
            }
            if (prevPole.HasValue && accumDist >= 16f && _powerSpans.Count < MaxPowerSpans)
            {
                var endTop = PoleTopAt(pts[pts.Length - 1] + lastRight * offsetM);
                _utilityPoles.Add(endTop);
                _powerSpans.Add(new OverheadPowerSpan { PoleA = prevPole.Value, PoleB = endTop, SagM = 0.85f, Energized = _gridPowered });
            }
        }

        private void AddSign(StreetSignKind kind, Vector2 xz, float yaw) =>
            _signs.Add(new StreetSignRecord { SignKind = kind, PosXZ = xz, GroundY = SampleGroundY(xz.X, xz.Y), YawRad = yaw });
        private void AddGuardrail(Vector2 a, Vector2 b) =>
            _guardrails.Add(new GuardrailSegmentRecord { StartPos = new Vector3(a.X, SampleGroundY(a.X, a.Y) + 0.65f, a.Y), EndPos = new Vector3(b.X, SampleGroundY(b.X, b.Y) + 0.65f, b.Y) });
        private void AddPoi(ParkWildernessPoiKind kind, Vector2 xz, float yaw) =>
            _pois.Add(new ParkAndWildernessPoiRecord { PoiKind = kind, PosXZ = xz, GroundY = SampleGroundY(xz.X, xz.Y), YawRad = yaw });
        private Vector3 PoleTopAt(Vector2 xz) => new(xz.X, SampleGroundY(xz.X, xz.Y) + PoleHeightM, xz.Y);
        private float SampleGroundY(float x, float z) => _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f;

        private void ClearAll()
        {
            _signals.Clear(); _signs.Clear(); _guardrails.Clear(); _pois.Clear(); _powerSpans.Clear(); _utilityPoles.Clear();
            _outageFlashClockSec = 0f; _lastFlashOn = true;
        }

        private static bool TryFindJunctionPoint(Vector2[] aPts, Vector2[] bPts, out Vector2 hitXZ)
        {
            var a0 = aPts[0]; var a1 = aPts[aPts.Length - 1]; var b0 = bPts[0]; var b1 = bPts[bPts.Length - 1];
            if (a0.DistanceSquaredTo(b0) <= 196f) { hitXZ = (a0 + b0) * 0.5f; return true; }
            if (a0.DistanceSquaredTo(b1) <= 196f) { hitXZ = (a0 + b1) * 0.5f; return true; }
            if (a1.DistanceSquaredTo(b0) <= 196f) { hitXZ = (a1 + b0) * 0.5f; return true; }
            if (a1.DistanceSquaredTo(b1) <= 196f) { hitXZ = (a1 + b1) * 0.5f; return true; }
            var stepA = Math.Max(1, aPts.Length / 6); var stepB = Math.Max(1, bPts.Length / 6);
            for (var ia = 0; ia < aPts.Length; ia += stepA)
                for (var ib = 0; ib < bPts.Length; ib += stepB)
                    if (aPts[ia].DistanceSquaredTo(bPts[ib]) <= 144f) { hitXZ = (aPts[ia] + bPts[ib]) * 0.5f; return true; }
            hitXZ = Vector2.Zero;
            return false;
        }
    }
}
