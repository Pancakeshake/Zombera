// GodotLivingStreetscapeSystem.cs — Milestone G55 WorldBuilder 55-Stage Living Streetscape:
// Core lifecycle, zero-GC traffic signal FSM & G38 power-outage brownout/flicker simulation,
// city power-grid sync, and utility subscription. Layout placement lives in .Layout.cs,
// batched visuals in .Visuals.cs, real GLB prop clusters in .PropClusters.cs.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        public const int MaxSignals = 48;
        public const int MaxSigns = 180;
        public const int MaxGuardrails = 160;
        public const int MaxPois = 96;
        public const int MaxPowerSpans = 120;
        public const int MaxStreetLamps = 96;
        private const int CatenarySubdivisions = 6;
        private const int WireStrandsPerSpan = 2;
        private const int LensesPerJunction = 6;
        private const float PoleHeightM = 7.4f;
        private const float PoleSpacingM = 36.0f;
        private const float LampHeightM = 6.2f;

        private readonly List<TrafficSignalJunction> _signals = new(MaxSignals);
        private readonly List<StreetSignRecord> _signs = new(MaxSigns);
        private readonly List<GuardrailSegmentRecord> _guardrails = new(MaxGuardrails);
        private readonly List<ParkAndWildernessPoiRecord> _pois = new(MaxPois);
        private readonly List<OverheadPowerSpan> _powerSpans = new(MaxPowerSpans);
        private readonly List<Vector3> _utilityPoles = new(MaxPowerSpans + 32);
        private readonly List<StreetLampRecord> _streetLamps = new(MaxStreetLamps);
        private readonly List<UrbanRoadPath> _urbanRoads = new(80);
        private readonly List<string> _districtPalette = new(8);
        private readonly StreetscapeRoadClearanceGuard _roadGuard = new();

        private ZomberaMain _host;
        private Node3D _root;
        private GodotWalkableSurfaceSampler _walkableSurface;
        private MultiMesh _signalLampMm, _structureMm, _signAndGuardrailMm, _poiMm, _powerWireMm, _streetLampGlobeMm;
        private MultiMeshInstance3D _signalLampInst, _structureInst, _signAndGuardrailInst, _poiInst, _powerWireInst, _streetLampGlobeInst;
        private float _outageFlashClockSec, _outageElapsedSec;
        private PowerOutageFlickerState _outageState = PowerOutageFlickerState.SteadyPowered;
        private int _lastFlickerBucket = -1;
        private bool _lastFlashOn = true, _gridPowered = true, _powerWireEnergized = true, _subscribedUtilities;

        public IReadOnlyList<TrafficSignalJunction> Signals => _signals;
        public IReadOnlyList<StreetSignRecord> Signs => _signs;
        public IReadOnlyList<GuardrailSegmentRecord> Guardrails => _guardrails;
        public IReadOnlyList<ParkAndWildernessPoiRecord> Pois => _pois;
        public IReadOnlyList<OverheadPowerSpan> PowerSpans => _powerSpans;
        public IReadOnlyList<StreetLampRecord> StreetLamps => _streetLamps;
        public StreetscapeRoadClearanceGuard RoadGuard => _roadGuard;
        public PowerOutageFlickerState OutageState => _outageState;
        public bool IsCityGridPowered => _gridPowered;
        public int DistrictSignCount { get; private set; }

        private readonly struct UrbanRoadPath
        {
            public readonly Vector2[] Points;
            public readonly float WidthM;
            public readonly int Id;
            public readonly Zombera.World.Roads.RoadClass Class;
            public UrbanRoadPath(Vector2[] points, float widthM, int id, Zombera.World.Roads.RoadClass roadClass)
            { Points = points; WidthM = widthM > 1f ? widthM : 6f; Id = id; Class = roadClass; }
        }

        public void Initialize(ZomberaMain host, Node3D parent)
        {
            _host = host;
            ClearAll();
            _gridPowered = host?.UtilitiesSystem?.Grid?.PowerGridActive ?? true;
            host?.RouteLandmarks.SetTunnelPower(_gridPowered);
            _powerWireEnergized = _gridPowered;
            _outageState = StreetscapeSignalTiming.EvaluateOutageState(_gridPowered, 0f);
            SubscribeUtilities();

            _walkableSurface = (host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            if (_walkableSurface != null && host != null) _walkableSurface.SyncFromRoot(host);

            host?.UrbanPacks?.EnsureInitialized(host.AssetPaths);
            host?.PropPacks?.EnsureInitialized(host.AssetPaths);

            var scene = host?.WorldScene;
            var center = host?.CityCenter ?? Vector2.Zero;
            _roadGuard.Build(scene, center, 1400f);
            BuildDistrictPalette(scene);
            CollectUrbanRoads(scene, center);

            DetectTrafficSignals(scene, center);
            BuildSignsAndGuardrails();
            BuildStreetLamps();
            BuildParksAndWildernessPois(scene, center);
            BuildOverheadPowerSpans();

            if (parent != null)
            {
                BuildBatchedVisuals(parent);
                RefreshSignalLampMultiMesh();
                RefreshStreetLampGlobesMultiMesh();
            }
        }

        public void Tick(float dt)
        {
            if (dt <= 0f) return;
            var clampedDt = Math.Clamp(dt, 0.001f, 0.25f);

            var livePower = _host?.UtilitiesSystem?.Grid?.PowerGridActive ?? _gridPowered;
            var gridChanged = livePower != _gridPowered;
            if (gridChanged) SetCityPowerGrid(livePower);

            var anyPhaseChanged = gridChanged | AdvanceSignals(clampedDt);
            var lampDirty = gridChanged;
            if (!_gridPowered)
                AdvanceOutageClock(clampedDt, ref anyPhaseChanged, ref lampDirty);

            if (anyPhaseChanged) RefreshSignalLampMultiMesh();
            if (lampDirty) RefreshStreetLampGlobesMultiMesh();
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
            var wasPowered = _gridPowered;
            _gridPowered = powered;
            _host?.RouteLandmarks.SetTunnelPower(powered);
            if (powered)
            {
                _outageElapsedSec = 0f;
                _lastFlickerBucket = -1;
                _outageState = PowerOutageFlickerState.SteadyPowered;
            }
            else if (wasPowered)
            {
                _outageElapsedSec = 0f;
                _lastFlickerBucket = 0;
                _outageState = PowerOutageFlickerState.BrownoutFlicker;
            }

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
            RefreshStreetLampGlobesMultiMesh();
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
            if (_root != null && GodotObject.IsInstanceValid(_root))
            {
                _root.GetParent()?.RemoveChild(_root);
                _root.QueueFree();
            }
            _root = null;
            _signalLampMm = null; _structureMm = null; _signAndGuardrailMm = null;
            _poiMm = null; _powerWireMm = null; _streetLampGlobeMm = null;
            _signalLampInst = null; _structureInst = null; _signAndGuardrailInst = null;
            _poiInst = null; _powerWireInst = null; _streetLampGlobeInst = null;
        }

        private bool AdvanceSignals(float clampedDt)
        {
            var changed = false;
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
                    changed = true;
                }
                _signals[i] = j;
            }
            return changed;
        }

        private void AdvanceOutageClock(float clampedDt, ref bool anyPhaseChanged, ref bool lampDirty)
        {
            _outageFlashClockSec += clampedDt;
            _outageElapsedSec += clampedDt;
            var flashOn = ((int)(_outageFlashClockSec / StreetscapeSignalTiming.OutageFlashHalfSec) & 1) == 0;
            if (flashOn != _lastFlashOn) { _lastFlashOn = flashOn; anyPhaseChanged = true; }

            var nextOutage = StreetscapeSignalTiming.EvaluateOutageState(false, _outageElapsedSec);
            if (nextOutage != _outageState) { _outageState = nextOutage; anyPhaseChanged = true; lampDirty = true; }
            if (_outageState == PowerOutageFlickerState.BrownoutFlicker)
            {
                var bucket = (int)(_outageElapsedSec * 12.0f);
                if (bucket != _lastFlickerBucket) { _lastFlickerBucket = bucket; anyPhaseChanged = true; lampDirty = true; }
            }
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

        private void ClearAll()
        {
            _signals.Clear(); _signs.Clear(); _guardrails.Clear(); _pois.Clear();
            _powerSpans.Clear(); _utilityPoles.Clear(); _streetLamps.Clear(); _urbanRoads.Clear();
            _roadGuard.Clear();
            _outageFlashClockSec = 0f; _outageElapsedSec = 0f; _lastFlickerBucket = -1;
            _lastFlashOn = true; DistrictSignCount = 0; RealPackPropInstances = 0;
            RealGlbBatchesCount = 0; StreetFurnitureCount = 0;
        }
    }
}
