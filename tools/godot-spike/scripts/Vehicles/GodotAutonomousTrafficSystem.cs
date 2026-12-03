// GodotAutonomousTrafficSystem.cs — Milestone G34 + Wave 4 W4-A2 autonomous road traffic AI:
// prioritizes nearest wide boulevard polylines around live focusXZ, guarantees 4-6 active multi-GLB
// rolling civilian cars inside the visible forward corridor (±2.75m lanes, 7.8-9.4 m/s) via
// GodotVehiclePool (zero VisibilityRangeEnd culling), headlights/taillights, and traffic yielding.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotAutonomousTrafficSystem
    {
        public const int MaxTrafficAgents = 24;
        private const float LightCycleSec = 18.0f, GreenSec = 9.5f, YellowSec = 1.5f;
        private const float LinkRadiusSq = 196.0f, StopRangeM = 14.5f, FollowClearanceM = 13.5f, ZombieYieldM = 11.5f;
        private const float TeleportRehomeDistSq = 62500f, BoulevardJumpDistSq = 225f;

        private static readonly float[] ForegroundBoulevardOffsetsM = { -3f, 10f, 14f, 26f, 31f, 42f };
        private static readonly float[] ForegroundSlotSpeedsMps = { 7.8f, 9.2f, 8.6f, 8.5f, 9.4f, 7.8f };
        private static readonly string[] CivilianKinds = { "svp_sedan1", "svp_jeep1", "svp_sportcar1", "svp_microbus1", "svp_car1", "svp_truck1" };
        private static readonly string[] MilitaryConvoyKinds = { "mil_car1", "mil_militarytruck1", "mil_landarmored1" };
        private static readonly Color[] CivilianPalette = { new(0.76f, 0.78f, 0.82f), new(0.24f, 0.30f, 0.38f), new(0.58f, 0.22f, 0.20f), new(0.28f, 0.42f, 0.32f), new(0.70f, 0.62f, 0.46f), new(0.18f, 0.19f, 0.22f) };

        private sealed class RoadLaneTrack
        {
            public int RoadId; public Vector2[] Points; public float WidthM, SpeedLimitMps, TotalLengthM; public bool IsEastWest;
            public readonly List<(int RoadIdx, bool AtStart)> StartLinks = new(4), EndLinks = new(4);
        }

        private readonly List<RoadLaneTrack> _tracks = new(64);
        private readonly List<Vector2> _intersections = new(64);
        private readonly List<AutonomousTrafficAgent> _agents = new(MaxTrafficAgents);
        private readonly List<AutonomousTrafficAgent> _visAgents = new(MaxTrafficAgents);
        private ZomberaMain _host; private Node3D _root;
        private MultiMesh _carMultiMesh, _sirenMultiMesh; private MultiMeshInstance3D _carInstance, _sirenInstance;
        private float _meshBottomY, _lightClockSec, _rehomeCooldownSec;
        private Vector3 _meshBoundsSize = new(1.90f, 1.20f, 4.10f);
        private Vector2 _homedFocusXZ, _lastCamFwd = new(0f, -1f), _playerVehPos, _playerVehFwd, _suppressCenterXZ;
        private bool _hasHomedFocus, _darkHeadlights, _hasPlayerVeh; private float _suppressRadiusM, _suppressRemainingSec;

        public bool AllowMilitaryEvents { get; set; }
        public IReadOnlyList<AutonomousTrafficAgent> Agents => _agents;
        public int ActiveAgentCount => _agents.Count; public int RoadTrackCount => _tracks.Count; public int IntersectionCount => _intersections.Count;
        public int HonksTriggered { get; private set; } public int RedLightYieldCount { get; private set; }

        public void Initialize(ZomberaMain host, Node3D parent) { _host = host; _homedFocusXZ = host?.CityCenter ?? Vector2.Zero; _hasHomedFocus = true; ExtractRoadTracks(host?.WorldScene, _homedFocusXZ); SpawnInitialAgents(host?.WorldScene?.Terrain, _homedFocusXZ, host?.LastFrame); if (parent != null) BuildBatchedVisuals(parent, host); }

        public TrafficLightPhase GetLightPhase(bool isEastWest, float clockSec) { var t = ((clockSec + (isEastWest ? LightCycleSec * 0.5f : 0f)) % LightCycleSec + LightCycleSec) % LightCycleSec; return t < GreenSec ? TrafficLightPhase.Green : (t < GreenSec + YellowSec ? TrafficLightPhase.Yellow : TrafficLightPhase.Red); }

        public void Update(float dt, Vector2 focusXZ, WorldTerrainSampler terrain, GameSimFrame frame, GodotVehiclePhysicsController playerVeh = null)
        {
            if (dt <= 0f) return;
            var clampedDt = Math.Clamp(dt, 0.001f, 0.1f); _darkHeadlights = frame != null && (frame.SimHours < 6.5f || frame.SimHours >= 18.0f);
            if (_suppressRemainingSec > 0f) _suppressRemainingSec = MathF.Max(0f, _suppressRemainingSec - clampedDt);
            _hasPlayerVeh = TryGetLivePlayerVehicle(playerVeh, out _playerVehPos, out _playerVehFwd);
            MaybeRehomeAroundFocus(clampedDt, focusXZ, terrain, frame);
            if (_agents.Count == 0 || _tracks.Count == 0) return;
            _lightClockSec = (_lightClockSec + clampedDt) % (LightCycleSec * 100f);
            for (var i = 0; i < _agents.Count; i++) StepAgent(_agents[i], i, clampedDt, terrain, frame);
            EnforceZoneGuards(terrain); SyncMultiMeshes();
        }

        public (bool Ok, int AgentsCount, bool YieldOk) RunSelfTest(WorldTerrainSampler terrain)
        {
            if (_tracks.Count == 0) BuildSyntheticIntersectionTracks(_host?.CityCenter ?? Vector2.Zero);
            if (_agents.Count == 0) SpawnInitialAgents(terrain, _homedFocusXZ, null);
            var savedFocus = _homedFocusXZ; var savedClock = _lightClockSec; var movedCount = VerifyActiveRollingCars(terrain, savedFocus);
            var teleportFocus = PickDistantRoadFocus(savedFocus); Update(0.05f, teleportFocus, terrain, null, null);
            var rehomedNearby = CountAgentsWithin(teleportFocus, 65f);
            RehomeAll(savedFocus, terrain, null); var observedRedYield = VerifyRedLightYield(terrain, savedFocus);
            _lightClockSec = savedClock; var dlgLib = GodotOrchDialogueLibrary.EnsureLoaded();
            var activeCarsOk = _agents.Count >= 4 && movedCount >= 4 && rehomedNearby >= 4 && observedRedYield;
            GD.Print($"[TrafficDialogue] ActiveCarsCheck={(activeCarsOk ? "PASS" : "FAIL")} DialogueLines={dlgLib.TotalLineCount} Moved={movedCount} Rehomed={rehomedNearby}");
            return (activeCarsOk, _agents.Count, observedRedYield);
        }

        private Vector2 PickDistantRoadFocus(Vector2 origin)
        {
            var polys = _host?.WorldScene?.Polylines; if (polys == null) return origin + new Vector2(320f, 140f);
            for (var i = 0; i < polys.Count; i++) { var p = polys[i]; if (p?.pointsXZ == null || p.pointsXZ.Count < 2 || p.isServiceLane) continue; var mid = p.pointsXZ[p.pointsXZ.Count / 2]; var cand = new Vector2(mid.x, mid.y); var dSq = cand.DistanceSquaredTo(origin); if (dSq > 70225f && dSq < 3240000f) return cand; }
            return origin + new Vector2(320f, 140f);
        }

        public void Dispose() { if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree(); _root = null; }

        private int VerifyActiveRollingCars(WorldTerrainSampler terrain, Vector2 focusXZ)
        {
            var starts = new Vector2[_agents.Count]; for (var i = 0; i < _agents.Count; i++) starts[i] = new Vector2(_agents[i].X, _agents[i].Z);
            _lightClockSec = 1.0f; for (var s = 0; s < 35; s++) Update(0.05f, focusXZ, terrain, null, null);
            var moved = 0; for (var i = 0; i < _agents.Count && i < starts.Length; i++) if (new Vector2(_agents[i].X, _agents[i].Z).DistanceSquaredTo(starts[i]) > 4.0f) moved++; return moved;
        }

        private bool VerifyRedLightYield(WorldTerrainSampler terrain, Vector2 focusXZ)
        {
            if (_intersections.Count == 0 || _tracks.Count == 0 || _agents.Count == 0) return false;
            var a = _agents[0]; var pts = _tracks[0].Points; var dir = (pts[1] - pts[0]).Normalized(); var savedInt = _intersections[0];
            a.IsEmergency = false; a.RoadIndex = 0; a.Direction = 1; a.WaypointIndex = 0; a.SegmentT = 0.05f; a.CurrentSpeedMps = 9.0f; a.SwerveOffsetM = 0f;
            PlaceAgentOnSegment(a, _tracks[0], terrain); _intersections[0] = pts[0].Lerp(pts[1], 0.05f) + dir * 8.5f; _lightClockSec = _tracks[0].IsEastWest ? 2.5f : 11.5f;
            var observed = false; for (var s = 0; s < 15; s++) { Update(0.05f, focusXZ, terrain, null, null); if (a.YieldReason == TrafficYieldReason.RedLight && a.CurrentSpeedMps < 7.0f) observed = true; }
            _intersections[0] = savedInt; return observed;
        }

        public void RehomeNearPoint(Vector2 focusXZ, WorldTerrainSampler terrain = null, GameSimFrame frame = null) { RehomeAll(focusXZ, terrain ?? _host?.WorldScene?.Terrain, frame ?? _host?.LastFrame); SyncMultiMeshes(); }

        public int ClearTrafficNear(Vector2 centerXZ, float radiusM = 55f, float suppressSec = 6.0f)
        {
            var r = MathF.Max(5f, radiusM); _suppressCenterXZ = centerXZ; _suppressRadiusM = r; _suppressRemainingSec = MathF.Max(0f, suppressSec);
            var rSq = r * r; var minOutM = r + 25f; var moved = 0; var terrain = _host?.WorldScene?.Terrain;
            for (var i = 0; i < _agents.Count; i++)
                if (new Vector2(_agents[i].X, _agents[i].Z).DistanceSquaredTo(centerXZ) <= rSq) { RelocateAgentOutOfZone(_agents[i], centerXZ, minOutM, terrain, false); moved++; }
            SyncMultiMeshes(); return moved;
        }

        public int EnsureVisibleCorridorTraffic(Vector2 focusXZ, Vector2 forwardDirXZ)
        {
            _suppressRemainingSec = 0f; var terrain = _host?.WorldScene?.Terrain; var frame = _host?.LastFrame;
            var nearIdx = FindPreferredBoulevardTrack(focusXZ, out var nearDistSq);
            if (_tracks.Count == 0 || nearIdx < 0 || nearDistSq > 1600f) { ExtractRoadTracks(_host?.WorldScene, focusXZ); if (_agents.Count == 0) SpawnInitialAgents(terrain, focusXZ, frame); nearIdx = FindPreferredBoulevardTrack(focusXZ, out nearDistSq); }
            if (nearIdx < 0 || nearDistSq > 2500f) return 0;
            EnsureVisibleCorridorCore(nearIdx, focusXZ, forwardDirXZ, terrain, frame);
            _homedFocusXZ = focusXZ; _hasHomedFocus = true; _rehomeCooldownSec = 0.65f;
            if (forwardDirXZ.LengthSquared() > 0.01f) _lastCamFwd = forwardDirXZ.Normalized();
            SyncMultiMeshes(); return CountVisibleCorridorAgents(nearIdx, focusXZ, forwardDirXZ);
        }

        private void MaybeRehomeAroundFocus(float dt, Vector2 focusXZ, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            if (_suppressRemainingSec > 0f && focusXZ.DistanceSquaredTo(_suppressCenterXZ) <= (_suppressRadiusM + 20f) * (_suppressRadiusM + 20f)) return;
            var driftSq = focusXZ.DistanceSquaredTo(_homedFocusXZ); var nearIdx = FindPreferredBoulevardTrack(focusXZ, out var nearDistSq);
            if (!_hasHomedFocus || driftSq > TeleportRehomeDistSq || (driftSq > 3600f && (nearIdx < 0 || nearDistSq > 1600f))) { RehomeAll(focusXZ, terrain, frame); return; }
            if (nearIdx < 0) return;
            var camFwd = _host?.CameraController?.ForwardXZ ?? Vector2.Zero; var hasCam = camFwd.LengthSquared() > 0.01f; var turned = hasCam && camFwd.Dot(_lastCamFwd) < 0.90f;
            var visibleCars = CountVisibleCorridorAgents(nearIdx, focusXZ, camFwd);
            if ((driftSq > BoulevardJumpDistSq || turned) && visibleCars < 4) { _homedFocusXZ = focusXZ; if (hasCam) _lastCamFwd = camFwd.Normalized(); _rehomeCooldownSec = 0.65f; EnsureVisibleCorridorCore(nearIdx, focusXZ, camFwd, terrain, frame); return; }
            if (_rehomeCooldownSec > 0f) { _rehomeCooldownSec = MathF.Max(0f, _rehomeCooldownSec - dt); return; }
            if (visibleCars >= 4) { _rehomeCooldownSec = 1.0f; return; }
            EnsureVisibleCorridorCore(nearIdx, focusXZ, camFwd, terrain, frame); _rehomeCooldownSec = 0.65f;
        }

        private void RehomeAll(Vector2 focusXZ, WorldTerrainSampler terrain, GameSimFrame frame) { _homedFocusXZ = focusXZ; _hasHomedFocus = true; _rehomeCooldownSec = 0.85f; var cf = _host?.CameraController?.ForwardXZ ?? Vector2.Zero; if (cf.LengthSquared() > 0.01f) _lastCamFwd = cf.Normalized(); ExtractRoadTracks(_host?.WorldScene, focusXZ); SpawnInitialAgents(terrain, focusXZ, frame); }

        private void EnsureVisibleCorridorCore(int bvdIdx, Vector2 focusXZ, Vector2 forwardDirXZ, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            if (bvdIdx < 0 || bvdIdx >= _tracks.Count || _agents.Count == 0) return;
            var bvd = _tracks[bvdIdx]; ProjectPointOnPolyline(bvd.Points, focusXZ, out var focusDistM, out var distSq, out var segTan); if (distSq > 2500f) return;
            var alongSign = (forwardDirXZ.LengthSquared() > 0.01f && segTan.Dot(forwardDirXZ) < 0f) ? -1 : 1; var scanIdx = 0;
            for (var slot = 0; slot < ForegroundBoulevardOffsetsM.Length; slot++) { var cand = FindOffCorridorAgent(bvdIdx, focusXZ, forwardDirXZ, ref scanIdx); if (cand == null) break; if (!TryPlaceOnBoulevardSlot(cand, bvdIdx, focusDistM, ForegroundBoulevardOffsetsM[slot], alongSign, slot, terrain, frame)) scanIdx--; }
        }

        private AutonomousTrafficAgent FindOffCorridorAgent(int bvdIdx, Vector2 focusXZ, Vector2 forwardDirXZ, ref int scanIdx) { var bvd = _tracks[bvdIdx]; while (scanIdx < _agents.Count) { var a = _agents[scanIdx++]; if (!IsInVisibleCorridor(a, bvdIdx, bvd, focusXZ, forwardDirXZ)) return a; } return null; }

        private int FindPreferredBoulevardTrack(Vector2 focusXZ, out float bestDistSq)
        {
            var bestIdx = -1; bestDistSq = float.MaxValue; var bestScore = float.MaxValue;
            for (var i = 0; i < _tracks.Count; i++) { var tr = _tracks[i]; ProjectPointOnPolyline(tr.Points, focusXZ, out _, out var dSq, out _); if (dSq < bestDistSq) bestDistSq = dSq; var score = MathF.Sqrt(dSq) - (tr.WidthM >= 9.0f ? 10f : 0f) - MathF.Min(tr.TotalLengthM, 120f) * 0.04f; if (dSq <= 1600f && score < bestScore) { bestScore = score; bestIdx = i; } }
            return bestIdx;
        }

        private int CountVisibleCorridorAgents(int bvdIdx, Vector2 focusXZ, Vector2 forwardDirXZ) { if (bvdIdx < 0 || bvdIdx >= _tracks.Count) return 0; var c = 0; var bvd = _tracks[bvdIdx]; for (var i = 0; i < _agents.Count; i++) if (IsInVisibleCorridor(_agents[i], bvdIdx, bvd, focusXZ, forwardDirXZ)) c++; return c; }

        private static bool IsInVisibleCorridor(AutonomousTrafficAgent a, int bvdIdx, RoadLaneTrack bvd, Vector2 focusXZ, Vector2 forwardDirXZ)
        {
            var d = new Vector2(a.X - focusXZ.X, a.Z - focusXZ.Y); var carFwd = new Vector2(MathF.Sin(a.YawRad), MathF.Cos(a.YawRad));
            var bvdDir = (bvd.Points[bvd.Points.Length - 1] - bvd.Points[0]).Normalized();
            if (forwardDirXZ.LengthSquared() > 0.01f && bvdDir.LengthSquared() > 0.01f) { var cf = forwardDirXZ.Normalized(); var align = bvdDir.Dot(cf); var axis = MathF.Abs(align) >= 0.45f ? (align >= 0f ? bvdDir : -bvdDir) : bvdDir; var along = d.Dot(axis); var lat = MathF.Abs(d.X * axis.Y - d.Y * axis.X); return (MathF.Abs(align) >= 0.45f ? (along >= -7f && along <= 48f) : MathF.Abs(along) <= 32f) && lat <= 8.0f && MathF.Abs(carFwd.Dot(axis)) > 0.65f; }
            return d.LengthSquared() <= 2116f && (a.RoadIndex == bvdIdx || (MathF.Abs(d.X * bvdDir.Y - d.Y * bvdDir.X) <= 7.5f && MathF.Abs(carFwd.Dot(bvdDir)) > 0.65f));
        }

        private int CountAgentsWithin(Vector2 focusXZ, float radiusM)
        { var rSq = radiusM * radiusM; var c = 0; for (var i = 0; i < _agents.Count; i++) if (new Vector2(_agents[i].X, _agents[i].Z).DistanceSquaredTo(focusXZ) <= rSq) c++; return c; }

        private void ExtractRoadTracks(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            _tracks.Clear(); _intersections.Clear();
            var polys = scene?.QueryPolylinesNear(focusXZ.X, focusXZ.Y, 440f);
            if (polys == null || polys.Count == 0) polys = scene?.Polylines;
            if (polys != null)
            {
                var scored = new List<(RoadLaneTrack Track, float Score)>(Math.Min(polys.Count, 128));
                for (var i = 0; i < polys.Count; i++)
                {
                    var p = polys[i]; if (p?.pointsXZ == null || p.pointsXZ.Count < 2 || p.isServiceLane) continue;
                    var pts = new Vector2[p.pointsXZ.Count]; for (var k = 0; k < p.pointsXZ.Count; k++) pts[k] = new Vector2(p.pointsXZ[k].x, p.pointsXZ[k].y);
                    var len = ComputePolylineLength(pts); if (len < 18f) continue;
                    var span = pts[pts.Length - 1] - pts[0]; var width = Math.Clamp(p.widthMeters > 1f ? p.widthMeters : 7.5f, 5.5f, 14f);
                    ProjectPointOnPolyline(pts, focusXZ, out _, out var minDistSq, out _); var distM = MathF.Sqrt(minDistSq);
                    var bonus = (distM < 16f ? 140f : (distM < 45f ? 75f : 0f)) + (width >= 9.0f ? 28f : (width >= 7.5f ? 10f : 0f));
                    scored.Add((new RoadLaneTrack { RoadId = p.id, Points = pts, WidthM = width, TotalLengthM = len, SpeedLimitMps = width >= 9.0f ? 10.5f : 9.2f, IsEastWest = MathF.Abs(span.X) >= MathF.Abs(span.Y) }, distM - bonus - MathF.Min(len, 160f) * 0.08f));
                }
                scored.Sort((a, b) => a.Score.CompareTo(b.Score));
                for (var i = 0; i < scored.Count && _tracks.Count < 48; i++) _tracks.Add(scored[i].Track);
            }
            if (_tracks.Count == 0) BuildSyntheticIntersectionTracks(focusXZ);
            BuildConnectivityAndIntersections();
        }

        private void BuildSyntheticIntersectionTracks(Vector2 center)
        {
            _tracks.Add(new RoadLaneTrack { RoadId = 9001, WidthM = 11.0f, TotalLengthM = 220f, SpeedLimitMps = 12.8f, IsEastWest = true, Points = new[] { center + new Vector2(-110f, 0f), center, center + new Vector2(110f, 0f) } });
            _tracks.Add(new RoadLaneTrack { RoadId = 9002, WidthM = 9.2f, TotalLengthM = 220f, SpeedLimitMps = 12.0f, IsEastWest = false, Points = new[] { center + new Vector2(0f, -110f), center, center + new Vector2(0f, 110f) } }); _intersections.Add(center);
        }

        private void BuildConnectivityAndIntersections()
        {
            for (var i = 0; i < _tracks.Count; i++) { var a = _tracks[i]; var aS = a.Points[0]; var aE = a.Points[a.Points.Length - 1]; for (var j = i + 1; j < _tracks.Count; j++) { var b = _tracks[j]; var bS = b.Points[0]; var bE = b.Points[b.Points.Length - 1]; TryLink(i, a, aS, true, j, b, bS, true); TryLink(i, a, aS, true, j, b, bE, false); TryLink(i, a, aE, false, j, b, bS, true); TryLink(i, a, aE, false, j, b, bE, false); } }
            if (_intersections.Count == 0 && _tracks.Count > 0) _intersections.Add(_tracks[0].Points[_tracks[0].Points.Length - 1]);
        }

        private void TryLink(int iA, RoadLaneTrack a, Vector2 pA, bool aStart, int iB, RoadLaneTrack b, Vector2 pB, bool bStart)
        {
            if (pA.DistanceSquaredTo(pB) > LinkRadiusSq) return;
            if (aStart) a.StartLinks.Add((iB, bStart)); else a.EndLinks.Add((iB, bStart)); if (bStart) b.StartLinks.Add((iA, aStart)); else b.EndLinks.Add((iA, aStart));
            var mid = (pA + pB) * 0.5f; for (var k = 0; k < _intersections.Count; k++) if (_intersections[k].DistanceSquaredTo(mid) < 100f) return;
            if (_intersections.Count < 64) _intersections.Add(mid);
        }

        private void SpawnInitialAgents(WorldTerrainSampler terrain, Vector2 focusXZ, GameSimFrame frame)
        {
            _agents.Clear(); if (_tracks.Count == 0) return;
            var count = Math.Min(MaxTrafficAgents, Math.Max(8, _tracks.Count * 2));
            ProjectPointOnPolyline(_tracks[0].Points, focusXZ, out var focusDistM, out var primaryDistSq, out var segTan);
            var camFwd = _host?.CameraController?.ForwardXZ ?? Vector2.Zero; var alongSign = (camFwd.LengthSquared() > 0.01f && segTan.Dot(camFwd) < 0f) ? -1 : 1;
            var seedForeground = primaryDistSq <= 4225f;
            for (var i = 0; i < count; i++)
            {
                var isEmergency = (i % 7) == 5 && i >= 6; var isMilitary = AllowMilitaryEvents && (i % 9) == 8 && i >= 6;
                var kind = isMilitary ? MilitaryConvoyKinds[i % MilitaryConvoyKinds.Length] : (isEmergency ? "svp_specialcar1" : CivilianKinds[i % CivilianKinds.Length]);
                var agent = new AutonomousTrafficAgent { AgentId = 7000 + i, VehicleKind = kind, IsEmergency = isEmergency, BodyTint = isEmergency ? new Color(0.92f, 0.94f, 0.98f) : CivilianPalette[i % CivilianPalette.Length] };
                if (seedForeground && i < ForegroundBoulevardOffsetsM.Length && TryPlaceOnBoulevardSlot(agent, 0, focusDistM, ForegroundBoulevardOffsetsM[i], alongSign, i, terrain, frame)) { _agents.Add(agent); continue; }
                var fbIdx = i < 6 && _tracks.Count > 1 ? (i % Math.Min(3, _tracks.Count)) : (i % _tracks.Count); PlaceAgentNearFocusOnTrack(agent, fbIdx, _tracks[fbIdx], focusXZ, i, terrain, frame); _agents.Add(agent);
            }
        }

        private void ResolveConnectedTrackOffset(int startIdx, float focusDistM, float offsetM, int alongSign, int slot, out int roadIdx, out float distM, out int dirSign)
        {
            roadIdx = startIdx; var signedOff = offsetM * alongSign; distM = focusDistM + signedOff; dirSign = 1;
            for (var hop = 0; hop < 2; hop++)
            {
                var tr = _tracks[roadIdx]; var maxD = MathF.Max(3f, tr.TotalLengthM - 2.5f); if (distM >= 2.5f && distM <= maxD) return;
                var atEnd = distM > maxD; var overflow = atEnd ? (distM - tr.TotalLengthM) : -distM;
                if (!TryPickColinearLink(tr, atEnd, out var nextIdx, out var nextAtStart)) break;
                if (atEnd != nextAtStart) dirSign = -dirSign;
                roadIdx = nextIdx; distM = nextAtStart ? (2.5f + overflow) : (_tracks[nextIdx].TotalLengthM - 2.5f - overflow);
            }
            var fTr = _tracks[roadIdx]; var fMax = MathF.Max(3.5f, fTr.TotalLengthM - 2.5f); if (distM >= 2.5f && distM <= fMax) return;
            var span = MathF.Max(1f, fMax - 2.5f); var minF = alongSign > 0 ? 5.5f : 44.5f; var maxF = fTr.TotalLengthM - (alongSign > 0 ? 44.5f : 5.5f);
            distM = fTr.TotalLengthM >= 52f ? Math.Clamp(Math.Clamp(focusDistM, minF, MathF.Max(minF, maxF)) + signedOff, 2.5f, fMax) : 2.5f + span * (((slot % ForegroundBoulevardOffsetsM.Length) + 0.5f) / ForegroundBoulevardOffsetsM.Length);
        }

        private bool TryPickColinearLink(RoadLaneTrack tr, bool atEnd, out int nextIdx, out bool nextAtStart)
        {
            nextIdx = -1; nextAtStart = true; var bestDot = 0.35f; var links = atEnd ? tr.EndLinks : tr.StartLinks; var nPts = tr.Points.Length;
            var outDir = (atEnd ? (tr.Points[nPts - 1] - tr.Points[nPts - 2]) : (tr.Points[0] - tr.Points[1])).Normalized();
            for (var i = 0; i < links.Count; i++) { var lk = links[i]; var n = _tracks[lk.RoadIdx]; var m = n.Points.Length; var dot = outDir.Dot((lk.AtStart ? (n.Points[1] - n.Points[0]) : (n.Points[m - 2] - n.Points[m - 1])).Normalized()); if (dot > bestDot) { bestDot = dot; nextIdx = lk.RoadIdx; nextAtStart = lk.AtStart; } }
            return nextIdx >= 0;
        }

        private bool TryPlaceOnBoulevardSlot(AutonomousTrafficAgent a, int bvdIdx, float focusDistM, float offsetM, int alongSign, int salt, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            ResolveConnectedTrackOffset(bvdIdx, focusDistM, offsetM, alongSign, salt, out var roadIdx, out var distM, out var dirSign);
            var track = _tracks[roadIdx]; var dir = ((salt & 1) == 0 ? 1 : -1) * alongSign * dirSign; var laneOff = ComputeLaneOffset(track.WidthM);
            ResolveTrackDistance(track.Points, distM, out var segIdx, out var segT); ComputeSegmentPose(track, segIdx, segT, dir, laneOff, out var pos, out var yaw);
            if (!IsSlotClear(pos, yaw, a, frame)) return false;
            a.RoadIndex = roadIdx; a.Direction = dir; a.LaneOffsetM = laneOff; a.VehicleKind = CivilianKinds[salt % CivilianKinds.Length]; a.IsEmergency = false;
            a.TargetSpeedMps = ForegroundSlotSpeedsMps[salt % ForegroundSlotSpeedsMps.Length]; a.CurrentSpeedMps = a.TargetSpeedMps;
            a.SwerveOffsetM = 0f; a.BlockTimerSec = 0f; a.YieldReason = TrafficYieldReason.None; a.WaypointIndex = segIdx; a.SegmentT = segT;
            PlaceAgentOnSegment(a, track, terrain); return true;
        }

        private void PlaceAgentNearFocusOnTrack(AutonomousTrafficAgent a, int roadIdx, RoadLaneTrack track, Vector2 focusXZ, int salt, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            ProjectPointOnPolyline(track.Points, focusXZ, out var focusDistM, out _, out _);
            a.RoadIndex = roadIdx; a.Direction = (salt & 1) == 0 ? 1 : -1; a.LaneOffsetM = ComputeLaneOffset(track.WidthM);
            a.TargetSpeedMps = Math.Clamp(track.SpeedLimitMps * (a.IsEmergency ? 1.08f : (0.76f + (salt % 3) * 0.08f)), 6.5f, 10.5f); a.CurrentSpeedMps = a.TargetSpeedMps * 0.92f; a.SwerveOffsetM = 0f; a.BlockTimerSec = 0f;
            for (var attempt = 0; attempt < 5; attempt++) { var off = ((salt % 5) - 2) * 18f + attempt * 15f * ((attempt & 1) == 0 ? 1f : -1f); ResolveTrackDistance(track.Points, Math.Clamp(focusDistM + off, 2f, MathF.Max(3f, track.TotalLengthM - 2f)), out var segIdx, out var segT); a.WaypointIndex = segIdx; a.SegmentT = segT; PlaceAgentOnSegment(a, track, terrain); if (IsSlotClear(new Vector2(a.X, a.Z), a.YawRad, a, frame)) return; }
        }

        private static float ComputeLaneOffset(float widthM) => widthM >= 8.5f ? 2.75f : Math.Clamp(widthM * 0.24f, 1.75f, 2.45f);

        private bool TryGetLivePlayerVehicle(GodotVehiclePhysicsController playerVeh, out Vector2 pos, out Vector2 fwd)
        {
            var drive = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.DriveController;
            if (drive != null && drive.IsActive && !drive.IsHorse) { pos = new Vector2(drive.Position.X, drive.Position.Z); fwd = new Vector2(MathF.Sin(drive.YawRad), MathF.Cos(drive.YawRad)); return true; }
            if (playerVeh != null && playerVeh.IsPlayerDriving) { var k = playerVeh.State.Kinematics; pos = new Vector2(k.X, k.Z); fwd = new Vector2(MathF.Sin(k.Yaw), MathF.Cos(k.Yaw)); return true; }
            pos = default; fwd = default; return false;
        }

        private static bool IsInPlayerDriveClearZone(Vector2 carPos, Vector2 carFwd, Vector2 pvPos, Vector2 pvFwd)
        {
            if (carFwd.Dot(pvFwd) <= 0.45f) return false;
            var d = carPos - pvPos; var along = d.Dot(pvFwd);
            return MathF.Abs(d.X * pvFwd.Y - d.Y * pvFwd.X) < 3.6f && along >= -18.0f && along <= 24.0f;
        }

        private void EnforceZoneGuards(WorldTerrainSampler terrain)
        {
            var supSq = _suppressRemainingSec > 0f ? _suppressRadiusM * _suppressRadiusM : -1f;
            for (var i = 0; i < _agents.Count; i++)
            {
                var a = _agents[i]; var aPos = new Vector2(a.X, a.Z);
                if (supSq >= 0f && aPos.DistanceSquaredTo(_suppressCenterXZ) <= supSq) { RelocateAgentOutOfZone(a, _suppressCenterXZ, _suppressRadiusM + 25f, terrain, false); continue; }
                if (_hasPlayerVeh && IsInPlayerDriveClearZone(aPos, new Vector2(MathF.Sin(a.YawRad), MathF.Cos(a.YawRad)), _playerVehPos, _playerVehFwd)) RelocateAgentOutOfZone(a, _playerVehPos, 38f, terrain, true);
            }
        }

        private void RelocateAgentOutOfZone(AutonomousTrafficAgent a, Vector2 avoidXZ, float minDistM, WorldTerrainSampler terrain, bool allowOppositeLane)
        {
            if (_tracks.Count == 0) return;
            var minSq = minDistM * minDistM; var start = (a.RoadIndex + 1 + (a.AgentId % _tracks.Count)) % _tracks.Count;
            var bestTr = a.RoadIndex; var bestWp = 0; var bestT = 0.5f; var bestDistSq = -1f;
            for (var k = 0; k < _tracks.Count; k++)
            {
                var idx = (start + k) % _tracks.Count; var tr = _tracks[idx]; var lastWp = Math.Max(0, tr.Points.Length - 2);
                for (var s = 0; s < 3; s++)
                {
                    var wp = s == 0 ? 0 : (s == 1 ? lastWp / 2 : lastWp); var t = s == 0 ? 0.08f : (s == 1 ? 0.5f : 0.92f);
                    var p = tr.Points[wp].Lerp(tr.Points[wp + 1], t); var dSq = p.DistanceSquaredTo(avoidXZ);
                    if (dSq > bestDistSq) { bestDistSq = dSq; bestTr = idx; bestWp = wp; bestT = t; }
                    if (dSq < minSq) continue;
                    ApplyRelocatedPose(a, idx, wp, t, avoidXZ, terrain, allowOppositeLane); return;
                }
            }
            ApplyRelocatedPose(a, bestTr, bestWp, bestT, avoidXZ, terrain, allowOppositeLane);
        }

        private void ApplyRelocatedPose(AutonomousTrafficAgent a, int roadIdx, int wpIdx, float segT, Vector2 avoidXZ, WorldTerrainSampler terrain, bool allowOppositeLane)
        {
            var tr = _tracks[roadIdx]; a.RoadIndex = roadIdx; a.WaypointIndex = wpIdx; a.SegmentT = segT; a.LaneOffsetM = ComputeLaneOffset(tr.WidthM);
            var segDir = (tr.Points[wpIdx + 1] - tr.Points[wpIdx]).Normalized(); var pt = tr.Points[wpIdx].Lerp(tr.Points[wpIdx + 1], segT);
            a.Direction = allowOppositeLane && _hasPlayerVeh ? (segDir.Dot(_playerVehFwd) >= 0f ? -1 : 1) : (segDir.Dot(pt - avoidXZ) >= 0f ? 1 : -1);
            a.SwerveOffsetM = 0f; a.BlockTimerSec = 0f; a.YieldReason = TrafficYieldReason.None; a.CurrentSpeedMps = a.TargetSpeedMps;
            PlaceAgentOnSegment(a, tr, terrain);
        }

        private bool IsSlotClear(Vector2 pos, float yaw, AutonomousTrafficAgent ignore, GameSimFrame frame)
        {
            var fwd = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
            if (_hasPlayerVeh && IsInPlayerDriveClearZone(pos, fwd, _playerVehPos, _playerVehFwd)) return false;
            if (_suppressRemainingSec > 0f && pos.DistanceSquaredTo(_suppressCenterXZ) <= _suppressRadiusM * _suppressRadiusM) return false;
            for (var i = 0; i < _agents.Count; i++) { var o = _agents[i]; if (ReferenceEquals(o, ignore)) continue; var d = new Vector2(o.X - pos.X, o.Z - pos.Y); var sameDir = new Vector2(MathF.Sin(o.YawRad), MathF.Cos(o.YawRad)).Dot(fwd) > 0.35f; if (MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.15f && MathF.Abs(d.Dot(fwd)) < (sameDir ? 7.5f : 5.2f)) return false; }
            if (frame?.Cars == null) return true;
            for (var i = 0; i < frame.Cars.Count; i++) { var p = frame.Cars[i]; var d = new Vector2(p.X - pos.X, p.Z - pos.Y); if (MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.15f && MathF.Abs(d.Dot(fwd)) < 5.5f) return false; }
            return true;
        }

        private void StepAgent(AutonomousTrafficAgent a, int selfIdx, float dt, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            var track = _tracks[a.RoadIndex]; if (a.HonkCooldownSec > 0f) a.HonkCooldownSec = MathF.Max(0f, a.HonkCooldownSec - dt);
            var yieldReason = EvaluateYield(a, selfIdx, track, frame, out var desiredSpeed); a.YieldReason = yieldReason;
            if (yieldReason == TrafficYieldReason.ZombieHorde || (yieldReason == TrafficYieldReason.VehicleAhead && a.CurrentSpeedMps < 0.8f))
            {
                a.BlockTimerSec += dt; if (a.BlockTimerSec > 1.2f && a.HonkCooldownSec <= 0f) { HonksTriggered++; a.HonkCooldownSec = 2.6f; }
                if (a.BlockTimerSec > (yieldReason == TrafficYieldReason.ZombieHorde ? 1.5f : 3.8f)) { a.SwerveOffsetM = Mathf.MoveToward(a.SwerveOffsetM, 1.15f, dt * 1.3f); desiredSpeed = MathF.Max(desiredSpeed, 3.8f); }
            }
            else { a.BlockTimerSec = MathF.Max(0f, a.BlockTimerSec - dt * 2f); a.SwerveOffsetM = Mathf.MoveToward(a.SwerveOffsetM, 0f, dt * 1.2f); }
            if (yieldReason == TrafficYieldReason.RedLight) RedLightYieldCount++;
            a.CurrentSpeedMps = Mathf.MoveToward(a.CurrentSpeedMps, desiredSpeed, (desiredSpeed < a.CurrentSpeedMps ? 11.5f : 5.8f) * dt);
            AdvanceAlongPolyline(a, ref track, a.CurrentSpeedMps * dt); PlaceAgentOnSegment(a, track, terrain);
        }

        private TrafficYieldReason EvaluateYield(AutonomousTrafficAgent a, int selfIdx, RoadLaneTrack track, GameSimFrame frame, out float desiredSpeed)
        {
            desiredSpeed = a.TargetSpeedMps; var fwd = new Vector2(MathF.Sin(a.YawRad), MathF.Cos(a.YawRad)); var pos = new Vector2(a.X, a.Z);
            if (ShouldYieldForRedLight(a, track, pos, fwd)) { desiredSpeed = 0f; return TrafficYieldReason.RedLight; }
            if (CheckLeadingVehicleYield(a, selfIdx, fwd, ref desiredSpeed)) return TrafficYieldReason.VehicleAhead;
            if (CheckPedestrianAhead(a, fwd, frame, ref desiredSpeed)) return TrafficYieldReason.VehicleAhead;
            if (CheckZombieHordeAhead(a, fwd, frame)) { desiredSpeed = 0f; return TrafficYieldReason.ZombieHorde; }
            return TrafficYieldReason.None;
        }

        private bool ShouldYieldForRedLight(AutonomousTrafficAgent a, RoadLaneTrack track, Vector2 pos, Vector2 fwd)
        {
            var phase = GetLightPhase(track.IsEastWest, _lightClockSec); if (a.IsEmergency || phase == TrafficLightPhase.Green) return false;
            for (var k = 0; k < _intersections.Count; k++) { var toInt = _intersections[k] - pos; var ahead = toInt.Dot(fwd); if (ahead > 2.0f && ahead < StopRangeM && MathF.Abs(toInt.X * fwd.Y - toInt.Y * fwd.X) < 8.5f && (phase == TrafficLightPhase.Red || ahead > 8.5f)) return true; }
            return false;
        }

        private bool CheckLeadingVehicleYield(AutonomousTrafficAgent a, int selfIdx, Vector2 fwd, ref float desiredSpeed)
        {
            for (var j = 0; j < _agents.Count; j++) { if (j == selfIdx) continue; var o = _agents[j]; if (new Vector2(MathF.Sin(o.YawRad), MathF.Cos(o.YawRad)).Dot(fwd) < 0.35f) continue; var d = new Vector2(o.X - a.X, o.Z - a.Z); var ahead = d.Dot(fwd); if (ahead > 0.8f && ahead < FollowClearanceM && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.1f) { desiredSpeed = ahead < 7.2f ? 0f : MathF.Min(desiredSpeed, o.CurrentSpeedMps * 0.85f); return true; } }
            if (_hasPlayerVeh && fwd.Dot(_playerVehFwd) > 0.45f) { var d = new Vector2(_playerVehPos.X - a.X, _playerVehPos.Y - a.Z); var ahead = d.Dot(fwd); if (ahead > 1.2f && ahead < 26.0f && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 3.6f) { desiredSpeed = 0f; return true; } }
            return false;
        }

        private static bool CheckPedestrianAhead(AutonomousTrafficAgent a, Vector2 fwd, GameSimFrame frame, ref float desiredSpeed)
        {
            if (frame?.Pedestrians == null) return false;
            for (var i = 0; i < frame.Pedestrians.Count; i++) { var p = frame.Pedestrians[i]; var d = new Vector2(p.X - a.X, p.Z - a.Z); var ahead = d.Dot(fwd); if (ahead > 0.8f && ahead < 10.5f && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.0f) { desiredSpeed = ahead < 5.0f ? 0f : MathF.Min(desiredSpeed, 2.2f); return true; } }
            return false;
        }

        private static bool CheckZombieHordeAhead(AutonomousTrafficAgent a, Vector2 fwd, GameSimFrame frame)
        {
            if (frame?.Zombies == null) return false; var nearby = 0;
            for (var z = 0; z < frame.Zombies.Count; z++) { var d = new Vector2(frame.Zombies[z].X - a.X, frame.Zombies[z].Z - a.Z); var ahead = d.Dot(fwd); if (ahead > 1.0f && ahead < ZombieYieldM && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.8f && ++nearby >= 2) return true; }
            return false;
        }

        private void AdvanceAlongPolyline(AutonomousTrafficAgent a, ref RoadLaneTrack track, float distM)
        {
            if (distM <= 0.0001f) return;
            a.SegmentT += (distM / MathF.Max(0.5f, track.Points[a.WaypointIndex].DistanceTo(track.Points[a.WaypointIndex + 1]))) * a.Direction;
            if (a.SegmentT > 1f) { a.SegmentT -= 1f; if (a.WaypointIndex + 1 < track.Points.Length - 1) { a.WaypointIndex++; return; } TransitionAtRoadEnd(a, ref track, true); }
            else if (a.SegmentT < 0f) { a.SegmentT += 1f; if (a.WaypointIndex > 0) { a.WaypointIndex--; return; } TransitionAtRoadEnd(a, ref track, false); }
        }

        private void TransitionAtRoadEnd(AutonomousTrafficAgent a, ref RoadLaneTrack track, bool reachedEnd)
        {
            var links = reachedEnd ? track.EndLinks : track.StartLinks;
            if (links.Count > 0)
            {
                var pick = links[(a.AgentId + a.WaypointIndex) % links.Count];
                a.RoadIndex = pick.RoadIdx; track = _tracks[a.RoadIndex]; a.Direction = pick.AtStart ? 1 : -1;
                a.WaypointIndex = pick.AtStart ? 0 : Math.Max(0, track.Points.Length - 2); a.SegmentT = pick.AtStart ? 0.02f : 0.98f; return;
            }
            a.Direction = -a.Direction; a.SegmentT = Math.Clamp(a.SegmentT, 0.02f, 0.98f);
        }

        private static void ComputeSegmentPose(RoadLaneTrack track, int wpIdx, float segT, int dir, float laneOff, out Vector2 pos, out float yaw)
        {
            var p0 = track.Points[wpIdx]; var p1 = track.Points[wpIdx + 1]; var fwd = (dir >= 0 ? (p1 - p0) : (p0 - p1)).Normalized();
            pos = p0.Lerp(p1, Math.Clamp(segT, 0f, 1f)) + new Vector2(-fwd.Y, fwd.X) * laneOff; yaw = MathF.Atan2(fwd.X, fwd.Y);
        }

        private void PlaceAgentOnSegment(AutonomousTrafficAgent a, RoadLaneTrack track, WorldTerrainSampler terrain)
        {
            ComputeSegmentPose(track, a.WaypointIndex, a.SegmentT, a.Direction, a.LaneOffsetM + a.SwerveOffsetM, out var pos, out var yaw);
            a.X = pos.X; a.Z = pos.Y; a.YawRad = yaw; var dir = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
            var surface = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            var yc = SampleRoadY(terrain, surface, a.X, a.Z);
            var yf = SampleRoadY(terrain, surface, a.X + dir.X * 1.5f, a.Z + dir.Y * 1.5f);
            var yr = SampleRoadY(terrain, surface, a.X - dir.X * 1.5f, a.Z - dir.Y * 1.5f);
            a.Y = yc; a.PitchRad = Math.Clamp(MathF.Atan2(yr - yf, 3.0f), -0.32f, 0.32f); a.RollRad = 0f;
        }

        private static float SampleRoadY(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float x, float z) => surface != null ? surface.SampleGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);

        private void BuildBatchedVisuals(Node3D parent, ZomberaMain host)
        {
            _root = new Node3D { Name = "AutonomousTrafficG34" }; parent.AddChild(_root);
            Mesh mesh = (host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.GetVehicleMesh("svp_sedan1", out _meshBottomY, out _meshBoundsSize);
            if (mesh == null) { mesh = new BoxMesh { Size = new Vector3(1.82f, 1.24f, 4.10f), Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.55f, Metallic = 0.25f } }; _meshBottomY = -0.62f; _meshBoundsSize = new Vector3(1.82f, 1.24f, 4.10f); }
            var worldAabb = new Aabb(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
            _carMultiMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = MaxTrafficAgents, VisibleInstanceCount = 0, Mesh = mesh };
            _carInstance = new MultiMeshInstance3D { Name = "TrafficCarsMultiMesh", Multimesh = _carMultiMesh, CustomAabb = worldAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 0f }; _root.AddChild(_carInstance);
            var lightBox = new BoxMesh { Size = new Vector3(0.75f, 0.16f, 0.24f), Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } };
            _sirenMultiMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = MaxTrafficAgents * 5, VisibleInstanceCount = 0, Mesh = lightBox };
            _sirenInstance = new MultiMeshInstance3D { Name = "TrafficEmergencyLightbars", Multimesh = _sirenMultiMesh, CustomAabb = worldAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 0f }; _root.AddChild(_sirenInstance); SyncMultiMeshes();
        }

        private void SyncMultiMeshes()
        {
            if (_sirenMultiMesh == null) return;
            var actorSys = _host?.Subsystems?.ActorSystem as GodotRealActorSystem; var vehPool = actorSys?.Vehicles; var usePool = vehPool != null && vehPool.LoadedVehicleGlbCount > 0;
            var los = _host?.TacticalVision; var filterLos = los != null && los.IsVisionFilterActive;
            var list = _agents;
            if (filterLos) { _visAgents.Clear(); var pad = los.IsObserverIndoors ? 0.30f : 2.20f; for (var i = 0; i < _agents.Count; i++) if (los.IsPointVisible(_agents[i].X, _agents[i].Z, pad)) _visAgents.Add(_agents[i]); list = _visAgents; }
            var count = Math.Min(list.Count, MaxTrafficAgents); var lightIdx = 0; var flashRed = ((int)(_lightClockSec * 7f) & 1) == 0;
            if (usePool) { vehPool.SyncAutonomousTraffic(list, _host?.WorldScene?.Terrain, actorSys.WalkableSurface); if (_carMultiMesh != null) { _carMultiMesh.VisibleInstanceCount = 0; _carInstance.Visible = false; } }
            for (var i = 0; i < count; i++)
            {
                var a = list[i]; var basis = Basis.FromEuler(new Vector3(a.PitchRad, a.YawRad, a.RollRad));
                var bY = _meshBottomY; var sz = _meshBoundsSize; if (usePool) vehPool.GetVehicleMesh(a.VehicleKind, out bY, out sz);
                var origin = new Vector3(a.X, a.Y - bY + 0.02f, a.Z);
                if (!usePool) { _carMultiMesh.SetInstanceTransform(i, new Transform3D(basis, origin)); _carMultiMesh.SetInstanceColor(i, a.BodyTint.SrgbToLinear()); }
                EmitAgentLights(a, basis, origin, bY, sz, flashRed, ref lightIdx);
            }
            if (!usePool) { _carMultiMesh.VisibleInstanceCount = count; _carInstance.Visible = count > 0; }
            _sirenMultiMesh.VisibleInstanceCount = lightIdx; _sirenInstance.Visible = lightIdx > 0;
        }

        private void EmitAgentLights(AutonomousTrafficAgent a, Basis b, Vector3 origin, float bottomY, Vector3 bounds, bool flashRed, ref int idx)
        {
            if (a.IsEmergency && idx < _sirenMultiMesh.InstanceCount) { _sirenMultiMesh.SetInstanceTransform(idx, new Transform3D(b, origin + b.Y * (bottomY + bounds.Y + 0.08f))); _sirenMultiMesh.SetInstanceColor(idx++, (flashRed ? new Color(0.95f, 0.14f, 0.18f) : new Color(0.18f, 0.48f, 0.98f)).SrgbToLinear()); }
            if ((!_darkHeadlights && a.CurrentSpeedMps <= 0.5f) || idx + 4 > _sirenMultiMesh.InstanceCount) return;
            var lens = b * Basis.FromScale(_darkHeadlights ? new Vector3(0.30f, 0.65f, 0.28f) : new Vector3(0.24f, 0.50f, 0.20f));
            var hw = Math.Clamp(bounds.X * 0.34f, 0.45f, 0.72f); var hz = Math.Clamp(bounds.Z * 0.49f, 1.55f, 2.25f); var hy = bottomY + Math.Clamp(bounds.Y * 0.42f, 0.50f, 0.72f);
            for (var sx = -1; sx <= 1; sx += 2) { _sirenMultiMesh.SetInstanceTransform(idx, new Transform3D(lens, origin + b.X * (sx * hw) + b.Y * hy + b.Z * hz)); _sirenMultiMesh.SetInstanceColor(idx++, new Color(1.0f, 0.96f, 0.82f).SrgbToLinear()); _sirenMultiMesh.SetInstanceTransform(idx, new Transform3D(lens, origin + b.X * (sx * hw) + b.Y * (hy + 0.04f) - b.Z * hz)); _sirenMultiMesh.SetInstanceColor(idx++, new Color(0.96f, 0.15f, 0.14f).SrgbToLinear()); }
        }

        private static void ProjectPointOnPolyline(Vector2[] pts, Vector2 focus, out float bestAlongM, out float bestDistSq, out Vector2 bestTan)
        {
            bestAlongM = 0f; bestDistSq = float.MaxValue; bestTan = Vector2.Right; var accum = 0f;
            for (var i = 0; i + 1 < pts.Length; i++) { var a = pts[i]; var ab = pts[i + 1] - a; var lenSq = ab.LengthSquared(); var len = MathF.Sqrt(lenSq); var t = lenSq > 1e-4f ? Math.Clamp((focus - a).Dot(ab) / lenSq, 0f, 1f) : 0f; var dSq = (a + ab * t).DistanceSquaredTo(focus); if (dSq < bestDistSq) { bestDistSq = dSq; bestAlongM = accum + t * len; bestTan = len > 1e-3f ? ab / len : Vector2.Right; } accum += len; }
        }

        private static void ResolveTrackDistance(Vector2[] pts, float distM, out int segIdx, out float segT)
        { var rem = MathF.Max(0f, distM); for (var i = 0; i + 1 < pts.Length; i++) { var len = MathF.Max(0.1f, pts[i].DistanceTo(pts[i + 1])); if (rem <= len || i == pts.Length - 2) { segIdx = i; segT = Math.Clamp(rem / len, 0.02f, 0.98f); return; } rem -= len; } segIdx = 0; segT = 0.5f; }

        private static float ComputePolylineLength(Vector2[] pts) { var t = 0f; for (var i = 1; i < pts.Length; i++) t += pts[i - 1].DistanceTo(pts[i]); return t; }
    }
}
