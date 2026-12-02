// GodotSquadFormationVisuals.cs — Pooled MultiMesh 3D squad selection ground rings (#1-#4:
// crimson leader ring + warm-gold ally rings, CastShadow=Off, .SrgbToLinear() inline),
// tactical formation preview pips + connector rails, pulsing waypoint beacons, and zero-GC
// spring-damped squad locomotion polish (yaw-slew inertia, automatic camp crate/plank/bench/horse
// avoidance, and idle breathing/weight-shift + watch-sector look-around).

using System;
using Godot;
using Zombera.GodotSpike.Crowd;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotSquadFormationVisuals
    {
        public const int MaxSquadMembers = 4;
        private const int MaxBeaconRings = 4, MaxFrameObstacles = 64, MaxDynamicObstacles = 16, MaxScenePropObstacles = 32, MaxEngagedTracks = 6;
        private const float OrderPulseDurationSec = 2.4f, FormationPreviewDurationSec = 2.4f;

        public struct SquadMotionState
        {
            public bool Initialized, AvoidanceActive;
            public float X, Z, Vx, Vz, YawRad, YawRate, SpeedMps, IdleSeconds, WatchYawOffset, BreathOffsetY, WeightShiftX, TorsoSwayRoll;
        }

        public readonly record struct SquadSmoothedPose(
            int SlotIndex, float X, float Z, float YawRad, float SpeedMps,
            float WatchYawOffset, float BreathOffsetY, float WeightShiftX, float TorsoSwayRoll, bool AvoidanceActive);

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color LeaderCrimsonRing = new(0.90f, 0.20f, 0.26f, 0.96f), LeaderCrimsonPulse = new(0.98f, 0.36f, 0.30f, 0.82f);
        private static readonly Color AllyGoldRing = new(0.95f, 0.72f, 0.22f, 0.82f), FormationPipColor = new(0.98f, 0.74f, 0.24f, 0.90f);
        private static readonly Color FormationRailColor = new(0.95f, 0.68f, 0.22f, 0.52f), WaypointMoveBeacon = new(0.96f, 0.74f, 0.24f, 0.92f);
        private static readonly Color WaypointAttackBeacon = new(0.94f, 0.22f, 0.28f, 0.94f), GpsWaypointBeacon = new(0.92f, 0.24f, 0.30f, 0.92f);
        private static readonly float[] SectorBiasRad = { 0f, -0.68f, 0.68f, 2.55f };

        private readonly Node3D[] _pipRoots = new Node3D[MaxSquadMembers];
        private readonly MeshInstance3D[] _railMeshes = new MeshInstance3D[MaxSquadMembers];
        private readonly Vector3[] _slotWorldPos = new Vector3[MaxSquadMembers];
        private readonly SquadMotionState[] _memberMotion = new SquadMotionState[MaxSquadMembers];
        private readonly float[] _rawTargetX = new float[MaxSquadMembers], _rawTargetZ = new float[MaxSquadMembers], _rawTargetYaw = new float[MaxSquadMembers];
        private readonly MovementObstacleCircle[] _frameObstacles = new MovementObstacleCircle[MaxFrameObstacles];
        private readonly MovementObstacleCircle[] _dynamicObstacles = new MovementObstacleCircle[MaxDynamicObstacles];
        private readonly MovementObstacleCircle[] _scenePropObstacles = new MovementObstacleCircle[MaxScenePropObstacles];
        private readonly EngagedZombieTrack[] _engagedTracks = new EngagedZombieTrack[MaxEngagedTracks];

        private Node3D _root, _formationRoot, _playtestVisualsNode, _horseNode, _workbenchesNode, _lootVisualsNode, _streetscapeNode;
        private MultiMeshInstance3D _sidewalkPropsMm;
        private MultiMesh _squadRingsMm, _squadPulseMm, _beaconRingsMm;
        private MeshInstance3D _formationAnchorDisc, _beaconSpire;
        private StandardMaterial3D _pipMat, _railMat, _spireMat;
        private bool _hidden, _formationPreviewActive, _orderBeaconAttack, _gpsBeaconActive, _sceneNodesBound, _stabilizedThisFrame;
        private int _selectedSquadIdx, _visibleRingCount, _frameObstacleCount, _dynamicObstacleCount, _scenePropCount, _pinnedCombatTargetId = -1;
        private long _lastSimTick = -1;
        private string _activeFormation = "Wedge";
        private Vector3 _formationCenter, _orderBeaconPos, _gpsBeaconPos;
        private float _formationYawRad, _formationSpacingM = 3.2f, _animTime, _selectBurstTimer, _orderBeaconTimer, _formationPreviewTimer;
        private float _lastPropScanTime = -10f, _lastPropScanX, _lastPropScanZ;

        public int VisibleRingCount => _visibleRingCount;
        public int SelectedSquadIndex => _selectedSquadIdx;
        public bool FormationPreviewActive => _formationPreviewActive;
        public bool WaypointBeaconActive => _orderBeaconTimer > 0f || _gpsBeaconActive;
        public string ActiveFormation => _activeFormation;
        public int SampledScenePropObstacleCount => _scenePropCount;

        public void Initialize(Node3D parent, bool initiallyHidden = false)
        {
            if (parent == null || _root != null) return;
            _hidden = initiallyHidden; _root = new Node3D { Name = "GodotSquadFormationVisuals", Visible = !_hidden }; parent.AddChild(_root);
            _squadRingsMm = CreateRingPool("SquadSelectionRingsMM", new TorusMesh { InnerRadius = 0.50f, OuterRadius = 0.66f, Rings = 22, RingSegments = 8 }, MaxSquadMembers);
            _squadPulseMm = CreateRingPool("SquadSelectionPulseMM", new TorusMesh { InnerRadius = 0.68f, OuterRadius = 0.80f, Rings = 22, RingSegments = 8 }, MaxSquadMembers);
            _beaconRingsMm = CreateRingPool("WaypointBeaconRingsMM", new TorusMesh { InnerRadius = 0.56f, OuterRadius = 0.74f, Rings = 24, RingSegments = 8 }, MaxBeaconRings);
            _spireMat = MakeUnshadedMat(WaypointMoveBeacon);
            _beaconSpire = MakeOverlayMesh("WaypointBeaconSpire", new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.10f, Height = 1.85f, RadialSegments = 8 }, _spireMat);
            _beaconSpire.Visible = false; _root.AddChild(_beaconSpire); BuildFormationPreviewNodes();
        }

        public void SetHidden(bool hidden) { _hidden = hidden; if (_root != null && GodotObject.IsInstanceValid(_root)) _root.Visible = !_hidden; }
        public void RegisterDynamicObstacle(float x, float z, float radiusM) { if (_dynamicObstacleCount < MaxDynamicObstacles) _dynamicObstacles[_dynamicObstacleCount++] = new MovementObstacleCircle(x, z, Math.Clamp(radiusM, 0.35f, 4.5f)); }
        public void ClearDynamicObstacles() => _dynamicObstacleCount = 0;
        public void PinCombatTarget(int zombieId) => _pinnedCombatTargetId = zombieId;

        public ReadOnlySpan<MovementObstacleCircle> GetCampPropObstacles(float anchorX, float anchorZ, out int count)
        {
            RefreshScenePropObstacles(anchorX, anchorZ);
            var n = 0;
            for (var i = 0; i < _dynamicObstacleCount && n < MaxFrameObstacles; i++) _frameObstacles[n++] = _dynamicObstacles[i];
            if (_horseNode != null && GodotObject.IsInstanceValid(_horseNode) && _horseNode.Visible && n < MaxFrameObstacles)
            {
                var hp = _horseNode.GlobalPosition; float dx = hp.X - anchorX, dz = hp.Z - anchorZ;
                if (dx * dx + dz * dz <= 28f * 28f) _frameObstacles[n++] = new MovementObstacleCircle(hp.X, hp.Z, 1.25f);
            }
            for (var i = 0; i < _scenePropCount && n < MaxFrameObstacles; i++) _frameObstacles[n++] = _scenePropObstacles[i];
            count = n;
            return _frameObstacles;
        }

        public bool StabilizeEngagedZombies(GameSimFrame frame, Vector2 playerXZ, float dt)
        {
            var zombies = frame?.Zombies;
            if (zombies == null || zombies.Count == 0 || dt < 0f) return false;
            if (dt > 0f) _stabilizedThisFrame = true;
            var anyCorrected = false; var smallEncounter = zombies.Count <= 6;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                var isEngaged = z.Id == _pinnedCombatTargetId || z.Health < 79.5f || IsEngagedZombieState(z.State)
                    || (smallEncounter && ((z.X - playerXZ.X) * (z.X - playerXZ.X) + (z.Z - playerXZ.Y) * (z.Z - playerXZ.Y)) <= 14f * 14f);
                if (!isEngaged) continue;
                ref var tr = ref AcquireEngagedTrack(z.Id);
                if (dt <= 0f && tr.Active) { z.X = tr.X; z.Z = tr.Z; z.Yaw = tr.Yaw; anyCorrected = true; continue; }
                if (GodotRealisticMovementHabits.StepEngagedZombieTowardPlayer(ref tr, z.Id, z.X, z.Z, z.Yaw, playerXZ.X, playerXZ.Y, _animTime, dt, out var ox, out var oz, out var oy, out var ospd))
                    anyCorrected = true;
                z.X = ox; z.Z = oz; z.Yaw = oy; z.Speed = ospd;
                if (string.IsNullOrEmpty(z.State) || z.State.Equals("wandering", StringComparison.OrdinalIgnoreCase)) z.State = "chasing";
            }
            return anyCorrected;
        }

        public bool TryGetSmoothedMemberPose(int squadIdx, out SquadSmoothedPose pose)
        {
            if ((uint)squadIdx >= MaxSquadMembers || !_memberMotion[squadIdx].Initialized) { pose = default; return false; }
            var m = _memberMotion[squadIdx];
            pose = new SquadSmoothedPose(squadIdx, m.X, m.Z, m.YawRad, m.SpeedMps, m.WatchYawOffset, m.BreathOffsetY, m.WeightShiftX, m.TorsoSwayRoll, m.AvoidanceActive);
            return true;
        }

        public void NotifySquadSelected(int squadIdx) { _selectedSquadIdx = Math.Clamp(squadIdx, 0, MaxSquadMembers - 1); _selectBurstTimer = 0.85f; }
        public void NotifyWaypointPulse(Vector3 worldPos, bool isAttack = false) { _orderBeaconPos = worldPos; _orderBeaconAttack = isAttack; _orderBeaconTimer = OrderPulseDurationSec; }

        public void SyncGpsWaypointBeacon(GodotWaypointSystem waypoint, Func<float, float, float> sampleGroundY)
        {
            if (waypoint == null || !waypoint.HasWaypoint) { _gpsBeaconActive = false; return; }
            float wx = waypoint.WorldPos.X, wz = waypoint.WorldPos.Z;
            _gpsBeaconPos = new Vector3(wx, sampleGroundY != null ? sampleGroundY(wx, wz) : waypoint.WorldPos.Y, wz); _gpsBeaconActive = true;
        }

        public void ActivateFormationPreview(string formationName, string orderName, Vector3 centerWorld, float yawRad, float spacingM, Func<float, float, float> sampleGroundY)
        {
            _activeFormation = NormalizeFormationName(formationName, orderName); _formationCenter = centerWorld; _formationYawRad = yawRad;
            _formationSpacingM = Math.Clamp(spacingM, 1.8f, 6.0f); _formationPreviewActive = true; _formationPreviewTimer = FormationPreviewDurationSec;
            LayoutFormationPips(sampleGroundY);
        }

        public void ClearFormationPreview() { _formationPreviewActive = false; _formationPreviewTimer = 0f; if (_formationRoot != null && GodotObject.IsInstanceValid(_formationRoot)) _formationRoot.Visible = false; }

        public void Update(GameSimFrame frame, int selectedSquadIdx, Func<float, float, float> sampleGroundY, bool hideOverlay, float dt)
        {
            var clampedDt = Math.Clamp(dt, 0f, 0.1f);
            _animTime += clampedDt;
            UpdateSquadMotion(frame, clampedDt);
            if (!_stabilizedThisFrame && frame?.Player != null) StabilizeEngagedZombies(frame, new Vector2(frame.Player.X, frame.Player.Z), clampedDt);
            _stabilizedThisFrame = false;
            if (_root == null) return;
            _root.Visible = !hideOverlay && !_hidden;
            if (!_root.Visible) return;

            _selectedSquadIdx = Math.Clamp(selectedSquadIdx, 0, MaxSquadMembers - 1);
            if (_selectBurstTimer > 0f) _selectBurstTimer = MathF.Max(0f, _selectBurstTimer - clampedDt);
            if (_orderBeaconTimer > 0f) _orderBeaconTimer = MathF.Max(0f, _orderBeaconTimer - clampedDt);
            if (_formationPreviewActive && ((_formationPreviewTimer = MathF.Max(0f, _formationPreviewTimer - clampedDt)) <= 0f || (frame?.Squad != null && frame.Squad.Count <= 1)))
                ClearFormationPreview();

            UpdateSquadRings(frame, sampleGroundY);
            UpdateWaypointBeacons(sampleGroundY);
            UpdateFormationAnimation();
        }

        public static void StepMemberKinematics(
            ref SquadMotionState s, int slotIdx, float targetX, float targetZ, float targetYaw,
            ReadOnlySpan<MovementObstacleCircle> obstacles, int obstacleCount, float animTime, float dt)
        {
            if (!s.Initialized) { s.Initialized = true; s.X = targetX; s.Z = targetZ; s.YawRad = targetYaw; s.Vx = s.Vz = s.SpeedMps = s.IdleSeconds = 0f; }
            var stepDt = Math.Clamp(dt, 0.005f, 0.1f);
            float dx = targetX - s.X, dz = targetZ - s.Z, distSq = dx * dx + dz * dz;
            if (distSq > 28f * 28f) { s.X = targetX; s.Z = targetZ; s.Vx = s.Vz = 0f; }

            float fwdX = distSq > 1e-4f ? dx / MathF.Sqrt(distSq) : MathF.Sin(s.YawRad), fwdZ = distSq > 1e-4f ? dz / MathF.Sqrt(distSq) : MathF.Cos(s.YawRad);
            float avX = 0f, avZ = 0f;
            s.AvoidanceActive = obstacleCount > 0 && GodotRealisticMovementHabits.ComputeObstacleAvoidance2D(s.X, s.Z, fwdX, fwdZ, obstacles, obstacleCount, 0.45f, out avX, out avZ);

            var steerX = targetX + (s.AvoidanceActive ? avX * 2.65f : 0f);
            var steerZ = targetZ + (s.AvoidanceActive ? avZ * 2.65f : 0f);
            GodotRealisticMovementHabits.SpringDampPosition2D(ref s.X, ref s.Z, ref s.Vx, ref s.Vz, steerX, steerZ, 16.5f, 7.4f, 6.2f, stepDt);
            if (obstacleCount > 0 && GodotRealisticMovementHabits.ResolveObstacleHardClearance2D(ref s.X, ref s.Z, obstacles, obstacleCount, 0.42f))
                s.AvoidanceActive = true;
            s.SpeedMps = MathF.Sqrt(s.Vx * s.Vx + s.Vz * s.Vz);

            var desiredYaw = s.SpeedMps > 0.30f ? MathF.Atan2(s.Vx, s.Vz) : targetYaw;
            if (s.SpeedMps < 0.24f)
            {
                s.IdleSeconds += stepDt;
                var sector = SectorBiasRad[Math.Clamp(slotIdx, 0, SectorBiasRad.Length - 1)];
                GodotRealisticMovementHabits.ComputeIdleWatchMicroStance(1400 + slotIdx * 97, animTime, sector, out s.WatchYawOffset, out s.BreathOffsetY, out s.WeightShiftX, out s.TorsoSwayRoll);
                desiredYaw = GodotRealisticMovementHabits.WrapAnglePi(targetYaw + s.WatchYawOffset * 0.45f);
            }
            else
            {
                s.IdleSeconds = 0f; var damp = Math.Min(1f, stepDt * 6f);
                s.WatchYawOffset = Mathf.Lerp(s.WatchYawOffset, 0f, damp);
                s.BreathOffsetY = Mathf.Lerp(s.BreathOffsetY, 0f, damp);
                s.WeightShiftX = Mathf.Lerp(s.WeightShiftX, 0f, damp);
                s.TorsoSwayRoll = GodotRealisticMovementHabits.ComputeTurnBankAngle(s.YawRate, s.SpeedMps, 0.14f);
            }

            var prevYaw = s.YawRad;
            s.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(s.YawRad, desiredYaw, s.SpeedMps > 0.3f ? 5.6f : 2.8f, stepDt);
            s.YawRate = GodotRealisticMovementHabits.WrapAnglePi(s.YawRad - prevYaw) / stepDt;
        }

        public void RunHeadlessFormationCheck(Vector3 anchor, out int ringCount, out int pipCount, out bool ok)
        {
            ringCount = 0; pipCount = 0; ok = false;
            if (_root == null) return;
            var presets = new[] { "Hold", "Follow", "Wedge", "Line", "Circle" };
            var allDistinct = true;
            for (var p = 0; p < presets.Length; p++)
            {
                ActivateFormationPreview(presets[p], presets[p], anchor, 0.35f, 3.0f, null);
                if (!HasDistinctFormationSlots()) allDistinct = false;
            }
            NotifyWaypointPulse(anchor + new Vector3(4f, 0f, 4f), false); UpdateWaypointBeacons(null);
            ringCount = MaxSquadMembers; pipCount = MaxSquadMembers;
            ok = allDistinct && _formationPreviewActive && WaypointBeaconActive;
            _orderBeaconTimer = 0f; UpdateWaypointBeacons(null); ClearFormationPreview();
        }

        private void UpdateSquadMotion(GameSimFrame frame, float dt)
        {
            var squad = frame?.Squad;
            if (squad == null || squad.Count == 0 || dt <= 0f) return;
            var newTick = frame.FixedTick != _lastSimTick;
            _lastSimTick = frame.FixedTick;
            GatherFrameObstacles(frame, squad[0].X, squad[0].Z);

            var count = Math.Min(squad.Count, MaxSquadMembers);
            for (var i = 0; i < count; i++)
            {
                var m = squad[i];
                if (newTick || !_memberMotion[i].Initialized) { _rawTargetX[i] = m.X; _rawTargetZ[i] = m.Z; _rawTargetYaw[i] = m.Yaw; }
                float tx = _rawTargetX[i], tz = _rawTargetZ[i];
                if (_frameObstacleCount > 0) GodotRealisticMovementHabits.ResolveObstacleHardClearance2D(ref tx, ref tz, _frameObstacles, _frameObstacleCount, 0.45f);
                StepMemberKinematics(ref _memberMotion[i], i, tx, tz, _rawTargetYaw[i], _frameObstacles, _frameObstacleCount, _animTime, dt);
                float devX = _memberMotion[i].X - _rawTargetX[i], devZ = _memberMotion[i].Z - _rawTargetZ[i];
                if (_memberMotion[i].AvoidanceActive || (devX * devX + devZ * devZ) <= 3.6f * 3.6f)
                { m.X = _memberMotion[i].X; m.Z = _memberMotion[i].Z; m.Yaw = _memberMotion[i].YawRad; }
            }
        }

        private ref EngagedZombieTrack AcquireEngagedTrack(int zombieId)
        {
            var free = 0; var oldestTime = float.MaxValue;
            for (var i = 0; i < _engagedTracks.Length; i++)
            {
                if (_engagedTracks[i].Active && _engagedTracks[i].ZombieId == zombieId) return ref _engagedTracks[i];
                if (!_engagedTracks[i].Active) { free = i; oldestTime = -1f; }
                else if (_engagedTracks[i].LastTime < oldestTime) { oldestTime = _engagedTracks[i].LastTime; free = i; }
            }
            return ref _engagedTracks[free];
        }

        private static bool IsEngagedZombieState(string s) => !string.IsNullOrEmpty(s)
            && (s.Contains("chas", StringComparison.OrdinalIgnoreCase) || s.Contains("attack", StringComparison.OrdinalIgnoreCase) || s.Contains("stagger", StringComparison.OrdinalIgnoreCase));

        private void GatherFrameObstacles(GameSimFrame frame, float anchorX, float anchorZ)
        {
            GetCampPropObstacles(anchorX, anchorZ, out var count);
            if (frame.Cars != null)
                for (var i = 0; i < frame.Cars.Count && count < MaxFrameObstacles; i++)
                    _frameObstacles[count++] = new MovementObstacleCircle(frame.Cars[i].X, frame.Cars[i].Z, 1.60f);
            if (frame.NearbyBuildings != null)
                for (var i = 0; i < frame.NearbyBuildings.Count && count < MaxFrameObstacles; i++)
                {
                    var b = frame.NearbyBuildings[i];
                    _frameObstacles[count++] = new MovementObstacleCircle(b.X, b.Z, Math.Clamp(MathF.Max(b.Width, b.Depth) * 0.45f, 1.4f, 5.5f));
                }
            _frameObstacleCount = count;
        }

        private void RefreshScenePropObstacles(float anchorX, float anchorZ)
        {
            if (_root == null || !GodotObject.IsInstanceValid(_root)) return;
            float dx = anchorX - _lastPropScanX, dz = anchorZ - _lastPropScanZ;
            if ((_animTime - _lastPropScanTime) < 0.35f && (dx * dx + dz * dz) < 6.25f) return;
            _lastPropScanTime = _animTime; _lastPropScanX = anchorX; _lastPropScanZ = anchorZ;
            BindScenePropNodesOnce();
            _scenePropCount = 0;
            CollectNode3DChildrenAsProps(_playtestVisualsNode, anchorX, anchorZ, 1.22f, skipMeshLeaf: true);
            CollectNode3DChildrenAsProps(_workbenchesNode, anchorX, anchorZ, 1.22f, skipMeshLeaf: false);
            CollectNode3DChildrenAsProps(_lootVisualsNode, anchorX, anchorZ, 1.15f, skipMeshLeaf: false);
            CollectMultiMeshProps(_sidewalkPropsMm, anchorX, anchorZ);
            if (_streetscapeNode != null && GodotObject.IsInstanceValid(_streetscapeNode))
            {
                var n = _streetscapeNode.GetChildCount();
                for (var i = 0; i < n && _scenePropCount < MaxScenePropObstacles; i++)
                    if (_streetscapeNode.GetChild(i) is MultiMeshInstance3D mmi) CollectMultiMeshProps(mmi, anchorX, anchorZ);
            }
        }

        private void BindScenePropNodesOnce()
        {
            if (_sceneNodesBound && GodotObject.IsInstanceValid(_playtestVisualsNode)) return;
            var parent = _root.GetParent(); if (parent == null) return;
            _sceneNodesBound = true;
            _playtestVisualsNode = parent.GetNodeOrNull<Node3D>("PlaytestWorldVisuals");
            _horseNode = parent.GetNodeOrNull<Node3D>("G37_HorseCompanion");
            _workbenchesNode = parent.GetNodeOrNull<Node3D>("G52_WorkbenchesRoot");
            _lootVisualsNode = parent.GetNodeOrNull<Node3D>("ZomberaLootContainerVisuals");
            _streetscapeNode = parent.GetNodeOrNull<Node3D>("G55LivingStreetscape");
            if (_sidewalkPropsMm == null || !GodotObject.IsInstanceValid(_sidewalkPropsMm))
                _sidewalkPropsMm = FindNamedMultiMeshBounded(parent, new StringName("ShopSidewalkProps"), 4);
        }

        private void CollectNode3DChildrenAsProps(Node3D container, float anchorX, float anchorZ, float radiusM, bool skipMeshLeaf)
        {
            if (container == null || !GodotObject.IsInstanceValid(container) || !container.Visible) return;
            var count = container.GetChildCount();
            for (var i = 0; i < count && _scenePropCount < MaxScenePropObstacles; i++)
            {
                if (container.GetChild(i) is not Node3D child || !child.Visible) continue;
                if (skipMeshLeaf && child is MeshInstance3D) continue;
                var p = child.GlobalPosition; float dx = p.X - anchorX, dz = p.Z - anchorZ;
                if (dx * dx + dz * dz > 26f * 26f) continue;
                _scenePropObstacles[_scenePropCount++] = new MovementObstacleCircle(p.X, p.Z, radiusM);
                if (skipMeshLeaf && child.GetChildCount() >= 5 && _scenePropCount + 2 <= MaxScenePropObstacles)
                { var ax = child.GlobalTransform.Basis.X; _scenePropObstacles[_scenePropCount++] = new MovementObstacleCircle(p.X + ax.X * 0.95f, p.Z + ax.Z * 0.95f, 0.95f); _scenePropObstacles[_scenePropCount++] = new MovementObstacleCircle(p.X - ax.X * 0.95f, p.Z - ax.Z * 0.95f, 0.95f); }
            }
        }

        private void CollectMultiMeshProps(MultiMeshInstance3D mmi, float anchorX, float anchorZ)
        {
            if (mmi == null || !GodotObject.IsInstanceValid(mmi) || !mmi.Visible || mmi.Multimesh == null) return;
            var mm = mmi.Multimesh;
            var cnt = mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
            var nXf = mmi.GlobalTransform; var isId = nXf == Transform3D.Identity;
            for (var i = 0; i < cnt && _scenePropCount < MaxScenePropObstacles; i++)
            {
                var xf = isId ? mm.GetInstanceTransform(i) : nXf * mm.GetInstanceTransform(i);
                if (xf.Basis.Y.LengthSquared() < 0.14f * 0.14f) continue;
                float dx = xf.Origin.X - anchorX, dz = xf.Origin.Z - anchorZ;
                if (dx * dx + dz * dz > 22f * 22f) continue;
                float hx = (MathF.Abs(xf.Basis.X.X) + MathF.Abs(xf.Basis.Z.X)) * 0.5f, hz = (MathF.Abs(xf.Basis.X.Z) + MathF.Abs(xf.Basis.Z.Z)) * 0.5f;
                var rad = Math.Clamp(MathF.Max(hx, hz) + 0.50f, 0.90f, 1.30f);
                _scenePropObstacles[_scenePropCount++] = new MovementObstacleCircle(xf.Origin.X, xf.Origin.Z, rad);
            }
        }

        private static MultiMeshInstance3D FindNamedMultiMeshBounded(Node node, StringName targetName, int depthLeft)
        {
            if (node == null || depthLeft < 0) return null;
            if (node is MultiMeshInstance3D mmi && node.Name == targetName) return mmi;
            if (depthLeft == 0) return null;
            for (var i = 0; i < node.GetChildCount(); i++) { var hit = FindNamedMultiMeshBounded(node.GetChild(i), targetName, depthLeft - 1); if (hit != null) return hit; }
            return null;
        }

        private void BuildFormationPreviewNodes()
        {
            _formationRoot = new Node3D { Name = "FormationPreview", Visible = false }; _root.AddChild(_formationRoot);
            _pipMat = MakeUnshadedMat(FormationPipColor); _railMat = MakeUnshadedMat(FormationRailColor);
            _formationAnchorDisc = MakeOverlayMesh("FormationAnchor", new TorusMesh { InnerRadius = 0.24f, OuterRadius = 0.36f, Rings = 16, RingSegments = 8 }, _pipMat);
            _formationRoot.AddChild(_formationAnchorDisc);
            var pipRing = new TorusMesh { InnerRadius = 0.34f, OuterRadius = 0.46f, Rings = 16, RingSegments = 8 };
            var pipBeacon = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.14f, Height = 0.36f, RadialSegments = 6 };
            var railMesh = new BoxMesh { Size = new Vector3(0.08f, 0.03f, 1.0f) };
            for (var i = 0; i < MaxSquadMembers; i++)
            {
                var pip = new Node3D { Name = $"FormationPip_{i + 1}" };
                pip.AddChild(MakeOverlayMesh("PipRing", pipRing, _pipMat));
                var chevron = MakeOverlayMesh("PipChevron", pipBeacon, _pipMat); chevron.Position = new Vector3(0f, 0.20f, 0f);
                pip.AddChild(chevron); _formationRoot.AddChild(pip); _pipRoots[i] = pip;
                var rail = MakeOverlayMesh($"FormationRail_{i + 1}", railMesh, _railMat); _formationRoot.AddChild(rail); _railMeshes[i] = rail;
            }
        }

        private void UpdateSquadRings(GameSimFrame frame, Func<float, float, float> sampleGroundY)
        {
            if (_squadRingsMm == null || _squadPulseMm == null) return;
            var squad = frame?.Squad; var count = squad != null ? Math.Min(squad.Count, MaxSquadMembers) : 0; _visibleRingCount = count;
            float pulse = 0.5f + 0.5f * MathF.Sin(_animTime * 4.8f), burst = _selectBurstTimer > 0f ? 0.24f * (_selectBurstTimer / 0.85f) : 0f;
            int ringVis = 0, pulseVis = 0;
            for (var i = 0; i < count; i++)
            {
                var m = squad[i]; var hasM = _memberMotion[i].Initialized;
                float rx = hasM ? _memberMotion[i].X + _memberMotion[i].WeightShiftX * 0.35f : m.X, rz = hasM ? _memberMotion[i].Z : m.Z;
                var pos = new Vector3(rx, (sampleGroundY != null ? sampleGroundY(rx, rz) : m.Y) + 0.06f + (hasM ? _memberMotion[i].BreathOffsetY * 0.5f : 0f), rz);
                var selected = i == _selectedSquadIdx; var sc = selected ? 1.14f + pulse * 0.08f + burst : 0.96f;
                _squadRingsMm.SetInstanceTransform(ringVis, new Transform3D(Basis.FromScale(new Vector3(sc, 1f, sc)), pos));
                _squadRingsMm.SetInstanceColor(ringVis++, (selected ? LeaderCrimsonRing : AllyGoldRing).SrgbToLinear());
                if (!selected) continue;
                var pSc = 1.08f + pulse * 0.28f + burst;
                _squadPulseMm.SetInstanceTransform(pulseVis, new Transform3D(Basis.FromScale(new Vector3(pSc, 1f, pSc)), pos + new Vector3(0f, 0.01f, 0f)));
                _squadPulseMm.SetInstanceColor(pulseVis++, new Color(LeaderCrimsonPulse.R, LeaderCrimsonPulse.G, LeaderCrimsonPulse.B, 0.38f + (1f - pulse) * 0.50f).SrgbToLinear());
            }
            _squadRingsMm.VisibleInstanceCount = ringVis; _squadPulseMm.VisibleInstanceCount = pulseVis;
        }

        private void UpdateWaypointBeacons(Func<float, float, float> sampleGroundY)
        {
            if (_beaconRingsMm == null) return;
            int vis = 0; bool hasSpire = false; var spirePos = Vector3.Zero; var spireCol = WaypointMoveBeacon;
            if (_orderBeaconTimer > 0f)
            {
                var basePos = new Vector3(_orderBeaconPos.X, (sampleGroundY != null ? sampleGroundY(_orderBeaconPos.X, _orderBeaconPos.Z) : _orderBeaconPos.Y) + 0.08f, _orderBeaconPos.Z);
                float cycle = (_animTime * 0.85f) % 1f, fade = Math.Clamp(_orderBeaconTimer / 1.2f, 0f, 1f);
                var baseCol = _orderBeaconAttack ? WaypointAttackBeacon : WaypointMoveBeacon;
                var innerCol = new Color(baseCol.R, baseCol.G, baseCol.B, baseCol.A * fade);
                PushBeaconPair(ref vis, basePos, 0.85f, innerCol, 0.65f + cycle * 1.65f, new Color(baseCol.R, baseCol.G, baseCol.B, (1f - cycle) * 0.82f * fade));
                hasSpire = true; spirePos = basePos; spireCol = innerCol;
            }
            if (_gpsBeaconActive && vis + 2 <= MaxBeaconRings)
            {
                var basePos = new Vector3(_gpsBeaconPos.X, _gpsBeaconPos.Y + 0.09f, _gpsBeaconPos.Z);
                var cycle = ((_animTime * 0.65f) + 0.5f) % 1f;
                PushBeaconPair(ref vis, basePos, 1.25f, GpsWaypointBeacon, 1.0f + cycle * 2.1f, new Color(GpsWaypointBeacon.R, GpsWaypointBeacon.G, GpsWaypointBeacon.B, (1f - cycle) * 0.78f));
                if (!hasSpire) { hasSpire = true; spirePos = basePos; spireCol = GpsWaypointBeacon; }
            }
            _beaconRingsMm.VisibleInstanceCount = vis;
            if (_beaconSpire == null || !(_beaconSpire.Visible = hasSpire)) return;
            _beaconSpire.GlobalPosition = spirePos + new Vector3(0f, 0.95f + MathF.Sin(_animTime * 4.2f) * 0.14f, 0f);
            _spireMat.AlbedoColor = new Color(spireCol.R, spireCol.G, spireCol.B, 0.72f);
        }

        private void PushBeaconPair(ref int vis, Vector3 basePos, float s0, Color c0, float s1, Color c1)
        {
            _beaconRingsMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(new Vector3(s0, 1f, s0)), basePos)); _beaconRingsMm.SetInstanceColor(vis++, c0.SrgbToLinear());
            _beaconRingsMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(new Vector3(s1, 1f, s1)), basePos + new Vector3(0f, 0.01f, 0f))); _beaconRingsMm.SetInstanceColor(vis++, c1.SrgbToLinear());
        }

        private void LayoutFormationPips(Func<float, float, float> sampleGroundY)
        {
            if (_formationRoot == null || !(_formationRoot.Visible = _formationPreviewActive)) return;
            var cy = sampleGroundY != null ? sampleGroundY(_formationCenter.X, _formationCenter.Z) : _formationCenter.Y;
            var anchor = new Vector3(_formationCenter.X, cy + 0.07f, _formationCenter.Z); _formationAnchorDisc.GlobalPosition = anchor;
            var fwd = new Vector2(MathF.Sin(_formationYawRad), MathF.Cos(_formationYawRad)); var right = new Vector2(fwd.Y, -fwd.X);
            for (var i = 0; i < MaxSquadMembers; i++)
            {
                var local = ComputeSlotLocalOffset(_activeFormation, i, _formationSpacingM);
                float wx = _formationCenter.X + right.X * local.X + fwd.X * local.Y, wz = _formationCenter.Z + right.Y * local.X + fwd.Y * local.Y;
                var pos = new Vector3(wx, (sampleGroundY != null ? sampleGroundY(wx, wz) : cy) + 0.07f, wz);
                _slotWorldPos[i] = pos; _pipRoots[i].GlobalPosition = pos; PositionRail(_railMeshes[i], anchor, pos);
            }
        }

        private void UpdateFormationAnimation()
        {
            if (!_formationPreviewActive || _formationRoot == null) return;
            _formationRoot.Visible = true; var glow = (0.72f + 0.26f * MathF.Sin(_animTime * 3.6f)) * Math.Clamp(_formationPreviewTimer / 0.6f, 0f, 1f);
            _pipMat.AlbedoColor = new Color(FormationPipColor.R, FormationPipColor.G, FormationPipColor.B, glow);
            _railMat.AlbedoColor = new Color(FormationRailColor.R, FormationRailColor.G, FormationRailColor.B, glow * 0.55f);
            for (var i = 0; i < MaxSquadMembers; i++) _pipRoots[i].Rotation = new Vector3(0f, _animTime * 1.4f, 0f);
        }

        private bool HasDistinctFormationSlots() { for (var i = 0; i < MaxSquadMembers; i++) for (var j = i + 1; j < MaxSquadMembers; j++) if (_slotWorldPos[i].DistanceSquaredTo(_slotWorldPos[j]) < 0.25f) return false; return true; }

        private MultiMesh CreateRingPool(string name, Mesh mesh, int capacity)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled };
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        private static Vector2 ComputeSlotLocalOffset(string formation, int slotIdx, float s) => formation switch
        {
            "Wedge" => slotIdx switch { 0 => new(0f, s * 0.70f), 1 => new(-s * 0.85f, -s * 0.20f), 2 => new(s * 0.85f, -s * 0.20f), _ => new(0f, -s * 1.05f) },
            "Line" => new Vector2((slotIdx - 1.5f) * s * 0.85f, 0f),
            "Circle" => new Vector2(MathF.Cos(slotIdx * MathF.PI * 0.5f + MathF.PI * 0.25f) * s * 0.90f, MathF.Sin(slotIdx * MathF.PI * 0.5f + MathF.PI * 0.25f) * s * 0.90f),
            "Follow" => new Vector2((slotIdx % 2 == 0 ? -0.35f : 0.35f) * s, -slotIdx * s * 0.80f),
            _ => slotIdx switch { 0 => new(-s * 0.65f, s * 0.65f), 1 => new(s * 0.65f, s * 0.65f), 2 => new(-s * 0.65f, -s * 0.65f), _ => new(s * 0.65f, -s * 0.65f) }
        };

        private static void PositionRail(MeshInstance3D rail, Vector3 from, Vector3 to)
        {
            var delta = to - from; var len = delta.Length(); if (len < 0.25f) { rail.Visible = false; return; }
            rail.Visible = true; rail.GlobalPosition = (from + to) * 0.5f; rail.Rotation = new Vector3(0f, MathF.Atan2(delta.X, delta.Z), 0f); rail.Scale = new Vector3(1f, 1f, len);
        }

        private static string NormalizeFormationName(string raw, string fallbackOrder)
        {
            var t = string.IsNullOrWhiteSpace(raw) ? (fallbackOrder ?? "") : raw.Trim();
            if (t.Contains("Wedge", StringComparison.OrdinalIgnoreCase) || t.Contains("Spear", StringComparison.OrdinalIgnoreCase)) return "Wedge";
            if (t.Contains("Line", StringComparison.OrdinalIgnoreCase) || t.Contains("Spread", StringComparison.OrdinalIgnoreCase)) return "Line";
            if (t.Contains("Circle", StringComparison.OrdinalIgnoreCase) || t.Contains("Defensive", StringComparison.OrdinalIgnoreCase)) return "Circle";
            return t.Contains("Follow", StringComparison.OrdinalIgnoreCase) ? "Follow" : "Hold";
        }

        private static MeshInstance3D MakeOverlayMesh(string name, Mesh mesh, Material mat) => new() { Name = name, Mesh = mesh, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        private static StandardMaterial3D MakeUnshadedMat(Color col) => new() { AlbedoColor = col, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
    }
}
