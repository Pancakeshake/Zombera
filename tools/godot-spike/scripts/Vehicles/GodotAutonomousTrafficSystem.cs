// GodotAutonomousTrafficSystem.cs — Milestone G34 + Wave 2 L4 autonomous road traffic AI:
// prioritizes nearest wide boulevard polylines around live focusXZ, immediately seeds 6+ active
// rolling civilian cars inside [-30m..+40m] of both boulevard lanes (±2.8m, 10.5-13 m/s) with
// parked-car & refuge-island clearance, pedestrian/vehicle yielding, headlights, and 1-draw MultiMesh.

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
        private const float TeleportRehomeDistSq = 62500f, BoulevardJumpDistSq = 2025f, WheelRadius = 0.26f;

        private static readonly float[] ForegroundBoulevardOffsetsM = { -28f, -18f, -8f, 6f, 18f, 32f };
        private static readonly string[] CivilianKinds = { "svp_sedan1", "svp_car1", "svp_jeep1", "svp_microbus1", "svp_sportcar1", "svp_truck1" };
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
        private readonly Dictionary<int, float> _wheelAngleById = new(32);
        private ZomberaMain _host;
        private Node3D _root;
        private MultiMesh _carMultiMesh, _sirenMultiMesh, _wheelMultiMesh;
        private MultiMeshInstance3D _carInstance, _sirenInstance, _wheelInstance;
        private float _meshBottomY, _lightClockSec, _rehomeCooldownSec;
        private Vector3 _meshBoundsSize = new(1.90f, 1.20f, 4.10f);
        private Vector2 _homedFocusXZ;
        private bool _hasHomedFocus, _darkHeadlights;
        private ulong _lastSyncMs;

        public bool AllowMilitaryEvents { get; set; }
        public IReadOnlyList<AutonomousTrafficAgent> Agents => _agents;
        public int ActiveAgentCount => _agents.Count;
        public int RoadTrackCount => _tracks.Count;
        public int IntersectionCount => _intersections.Count;
        public int HonksTriggered { get; private set; }
        public int RedLightYieldCount { get; private set; }

        public void Initialize(ZomberaMain host, Node3D parent)
        {
            _host = host; _homedFocusXZ = host?.CityCenter ?? Vector2.Zero; _hasHomedFocus = true;
            ExtractRoadTracks(host?.WorldScene, _homedFocusXZ);
            SpawnInitialAgents(host?.WorldScene?.Terrain, _homedFocusXZ, host?.LastFrame);
            if (parent != null) BuildBatchedVisuals(parent, host);
        }

        public TrafficLightPhase GetLightPhase(bool isEastWest, float clockSec)
        {
            var t = ((clockSec + (isEastWest ? LightCycleSec * 0.5f : 0f)) % LightCycleSec + LightCycleSec) % LightCycleSec;
            return t < GreenSec ? TrafficLightPhase.Green : (t < GreenSec + YellowSec ? TrafficLightPhase.Yellow : TrafficLightPhase.Red);
        }

        public void Update(float dt, Vector2 focusXZ, WorldTerrainSampler terrain, GameSimFrame frame, GodotVehiclePhysicsController playerVeh = null)
        {
            if (dt <= 0f) return;
            var clampedDt = Math.Clamp(dt, 0.001f, 0.1f);
            _darkHeadlights = frame != null && (frame.SimHours < 6.5f || frame.SimHours >= 18.0f);
            MaybeRehomeAroundFocus(clampedDt, focusXZ, terrain, frame);
            if (_agents.Count == 0 || _tracks.Count == 0) return;
            _lightClockSec = (_lightClockSec + clampedDt) % (LightCycleSec * 100f);
            for (var i = 0; i < _agents.Count; i++) StepAgent(_agents[i], i, clampedDt, terrain, frame, playerVeh);
            SyncMultiMeshes();
        }

        public (bool Ok, int AgentsCount, bool YieldOk) RunSelfTest(WorldTerrainSampler terrain)
        {
            if (_tracks.Count == 0) BuildSyntheticIntersectionTracks(_host?.CityCenter ?? Vector2.Zero);
            if (_agents.Count == 0) SpawnInitialAgents(terrain, _homedFocusXZ, null);
            var savedFocus = _homedFocusXZ; var savedClock = _lightClockSec;
            var movedCount = VerifyActiveRollingCars(terrain, savedFocus);
            var teleportFocus = PickDistantRoadFocus(savedFocus);
            Update(0.05f, teleportFocus, terrain, null, null);
            var rehomedNearby = CountAgentsWithin(teleportFocus, 65f);
            RehomeAll(savedFocus, terrain, null);
            var observedRedYield = VerifyRedLightYield(terrain, savedFocus);
            _lightClockSec = savedClock;
            var dlgLib = GodotOrchDialogueLibrary.EnsureLoaded();
            var activeCarsOk = _agents.Count >= 4 && movedCount >= 4 && rehomedNearby >= 4 && observedRedYield;
            GD.Print($"[TrafficDialogue] ActiveCarsCheck={(activeCarsOk ? "PASS" : "FAIL")} DialogueLines={dlgLib.TotalLineCount} Moved={movedCount} Rehomed={rehomedNearby}");
            return (activeCarsOk, _agents.Count, observedRedYield);
        }

        private Vector2 PickDistantRoadFocus(Vector2 origin)
        {
            var polys = _host?.WorldScene?.Polylines;
            if (polys == null) return origin + new Vector2(320f, 140f);
            for (var i = 0; i < polys.Count; i++)
            {
                var p = polys[i];
                if (p?.pointsXZ == null || p.pointsXZ.Count < 2 || p.isServiceLane) continue;
                var mid = p.pointsXZ[p.pointsXZ.Count / 2]; var cand = new Vector2(mid.x, mid.y);
                var dSq = cand.DistanceSquaredTo(origin);
                if (dSq > 70225f && dSq < 3240000f) return cand;
            }
            return origin + new Vector2(320f, 140f);
        }

        public void Dispose() { if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree(); _root = null; }

        private int VerifyActiveRollingCars(WorldTerrainSampler terrain, Vector2 focusXZ)
        {
            var starts = new Vector2[_agents.Count];
            for (var i = 0; i < _agents.Count; i++) starts[i] = new Vector2(_agents[i].X, _agents[i].Z);
            _lightClockSec = 1.0f;
            for (var s = 0; s < 35; s++) Update(0.05f, focusXZ, terrain, null, null);
            var moved = 0;
            for (var i = 0; i < _agents.Count && i < starts.Length; i++) if (new Vector2(_agents[i].X, _agents[i].Z).DistanceSquaredTo(starts[i]) > 4.0f) moved++;
            return moved;
        }

        private bool VerifyRedLightYield(WorldTerrainSampler terrain, Vector2 focusXZ)
        {
            if (_intersections.Count == 0 || _tracks.Count == 0 || _agents.Count == 0) return false;
            var a = _agents[0]; var pts = _tracks[0].Points; var dir = (pts[1] - pts[0]).Normalized(); var savedInt = _intersections[0];
            a.IsEmergency = false; a.RoadIndex = 0; a.Direction = 1; a.WaypointIndex = 0; a.SegmentT = 0.05f; a.CurrentSpeedMps = 9.0f; a.SwerveOffsetM = 0f;
            PlaceAgentOnSegment(a, _tracks[0], terrain);
            _intersections[0] = pts[0].Lerp(pts[1], 0.05f) + dir * 8.5f;
            _lightClockSec = _tracks[0].IsEastWest ? 2.5f : 11.5f;
            var observed = false;
            for (var s = 0; s < 15; s++) { Update(0.05f, focusXZ, terrain, null, null); if (a.YieldReason == TrafficYieldReason.RedLight && a.CurrentSpeedMps < 7.0f) observed = true; }
            _intersections[0] = savedInt;
            return observed;
        }

        private void MaybeRehomeAroundFocus(float dt, Vector2 focusXZ, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            var driftSq = focusXZ.DistanceSquaredTo(_homedFocusXZ);
            if (!_hasHomedFocus || driftSq > TeleportRehomeDistSq || (driftSq > BoulevardJumpDistSq && CountAgentsWithin(focusXZ, 55f) < 4)) { RehomeAll(focusXZ, terrain, frame); return; }
            if (_rehomeCooldownSec > 0f) { _rehomeCooldownSec = MathF.Max(0f, _rehomeCooldownSec - dt); return; }
            if (CountAgentsWithin(focusXZ, 55f) >= 4) { _rehomeCooldownSec = 2.0f; return; }
            if (driftSq > 3600f && !HasTrackNear(focusXZ, 75f)) { RehomeAll(focusXZ, terrain, frame); return; }
            RecycleForegroundBoulevardAgents(focusXZ, terrain, frame);
            _rehomeCooldownSec = 2.8f;
        }

        private void RehomeAll(Vector2 focusXZ, WorldTerrainSampler terrain, GameSimFrame frame)
        { _homedFocusXZ = focusXZ; _hasHomedFocus = true; _rehomeCooldownSec = 2.2f; ExtractRoadTracks(_host?.WorldScene, focusXZ); SpawnInitialAgents(terrain, focusXZ, frame); }

        private void RecycleForegroundBoulevardAgents(Vector2 focusXZ, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            if (_tracks.Count == 0) return;
            var bvd = _tracks[0]; ProjectPointOnPolyline(bvd.Points, focusXZ, out var focusDistM, out var distSq);
            if (distSq > 4225f) return;
            var seeded = 0;
            for (var i = 0; i < _agents.Count && seeded < ForegroundBoulevardOffsetsM.Length; i++)
            {
                var a = _agents[i];
                if (new Vector2(a.X, a.Z).DistanceSquaredTo(focusXZ) <= 5625f) continue;
                if (TryPlaceOnBoulevardOffset(a, 0, bvd, focusDistM + ForegroundBoulevardOffsetsM[seeded], seeded, terrain, frame)) seeded++;
            }
        }

        private int CountAgentsWithin(Vector2 focusXZ, float radiusM)
        { var rSq = radiusM * radiusM; var c = 0; for (var i = 0; i < _agents.Count; i++) if (new Vector2(_agents[i].X, _agents[i].Z).DistanceSquaredTo(focusXZ) <= rSq) c++; return c; }

        private bool HasTrackNear(Vector2 focusXZ, float radiusM)
        { var rSq = radiusM * radiusM; for (var i = 0; i < _tracks.Count; i++) { ProjectPointOnPolyline(_tracks[i].Points, focusXZ, out _, out var d); if (d <= rSq) return true; } return false; }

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
                    var p = polys[i];
                    if (p?.pointsXZ == null || p.pointsXZ.Count < 2 || p.isServiceLane) continue;
                    var pts = new Vector2[p.pointsXZ.Count];
                    for (var k = 0; k < p.pointsXZ.Count; k++) { var v = p.pointsXZ[k]; pts[k] = new Vector2(v.x, v.y); }
                    var len = ComputePolylineLength(pts);
                    if (len < 18f) continue;
                    var span = pts[pts.Length - 1] - pts[0]; var width = Math.Clamp(p.widthMeters > 1f ? p.widthMeters : 7.5f, 5.5f, 14f);
                    ProjectPointOnPolyline(pts, focusXZ, out _, out var minDistSq); var distM = MathF.Sqrt(minDistSq);
                    var bonus = width >= 9.0f ? (distM < 35f ? 110f : 65f) : (width >= 7.5f ? 22f : 0f);
                    scored.Add((new RoadLaneTrack { RoadId = p.id, Points = pts, WidthM = width, TotalLengthM = len, SpeedLimitMps = width >= 9.0f ? 12.8f : 10.5f, IsEastWest = MathF.Abs(span.X) >= MathF.Abs(span.Y) }, distM - bonus - MathF.Min(len, 180f) * 0.10f));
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
            _tracks.Add(new RoadLaneTrack { RoadId = 9002, WidthM = 9.2f, TotalLengthM = 220f, SpeedLimitMps = 12.0f, IsEastWest = false, Points = new[] { center + new Vector2(0f, -110f), center, center + new Vector2(0f, 110f) } });
            _intersections.Add(center);
        }

        private void BuildConnectivityAndIntersections()
        {
            for (var i = 0; i < _tracks.Count; i++)
            {
                var a = _tracks[i]; var aS = a.Points[0]; var aE = a.Points[a.Points.Length - 1];
                for (var j = i + 1; j < _tracks.Count; j++)
                { var b = _tracks[j]; var bS = b.Points[0]; var bE = b.Points[b.Points.Length - 1]; TryLink(i, a, aS, true, j, b, bS, true); TryLink(i, a, aS, true, j, b, bE, false); TryLink(i, a, aE, false, j, b, bS, true); TryLink(i, a, aE, false, j, b, bE, false); }
            }
            if (_intersections.Count == 0 && _tracks.Count > 0) _intersections.Add(_tracks[0].Points[_tracks[0].Points.Length - 1]);
        }

        private void TryLink(int iA, RoadLaneTrack a, Vector2 pA, bool aStart, int iB, RoadLaneTrack b, Vector2 pB, bool bStart)
        {
            if (pA.DistanceSquaredTo(pB) > LinkRadiusSq) return;
            if (aStart) a.StartLinks.Add((iB, bStart)); else a.EndLinks.Add((iB, bStart));
            if (bStart) b.StartLinks.Add((iA, aStart)); else b.EndLinks.Add((iA, aStart));
            var mid = (pA + pB) * 0.5f;
            for (var k = 0; k < _intersections.Count; k++) if (_intersections[k].DistanceSquaredTo(mid) < 100f) return;
            if (_intersections.Count < 64) _intersections.Add(mid);
        }

        private void SpawnInitialAgents(WorldTerrainSampler terrain, Vector2 focusXZ, GameSimFrame frame)
        {
            _agents.Clear();
            if (_tracks.Count == 0) return;
            var count = Math.Min(MaxTrafficAgents, Math.Max(8, _tracks.Count * 2));
            ProjectPointOnPolyline(_tracks[0].Points, focusXZ, out var focusDistM, out var primaryDistSq);
            var seedForeground = primaryDistSq <= 4225f;
            for (var i = 0; i < count; i++)
            {
                var isEmergency = (i % 7) == 5 && i >= 6;
                var isMilitary = AllowMilitaryEvents && (i % 9) == 8 && i >= 6;
                var kind = isMilitary ? MilitaryConvoyKinds[i % MilitaryConvoyKinds.Length] : (isEmergency ? "svp_specialcar1" : CivilianKinds[i % CivilianKinds.Length]);
                var agent = new AutonomousTrafficAgent { AgentId = 7000 + i, VehicleKind = kind, IsEmergency = isEmergency, BodyTint = isEmergency ? new Color(0.92f, 0.94f, 0.98f) : CivilianPalette[i % CivilianPalette.Length] };
                if (seedForeground && i < ForegroundBoulevardOffsetsM.Length && TryPlaceOnBoulevardOffset(agent, 0, _tracks[0], focusDistM + ForegroundBoulevardOffsetsM[i], i, terrain, frame)) { _agents.Add(agent); continue; }
                var roadIdx = i % _tracks.Count;
                PlaceAgentNearFocusOnTrack(agent, roadIdx, _tracks[roadIdx], focusXZ, i, terrain, frame);
                _agents.Add(agent);
            }
        }

        private bool TryPlaceOnBoulevardOffset(AutonomousTrafficAgent a, int roadIdx, RoadLaneTrack track, float targetDistM, int salt, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            a.RoadIndex = roadIdx; a.Direction = (salt & 1) == 0 ? 1 : -1; a.LaneOffsetM = ComputeLaneOffset(track.WidthM);
            a.TargetSpeedMps = Math.Clamp(10.6f + (salt % 4) * 0.75f, 10.2f, 13.0f); a.CurrentSpeedMps = a.TargetSpeedMps; a.SwerveOffsetM = 0f; a.BlockTimerSec = 0f;
            ResolveTrackDistance(track.Points, Math.Clamp(targetDistM, 3f, MathF.Max(4f, track.TotalLengthM - 3f)), out var segIdx, out var segT);
            a.WaypointIndex = segIdx; a.SegmentT = segT;
            PlaceAgentOnSegment(a, track, terrain);
            return HasClearSpawnSlot(a, frame);
        }

        private void PlaceAgentNearFocusOnTrack(AutonomousTrafficAgent a, int roadIdx, RoadLaneTrack track, Vector2 focusXZ, int salt, WorldTerrainSampler terrain, GameSimFrame frame)
        {
            ProjectPointOnPolyline(track.Points, focusXZ, out var focusDistM, out _);
            a.RoadIndex = roadIdx; a.Direction = (salt & 1) == 0 ? 1 : -1; a.LaneOffsetM = ComputeLaneOffset(track.WidthM);
            a.TargetSpeedMps = track.SpeedLimitMps * (a.IsEmergency ? 1.12f : (0.86f + (salt % 3) * 0.07f)); a.CurrentSpeedMps = a.TargetSpeedMps * 0.90f; a.SwerveOffsetM = 0f; a.BlockTimerSec = 0f;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var off = ((salt % 5) - 2) * 18f + attempt * 15f * ((attempt & 1) == 0 ? 1f : -1f);
                ResolveTrackDistance(track.Points, Math.Clamp(focusDistM + off, 2f, MathF.Max(3f, track.TotalLengthM - 2f)), out var segIdx, out var segT);
                a.WaypointIndex = segIdx; a.SegmentT = segT; PlaceAgentOnSegment(a, track, terrain);
                if (HasClearSpawnSlot(a, frame)) return;
            }
        }

        private static float ComputeLaneOffset(float widthM) => widthM >= 9.0f ? Math.Clamp(widthM * 0.25f, 2.68f, 2.92f) : Math.Clamp(widthM * 0.23f, 1.55f, 2.25f);

        private bool HasClearSpawnSlot(AutonomousTrafficAgent c, GameSimFrame frame)
        {
            var fwd = new Vector2(MathF.Sin(c.YawRad), MathF.Cos(c.YawRad));
            for (var i = 0; i < _agents.Count; i++)
            {
                var o = _agents[i]; if (ReferenceEquals(o, c)) continue;
                var dSq = (o.X - c.X) * (o.X - c.X) + (o.Z - c.Z) * (o.Z - c.Z);
                if (dSq < (new Vector2(MathF.Sin(o.YawRad), MathF.Cos(o.YawRad)).Dot(fwd) > 0.35f ? 169f : 25f)) return false;
            }
            if (frame?.Cars == null) return true;
            for (var i = 0; i < frame.Cars.Count; i++) { var p = frame.Cars[i]; if ((p.X - c.X) * (p.X - c.X) + (p.Z - c.Z) * (p.Z - c.Z) < 28f) return false; }
            return true;
        }

        private void StepAgent(AutonomousTrafficAgent a, int selfIdx, float dt, WorldTerrainSampler terrain, GameSimFrame frame, GodotVehiclePhysicsController playerVeh)
        {
            var track = _tracks[a.RoadIndex];
            if (a.HonkCooldownSec > 0f) a.HonkCooldownSec = MathF.Max(0f, a.HonkCooldownSec - dt);
            var yieldReason = EvaluateYield(a, selfIdx, track, frame, playerVeh, out var desiredSpeed);
            a.YieldReason = yieldReason;
            if (yieldReason == TrafficYieldReason.ZombieHorde || (yieldReason == TrafficYieldReason.VehicleAhead && a.CurrentSpeedMps < 0.8f))
            {
                a.BlockTimerSec += dt;
                if (a.BlockTimerSec > 1.2f && a.HonkCooldownSec <= 0f) { HonksTriggered++; a.HonkCooldownSec = 2.6f; }
                if (a.BlockTimerSec > (yieldReason == TrafficYieldReason.ZombieHorde ? 1.5f : 3.8f)) { a.SwerveOffsetM = Mathf.MoveToward(a.SwerveOffsetM, 1.15f, dt * 1.3f); desiredSpeed = MathF.Max(desiredSpeed, 3.8f); }
            }
            else { a.BlockTimerSec = MathF.Max(0f, a.BlockTimerSec - dt * 2f); a.SwerveOffsetM = Mathf.MoveToward(a.SwerveOffsetM, 0f, dt * 1.2f); }
            if (yieldReason == TrafficYieldReason.RedLight) RedLightYieldCount++;
            a.CurrentSpeedMps = Mathf.MoveToward(a.CurrentSpeedMps, desiredSpeed, (desiredSpeed < a.CurrentSpeedMps ? 11.5f : 5.8f) * dt);
            AdvanceAlongPolyline(a, ref track, a.CurrentSpeedMps * dt);
            PlaceAgentOnSegment(a, track, terrain);
        }

        private TrafficYieldReason EvaluateYield(AutonomousTrafficAgent a, int selfIdx, RoadLaneTrack track, GameSimFrame frame, GodotVehiclePhysicsController playerVeh, out float desiredSpeed)
        {
            desiredSpeed = a.TargetSpeedMps; var fwd = new Vector2(MathF.Sin(a.YawRad), MathF.Cos(a.YawRad)); var pos = new Vector2(a.X, a.Z);
            if (ShouldYieldForRedLight(a, track, pos, fwd)) { desiredSpeed = 0f; return TrafficYieldReason.RedLight; }
            if (CheckLeadingVehicleYield(a, selfIdx, fwd, playerVeh, ref desiredSpeed)) return TrafficYieldReason.VehicleAhead;
            if (CheckPedestrianAhead(a, fwd, frame, ref desiredSpeed)) return TrafficYieldReason.VehicleAhead;
            if (CheckZombieHordeAhead(a, fwd, frame)) { desiredSpeed = 0f; return TrafficYieldReason.ZombieHorde; }
            return TrafficYieldReason.None;
        }

        private bool ShouldYieldForRedLight(AutonomousTrafficAgent a, RoadLaneTrack track, Vector2 pos, Vector2 fwd)
        {
            var phase = GetLightPhase(track.IsEastWest, _lightClockSec);
            if (a.IsEmergency || phase == TrafficLightPhase.Green) return false;
            for (var k = 0; k < _intersections.Count; k++)
            { var toInt = _intersections[k] - pos; var ahead = toInt.Dot(fwd); if (ahead > 2.0f && ahead < StopRangeM && MathF.Abs(toInt.X * fwd.Y - toInt.Y * fwd.X) < 8.5f && (phase == TrafficLightPhase.Red || ahead > 8.5f)) return true; }
            return false;
        }

        private bool CheckLeadingVehicleYield(AutonomousTrafficAgent a, int selfIdx, Vector2 fwd, GodotVehiclePhysicsController playerVeh, ref float desiredSpeed)
        {
            for (var j = 0; j < _agents.Count; j++)
            {
                if (j == selfIdx) continue;
                var o = _agents[j]; if (new Vector2(MathF.Sin(o.YawRad), MathF.Cos(o.YawRad)).Dot(fwd) < 0.35f) continue;
                var d = new Vector2(o.X - a.X, o.Z - a.Z); var ahead = d.Dot(fwd);
                if (ahead > 0.8f && ahead < FollowClearanceM && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.1f) { desiredSpeed = ahead < 7.2f ? 0f : MathF.Min(desiredSpeed, o.CurrentSpeedMps * 0.85f); return true; }
            }
            if (playerVeh != null && playerVeh.IsPlayerDriving)
            { var d = new Vector2(playerVeh.State.Kinematics.X - a.X, playerVeh.State.Kinematics.Z - a.Z); var ahead = d.Dot(fwd); if (ahead > 1.2f && ahead < FollowClearanceM && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.4f) { desiredSpeed = 0f; return true; } }
            return false;
        }

        private static bool CheckPedestrianAhead(AutonomousTrafficAgent a, Vector2 fwd, GameSimFrame frame, ref float desiredSpeed)
        {
            if (frame?.Pedestrians == null) return false;
            for (var i = 0; i < frame.Pedestrians.Count; i++)
            { var p = frame.Pedestrians[i]; var d = new Vector2(p.X - a.X, p.Z - a.Z); var ahead = d.Dot(fwd); if (ahead > 0.8f && ahead < 10.5f && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.0f) { desiredSpeed = ahead < 5.0f ? 0f : MathF.Min(desiredSpeed, 2.2f); return true; } }
            return false;
        }

        private static bool CheckZombieHordeAhead(AutonomousTrafficAgent a, Vector2 fwd, GameSimFrame frame)
        {
            if (frame?.Zombies == null) return false; var nearby = 0;
            for (var z = 0; z < frame.Zombies.Count; z++)
            { var d = new Vector2(frame.Zombies[z].X - a.X, frame.Zombies[z].Z - a.Z); var ahead = d.Dot(fwd); if (ahead > 1.0f && ahead < ZombieYieldM && MathF.Abs(d.X * fwd.Y - d.Y * fwd.X) < 2.8f && ++nearby >= 2) return true; }
            return false;
        }

        private void AdvanceAlongPolyline(AutonomousTrafficAgent a, ref RoadLaneTrack track, float distM)
        {
            if (distM <= 0.0001f) return;
            var segLen = MathF.Max(0.5f, track.Points[a.WaypointIndex].DistanceTo(track.Points[a.WaypointIndex + 1]));
            a.SegmentT += (distM / segLen) * a.Direction;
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
                a.WaypointIndex = pick.AtStart ? 0 : Math.Max(0, track.Points.Length - 2); a.SegmentT = pick.AtStart ? 0.02f : 0.98f;
                return;
            }
            a.Direction = -a.Direction; a.SegmentT = Math.Clamp(a.SegmentT, 0.02f, 0.98f);
        }

        private static void PlaceAgentOnSegment(AutonomousTrafficAgent a, RoadLaneTrack track, WorldTerrainSampler terrain)
        {
            var p0 = track.Points[a.WaypointIndex]; var p1 = track.Points[a.WaypointIndex + 1];
            var dir = (a.Direction >= 0 ? (p1 - p0) : (p0 - p1)).Normalized();
            var pos = p0.Lerp(p1, Math.Clamp(a.SegmentT, 0f, 1f)) + new Vector2(-dir.Y, dir.X) * (a.LaneOffsetM + a.SwerveOffsetM);
            a.X = pos.X; a.Z = pos.Y; a.YawRad = MathF.Atan2(dir.X, dir.Y);
            var yc = terrain != null ? terrain.Sample(a.X, a.Z) : 0f;
            var yf = terrain != null ? terrain.Sample(a.X + dir.X * 1.5f, a.Z + dir.Y * 1.5f) : yc;
            var yr = terrain != null ? terrain.Sample(a.X - dir.X * 1.5f, a.Z - dir.Y * 1.5f) : yc;
            a.Y = yc; a.PitchRad = Math.Clamp(MathF.Atan2(yr - yf, 3.0f), -0.32f, 0.32f); a.RollRad = 0f;
        }

        private void BuildBatchedVisuals(Node3D parent, ZomberaMain host)
        {
            _root = new Node3D { Name = "AutonomousTrafficG34" }; parent.AddChild(_root);
            Mesh mesh = (host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.GetVehicleMesh("svp_sedan1", out _meshBottomY, out _meshBoundsSize);
            if (mesh == null) { mesh = new BoxMesh { Size = new Vector3(1.82f, 1.24f, 4.10f), Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.55f, Metallic = 0.25f } }; _meshBottomY = -0.62f; _meshBoundsSize = new Vector3(1.82f, 1.24f, 4.10f); }
            var worldAabb = new Aabb(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

            _carMultiMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = MaxTrafficAgents, VisibleInstanceCount = 0, Mesh = mesh };
            _carInstance = new MultiMeshInstance3D { Name = "TrafficCarsMultiMesh", Multimesh = _carMultiMesh, CustomAabb = worldAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 360f };
            _root.AddChild(_carInstance);

            var lightBox = new BoxMesh { Size = new Vector3(0.75f, 0.16f, 0.24f), Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } };
            _sirenMultiMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = MaxTrafficAgents * 5, VisibleInstanceCount = 0, Mesh = lightBox };
            _sirenInstance = new MultiMeshInstance3D { Name = "TrafficEmergencyLightbars", Multimesh = _sirenMultiMesh, CustomAabb = worldAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 240f };
            _root.AddChild(_sirenInstance);

            var wheelMat = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.085f, 0.09f).SrgbToLinear(), Roughness = 0.88f, Metallic = 0.05f };
            var wheelMesh = new CylinderMesh { TopRadius = WheelRadius, BottomRadius = WheelRadius, Height = 0.09f, RadialSegments = 12, Rings = 1, Material = wheelMat };
            _wheelMultiMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = false, InstanceCount = MaxTrafficAgents * 4, VisibleInstanceCount = 0, Mesh = wheelMesh };
            _wheelInstance = new MultiMeshInstance3D { Name = "TrafficWheels", Multimesh = _wheelMultiMesh, MaterialOverride = wheelMat, CustomAabb = worldAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 240f };
            _root.AddChild(_wheelInstance);
            _lastSyncMs = Time.GetTicksMsec();
            SyncMultiMeshes();
        }

        private void SyncMultiMeshes()
        {
            if (_carMultiMesh == null) return;
            var count = Math.Min(_agents.Count, MaxTrafficAgents); int lightIdx = 0, wheelIdx = 0;
            var nowMs = Time.GetTicksMsec(); var dt = Mathf.Clamp((nowMs - _lastSyncMs) / 1000f, 0f, 0.1f); _lastSyncMs = nowMs;
            var flashRed = ((int)(_lightClockSec * 7f) & 1) == 0;
            for (var i = 0; i < count; i++)
            {
                var a = _agents[i]; var basis = Basis.FromEuler(new Vector3(a.PitchRad, a.YawRad, a.RollRad));
                var origin = new Vector3(a.X, a.Y - _meshBottomY + 0.04f, a.Z);
                _carMultiMesh.SetInstanceTransform(i, new Transform3D(basis, origin));
                _carMultiMesh.SetInstanceColor(i, a.BodyTint.SrgbToLinear());
                _wheelAngleById.TryGetValue(a.AgentId, out var wang);
                if (a.CurrentSpeedMps > 0.05f) { wang = (wang + a.CurrentSpeedMps * dt / WheelRadius) % (MathF.PI * 2f); _wheelAngleById[a.AgentId] = wang; }
                PlaceAgentWheels(basis, origin, wang, ref wheelIdx);
                EmitAgentLights(a, basis, origin, flashRed, ref lightIdx);
            }
            _carMultiMesh.VisibleInstanceCount = count; _carInstance.Visible = count > 0;
            _wheelMultiMesh.VisibleInstanceCount = wheelIdx; _wheelInstance.Visible = wheelIdx > 0;
            _sirenMultiMesh.VisibleInstanceCount = lightIdx; _sirenInstance.Visible = lightIdx > 0;
        }

        private void EmitAgentLights(AutonomousTrafficAgent a, Basis b, Vector3 origin, bool flashRed, ref int idx)
        {
            if (a.IsEmergency && idx < _sirenMultiMesh.InstanceCount)
            { _sirenMultiMesh.SetInstanceTransform(idx, new Transform3D(b, origin + b.Y * 1.55f)); _sirenMultiMesh.SetInstanceColor(idx++, (flashRed ? new Color(0.95f, 0.14f, 0.18f) : new Color(0.18f, 0.48f, 0.98f)).SrgbToLinear()); }
            if (!_darkHeadlights || idx + 4 > _sirenMultiMesh.InstanceCount) return;
            var lens = b * Basis.FromScale(new Vector3(0.32f, 0.72f, 0.34f));
            var hw = Math.Clamp(_meshBoundsSize.X * 0.34f, 0.45f, 0.72f); var hz = Math.Clamp(_meshBoundsSize.Z * 0.48f, 1.55f, 2.05f);
            for (var sx = -1; sx <= 1; sx += 2)
            {
                _sirenMultiMesh.SetInstanceTransform(idx, new Transform3D(lens, origin + b.X * (sx * hw) + b.Y * 0.62f + b.Z * hz));
                _sirenMultiMesh.SetInstanceColor(idx++, new Color(1.0f, 0.95f, 0.78f).SrgbToLinear());
                _sirenMultiMesh.SetInstanceTransform(idx, new Transform3D(lens, origin + b.X * (sx * hw) + b.Y * 0.64f - b.Z * hz));
                _sirenMultiMesh.SetInstanceColor(idx++, new Color(0.96f, 0.15f, 0.14f).SrgbToLinear());
            }
        }

        private void PlaceAgentWheels(Basis b, Vector3 origin, float angle, ref int wheelIdx)
        {
            Vector3 right = b.X, up = b.Y, fwd = b.Z; var c = MathF.Cos(angle); var s = MathF.Sin(angle);
            var wb = new Basis(-(up * c + fwd * s), right, fwd * c - up * s);
            var hw = Math.Clamp(_meshBoundsSize.X * 0.43f, 0.58f, 1.05f); var hl = Math.Clamp(_meshBoundsSize.Z * 0.30f, 0.95f, 1.55f); var yOff = up * (_meshBottomY + WheelRadius);
            for (var sx = -1; sx <= 1; sx += 2) for (var sz = -1; sz <= 1; sz += 2)
            { if (wheelIdx >= _wheelMultiMesh.InstanceCount) return; _wheelMultiMesh.SetInstanceTransform(wheelIdx++, new Transform3D(wb, origin + yOff + right * (sx * hw) + fwd * (sz * hl))); }
        }

        private static void ProjectPointOnPolyline(Vector2[] pts, Vector2 focus, out float bestAlongM, out float bestDistSq)
        {
            bestAlongM = 0f; bestDistSq = float.MaxValue; var accum = 0f;
            for (var i = 0; i + 1 < pts.Length; i++)
            {
                var a = pts[i]; var ab = pts[i + 1] - a; var lenSq = ab.LengthSquared(); var len = MathF.Sqrt(lenSq);
                var t = lenSq > 1e-4f ? Math.Clamp((focus - a).Dot(ab) / lenSq, 0f, 1f) : 0f;
                var dSq = (a + ab * t).DistanceSquaredTo(focus);
                if (dSq < bestDistSq) { bestDistSq = dSq; bestAlongM = accum + t * len; }
                accum += len;
            }
        }

        private static void ResolveTrackDistance(Vector2[] pts, float distM, out int segIdx, out float segT)
        {
            var rem = MathF.Max(0f, distM);
            for (var i = 0; i + 1 < pts.Length; i++)
            { var len = MathF.Max(0.1f, pts[i].DistanceTo(pts[i + 1])); if (rem <= len || i == pts.Length - 2) { segIdx = i; segT = Math.Clamp(rem / len, 0.02f, 0.98f); return; } rem -= len; }
            segIdx = 0; segT = 0.5f;
        }

        private static float ComputePolylineLength(Vector2[] pts) { var t = 0f; for (var i = 1; i < pts.Length; i++) t += pts[i - 1].DistanceTo(pts[i]); return t; }
    }
}
