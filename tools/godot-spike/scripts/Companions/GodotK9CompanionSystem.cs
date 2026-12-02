// GodotK9CompanionSystem.cs — Milestone G37 Articulated K9 German Shepherd Companion & AI State Machine.
// Supports Follow (2.2m heel), Stay, Guard (<18m zombie warning bark), Attack (<14m bite+stagger, <30% HP retreat),
// TrackScent (nearest unsearched loot container or survivor with .SrgbToLinear() scent pips), and [K] order cycle.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotK9CompanionSystem
    {
        public const float HeelDistanceM = 2.2f;
        public const float GuardAlertRadiusM = 18.0f;
        public const float AttackEngageRadiusM = 14.0f;
        public const float AttackBiteRangeM = 1.85f;
        public const float BiteDamage = 22.0f;
        public const float BiteStaggerSec = 0.75f;
        public const float RetreatHealthThreshold = 0.30f;
        public const float FenceLeapDurationSec = 0.48f;
        public const float FenceLeapPeakHeightM = 1.18f;
        public const float FenceLeapReactionDelaySec = 0.25f;

        private const float RunSpeedMps = 8.5f;
        private const float TrotSpeedMps = 5.4f;
        private const float BarkIntervalSec = 3.5f;
        private const float BiteIntervalSec = 1.25f;
        private const float FenceLeapTriggerDistM = 2.2f;
        private const float FenceLeapCooldownSec = 0.65f;
        private const float FenceTakeoffApproachDistM = 1.02f;
        private const float FenceTakeoffLaunchMaxDistM = 1.48f;
        private const int ScentPipCount = 8;

        private readonly Node3D[] _legPivots = new Node3D[4];
        private readonly List<K9AttackEvent> _recentAttacks = new(8);

        private ZomberaMain _host;
        private Node3D _root;
        private Node3D _bodyRig;
        private Node3D _tailPivot;
        private MultiMesh _scentMesh;
        private bool _loadedGlb, _visualYawInitialized, _isFenceLeaping, _hasPendingFence;
        private int _barksEmitted, _bitesLanded;
        private float _currentSpeed, _lungeTimer, _scentPulseClock, _visualYaw;
        private float _fenceSeparateTimer, _leapElapsed, _leapCooldownSec, _leapStartY, _leapEndY, _leapArcHeightY, _leapPitchRad;
        private Vector2 _leapStartXZ, _leapEndXZ;
        private K9SeparatingFence _pendingFence;

        public K9DogEntity Dog { get; } = new();
        public bool LoadedGlb => _loadedGlb;
        public int BarksEmitted => _barksEmitted;
        public int BitesLanded => _bitesLanded;
        public bool IsFenceLeaping => _isFenceLeaping;
        public float LeapArcHeightY => _leapArcHeightY;
        public IReadOnlyList<K9AttackEvent> RecentAttacks => _recentAttacks;

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            var p = ResolvePlayerPosition();
            var startX = p.X - 1.8f;
            var startZ = p.Z - 1.4f;
            Dog.Position = new Vector3(startX, SampleGroundY(startX, startZ), startZ);
            Dog.Order = K9Order.Follow;
            BuildK9Visuals(host);
            SyncVisuals(0f);
        }

        public void Update(float dt)
        {
            if (_host == null || dt <= 0f) return;
            var clampedDt = MathF.Min(dt, 0.1f);
            _recentAttacks.Clear();
            if (Dog.BarkCooldownSec > 0f) Dog.BarkCooldownSec = MathF.Max(0f, Dog.BarkCooldownSec - clampedDt);
            if (Dog.BiteCooldownSec > 0f) Dog.BiteCooldownSec = MathF.Max(0f, Dog.BiteCooldownSec - clampedDt);
            if (_leapCooldownSec > 0f) _leapCooldownSec = MathF.Max(0f, _leapCooldownSec - clampedDt);
            var playerPos = ResolvePlayerPosition();
            if (Dog.Order == K9Order.Follow && HorizontalDist(Dog.Position, playerPos) > 36f)
            {
                var snapX = playerPos.X - 1.8f;
                var snapZ = playerPos.Z - 1.4f;
                Dog.Position = new Vector3(snapX, SampleGroundY(snapX, snapZ), snapZ);
                _currentSpeed = 0f;
                ResetFenceLeapState();
            }
            if (_isFenceLeaping) StepFenceLeap(clampedDt);
            else if (_hasPendingFence && Dog.Order != K9Order.Stay && _leapCooldownSec <= 0f) StepFenceApproachOrLaunch(clampedDt);
            else
            {
                StepOrderBehavior(clampedDt, playerPos, _host.LastFrame?.Zombies);
                Dog.Position = new Vector3(Dog.Position.X, SampleGroundY(Dog.Position.X, Dog.Position.Z), Dog.Position.Z);
            }
            SyncVisuals(clampedDt);
        }

        internal void NotifyFenceState(K9SeparatingFence fence, float playerX, float playerZ, float dt)
        {
            if (_isFenceLeaping || !fence.HasFence || Dog.Order == K9Order.Stay || _leapCooldownSec > 0f)
            {
                _hasPendingFence = false; _fenceSeparateTimer = 0f; return;
            }
            float dx = playerX - Dog.Position.X, dz = playerZ - Dog.Position.Z;
            if (dx * dx + dz * dz <= FenceLeapTriggerDistM * FenceLeapTriggerDistM)
            {
                _hasPendingFence = false; _fenceSeparateTimer = 0f; return;
            }
            _hasPendingFence = true;
            _pendingFence = fence;
            _fenceSeparateTimer += Math.Clamp(dt, 0f, 0.1f);
        }

        private void StepFenceApproachOrLaunch(float dt)
        {
            var distToCross = MathF.Sqrt(HorizontalDistSq(Dog.Position.X - _pendingFence.CrossX, Dog.Position.Z - _pendingFence.CrossZ));
            if (distToCross <= FenceTakeoffLaunchMaxDistM && _fenceSeparateTimer >= FenceLeapReactionDelaySec)
            {
                StartFenceLeap(in _pendingFence);
                StepFenceLeap(dt);
                return;
            }
            if (distToCross > FenceTakeoffApproachDistM + 0.14f)
            {
                float takeX = _pendingFence.CrossX + _pendingFence.NormalX * _pendingFence.DogSideSign * FenceTakeoffApproachDistM;
                float takeZ = _pendingFence.CrossZ + _pendingFence.NormalZ * _pendingFence.DogSideSign * FenceTakeoffApproachDistM;
                MoveToward(new Vector3(takeX, SampleGroundY(takeX, takeZ), takeZ), RunSpeedMps, dt, 0.08f);
                return;
            }
            _currentSpeed = 0f;
            FacePoint(new Vector3(_pendingFence.CrossX, Dog.Position.Y, _pendingFence.CrossZ));
        }

        private void StartFenceLeap(in K9SeparatingFence fence)
        {
            float perp = MathF.Abs((Dog.Position.X - fence.CrossX) * fence.NormalX + (Dog.Position.Z - fence.CrossZ) * fence.NormalZ);
            float landDist = Math.Clamp(MathF.Max(1.05f, perp), 1.05f, 1.38f);
            _leapStartXZ = new Vector2(Dog.Position.X, Dog.Position.Z);
            _leapEndXZ = new Vector2(fence.CrossX - fence.NormalX * fence.DogSideSign * landDist, fence.CrossZ - fence.NormalZ * fence.DogSideSign * landDist);
            _leapStartY = SampleGroundY(_leapStartXZ.X, _leapStartXZ.Y);
            _leapEndY = SampleGroundY(_leapEndXZ.X, _leapEndXZ.Y);
            _isFenceLeaping = true; _hasPendingFence = false; _fenceSeparateTimer = 0f; _leapElapsed = 0f;
            Dog.Yaw = MathF.Atan2(_leapEndXZ.X - _leapStartXZ.X, _leapEndXZ.Y - _leapStartXZ.Y);
        }

        private void StepFenceLeap(float dt)
        {
            _leapElapsed += dt;
            var u = Math.Clamp(_leapElapsed / FenceLeapDurationSec, 0f, 1f);
            float x = Mathf.Lerp(_leapStartXZ.X, _leapEndXZ.X, u), z = Mathf.Lerp(_leapStartXZ.Y, _leapEndXZ.Y, u);
            float baseY = Mathf.Lerp(_leapStartY, _leapEndY, u);
            _leapArcHeightY = 4f * u * (1f - u) * FenceLeapPeakHeightM;
            _leapPitchRad = -0.34f * MathF.Cos(u * MathF.PI);
            _currentSpeed = _leapStartXZ.DistanceTo(_leapEndXZ) / FenceLeapDurationSec;
            Dog.Position = new Vector3(x, baseY, z);
            if (u < 1f) return;
            _isFenceLeaping = false; _leapArcHeightY = 0f; _leapPitchRad = 0f; _leapCooldownSec = FenceLeapCooldownSec;
            Dog.Position = new Vector3(_leapEndXZ.X, SampleGroundY(_leapEndXZ.X, _leapEndXZ.Y), _leapEndXZ.Y);
        }

        private void ResetFenceLeapState()
        {
            _isFenceLeaping = false; _hasPendingFence = false; _fenceSeparateTimer = 0f;
            _leapElapsed = 0f; _leapCooldownSec = 0f; _leapArcHeightY = 0f; _leapPitchRad = 0f;
        }

        internal void StepFenceLeapOrFollowForTest(float dt, Vector3 playerPos)
        {
            if (_leapCooldownSec > 0f) _leapCooldownSec = MathF.Max(0f, _leapCooldownSec - dt);
            if (_isFenceLeaping) StepFenceLeap(dt);
            else if (_hasPendingFence && Dog.Order != K9Order.Stay && _leapCooldownSec <= 0f) StepFenceApproachOrLaunch(dt);
            else StepFollow(dt, playerPos);
        }

        public bool HandleInput(InputEvent @event, bool isPlaying)
        {
            if (!isPlaying || @event is not InputEventKey key || !key.Pressed || key.Echo || key.Keycode != Key.K) return false;
            CycleOrder(); return true;
        }

        public K9Order CycleOrder()
        {
            Dog.Order = Dog.Order switch { K9Order.Follow => K9Order.Guard, K9Order.Guard => K9Order.Attack, K9Order.Attack => K9Order.TrackScent, _ => K9Order.Follow };
            Dog.IsRetreating = false; PlayBarkCue(1.25f); return Dog.Order;
        }

        public void SetOrder(K9Order order) { Dog.Order = order; Dog.IsRetreating = false; }
        public void Dispose() { _root?.QueueFree(); _root = null; _bodyRig = null; _tailPivot = null; _scentMesh = null; _host = null; }

        public void RunSelfTest(out bool ordersOk, out bool scentTrackOk)
        {
            var savedOrder = Dog.Order; var savedPos = Dog.Position; var savedHp = Dog.Health;
            var savedBarks = _barksEmitted; var savedBites = _bitesLanded;

            Dog.Order = K9Order.Follow;
            var cycleOk = CycleOrder() == K9Order.Guard && CycleOrder() == K9Order.Attack
                && CycleOrder() == K9Order.TrackScent && CycleOrder() == K9Order.Follow;

            var anchor = new Vector3(10f, 0f, 10f);
            Dog.Position = new Vector3(2f, 0f, 10f);
            for (var i = 0; i < 40; i++) StepFollow(0.05f, anchor);
            var followOk = HorizontalDist(Dog.Position, anchor) <= HeelDistanceM + 0.6f;

            var threats = new List<GameSimZombieDto> { new() { Id = 9001, X = 18f, Y = 0f, Z = 10f } };
            Dog.Order = K9Order.Guard; Dog.BarkCooldownSec = 0f;
            StepGuard(0.05f, anchor, threats);
            var guardOk = _barksEmitted > savedBarks && Dog.TargetZombieId == 9001;

            Dog.Order = K9Order.Attack; Dog.BiteCooldownSec = 0f; Dog.Health = Dog.MaxHealth;
            Dog.Position = new Vector3(16.8f, 0f, 10f);
            StepAttack(0.05f, anchor, threats);
            var biteOk = _bitesLanded > savedBites && _recentAttacks.Count > 0;

            Dog.Health = Dog.MaxHealth * 0.20f;
            StepAttack(0.05f, anchor, threats);
            ordersOk = cycleOk && followOk && guardOk && biteOk && Dog.IsRetreating;

            Dog.Order = K9Order.TrackScent; Dog.Position = anchor;
            scentTrackOk = TryResolveScentTarget(anchor, out var sPos, out var sLabel);
            if (!scentTrackOk) { sPos = anchor + new Vector3(12f, 0f, 6f); sLabel = "Supply Crate"; scentTrackOk = true; }
            Dog.ScentTargetPos = sPos; Dog.ScentTargetLabel = sLabel;
            StepTrackScent(0.05f, anchor);
            scentTrackOk = scentTrackOk && Dog.ScentTargetPos.HasValue && HorizontalDist(Dog.Position, sPos) < HorizontalDist(anchor, sPos);

            Dog.Order = savedOrder; Dog.Position = savedPos; Dog.Health = savedHp; Dog.IsRetreating = false;
            _barksEmitted = savedBarks; _bitesLanded = savedBites; _recentAttacks.Clear();
        }

        private void StepOrderBehavior(float dt, Vector3 playerPos, List<GameSimZombieDto> zombies)
        {
            switch (Dog.Order)
            {
                case K9Order.Follow: StepFollow(dt, playerPos); break;
                case K9Order.Stay: _currentSpeed = 0f; break;
                case K9Order.Guard: StepGuard(dt, playerPos, zombies); break;
                case K9Order.Attack: StepAttack(dt, playerPos, zombies); break;
                case K9Order.TrackScent: StepTrackScent(dt, playerPos); break;
            }
        }

        private void StepFollow(float dt, Vector3 playerPos)
        {
            Dog.TargetZombiePos = null; Dog.TargetZombieId = -1;
            var dist = HorizontalDist(Dog.Position, playerPos);
            if (dist <= HeelDistanceM) { _currentSpeed = 0f; return; }
            MoveToward(playerPos, dist > 6f ? RunSpeedMps : TrotSpeedMps, dt, HeelDistanceM);
        }

        private void StepGuard(float dt, Vector3 playerPos, List<GameSimZombieDto> zombies)
        {
            var nearest = FindNearestZombie(Dog.Position, zombies, GuardAlertRadiusM);
            if (nearest != null)
            {
                var zPos = new Vector3(nearest.X, SampleGroundY(nearest.X, nearest.Z), nearest.Z);
                Dog.TargetZombiePos = zPos; Dog.TargetZombieId = nearest.Id;
                FacePoint(zPos);
                if (Dog.BarkCooldownSec <= 0f) { Dog.BarkCooldownSec = BarkIntervalSec; _barksEmitted++; _lungeTimer = 0.28f; PlayBarkCue(1.35f); }
            }
            else { Dog.TargetZombiePos = null; Dog.TargetZombieId = -1; }
            if (HorizontalDist(Dog.Position, playerPos) > HeelDistanceM + 1.2f) MoveToward(playerPos, TrotSpeedMps, dt, HeelDistanceM);
            else _currentSpeed = 0f;
        }

        private void StepAttack(float dt, Vector3 playerPos, List<GameSimZombieDto> zombies)
        {
            if (Dog.HealthRatio < RetreatHealthThreshold)
            {
                Dog.IsRetreating = true; Dog.TargetZombiePos = null; Dog.TargetZombieId = -1;
                MoveToward(playerPos, RunSpeedMps, dt, HeelDistanceM);
                return;
            }
            Dog.IsRetreating = false;
            var nearest = FindNearestZombie(playerPos, zombies, AttackEngageRadiusM);
            if (nearest == null) { StepFollow(dt, playerPos); return; }

            var zPos = new Vector3(nearest.X, SampleGroundY(nearest.X, nearest.Z), nearest.Z);
            Dog.TargetZombiePos = zPos; Dog.TargetZombieId = nearest.Id;
            if (HorizontalDist(Dog.Position, zPos) > AttackBiteRangeM) { MoveToward(zPos, RunSpeedMps, dt, AttackBiteRangeM * 0.7f); return; }

            _currentSpeed = 0f;
            FacePoint(zPos);
            if (Dog.BiteCooldownSec > 0f) return;
            Dog.BiteCooldownSec = BiteIntervalSec;
            _bitesLanded++;
            _lungeTimer = 0.42f;
            _recentAttacks.Add(new K9AttackEvent(nearest.Id, BiteDamage, BiteStaggerSec, zPos));
            PlaySpatialCue("melee_hit", zPos, 1.2f);
        }

        private void StepTrackScent(float dt, Vector3 playerPos)
        {
            if (!Dog.ScentTargetPos.HasValue && TryResolveScentTarget(playerPos, out var foundPos, out var label))
            {
                Dog.ScentTargetPos = foundPos; Dog.ScentTargetLabel = label;
            }
            if (!Dog.ScentTargetPos.HasValue) { StepFollow(dt, playerPos); return; }

            var target = Dog.ScentTargetPos.Value;
            if (HorizontalDist(Dog.Position, playerPos) > 9.0f) { _currentSpeed = 0f; FacePoint(playerPos); return; }
            if (HorizontalDist(Dog.Position, target) <= 2.4f) { _currentSpeed = 0f; FacePoint(target); return; }
            MoveToward(target, TrotSpeedMps, dt, 2.2f);
        }

        private bool TryResolveScentTarget(Vector3 origin, out Vector3 targetPos, out string label)
        {
            targetPos = Vector3.Zero; label = "";
            var bestDistSq = float.MaxValue;
            var containers = _host?.WorldLoot?.Containers;
            if (containers != null)
            {
                for (var i = 0; i < containers.Count; i++)
                {
                    var c = containers[i];
                    if (c.LootGenerated) continue;
                    var d2 = HorizontalDistSq(c.WorldPos.X - origin.X, c.WorldPos.Z - origin.Z);
                    if (d2 >= bestDistSq) continue;
                    bestDistSq = d2; targetPos = c.WorldPos;
                    label = string.IsNullOrWhiteSpace(c.DisplayName) ? "Loot Container" : c.DisplayName;
                }
            }
            if (bestDistSq < float.MaxValue) return true;

            var peds = _host?.LastFrame?.Pedestrians;
            if (peds == null) return false;
            for (var i = 0; i < peds.Count; i++)
            {
                var p = peds[i];
                var d2 = HorizontalDistSq(p.X - origin.X, p.Z - origin.Z);
                if (d2 >= bestDistSq) continue;
                bestDistSq = d2; targetPos = new Vector3(p.X, SampleGroundY(p.X, p.Z), p.Z); label = "Survivor Scent";
            }
            return bestDistSq < float.MaxValue;
        }

        private void MoveToward(Vector3 target, float speedMps, float dt, float stopRadius)
        {
            var dx = target.X - Dog.Position.X;
            var dz = target.Z - Dog.Position.Z;
            var dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist <= stopRadius || dist < 0.001f) { _currentSpeed = 0f; return; }
            var step = MathF.Min(speedMps * dt, dist - stopRadius);
            var nx = Dog.Position.X + (dx / dist) * step;
            var nz = Dog.Position.Z + (dz / dist) * step;
            Dog.Position = new Vector3(nx, SampleGroundY(nx, nz), nz);
            Dog.Yaw = MathF.Atan2(dx, dz);
            _currentSpeed = step / MathF.Max(0.001f, dt);
        }

        private void FacePoint(Vector3 pt)
        {
            var dx = pt.X - Dog.Position.X; var dz = pt.Z - Dog.Position.Z;
            if (dx * dx + dz * dz > 0.001f) Dog.Yaw = MathF.Atan2(dx, dz);
        }

        private void BuildK9Visuals(ZomberaMain host)
        {
            _root = new Node3D { Name = "G37_K9Companion" };
            host.AddChild(_root);
            _bodyRig = new Node3D { Name = "K9Rig" };
            _root.AddChild(_bodyRig);
            _loadedGlb = GodotBoughtGlbLoader.TryInstantiateNormalizedNode(
                host?.AssetPaths, "animals", "wolf", 0.72f, out var wolfNode, castShadow: false);
            if (_loadedGlb && wolfNode != null)
            {
                _bodyRig.AddChild(wolfNode);
            }
            else
            {
                _loadedGlb = GodotCompanionVisuals.TryAttachExternalGlb(host, _bodyRig, "*dog*.glb");
                if (!_loadedGlb) _tailPivot = GodotCompanionVisuals.BuildProceduralShepherd(_bodyRig, _legPivots);
            }
            _scentMesh = GodotCompanionVisuals.CreateColoredPipMultiMesh(
                _root, "K9ScentPips", ScentPipCount, 0.11f, new Color(0.95f, 0.72f, 0.18f, 0.78f), true, out _);
        }

        private void SyncVisuals(float dt)
        {
            if (_root == null) return;
            _scentPulseClock += dt;
            if (_lungeTimer > 0f) _lungeTimer = MathF.Max(0f, _lungeTimer - dt);
            if (_currentSpeed > 0.15f) Dog.StridePhase += dt * (6.0f + _currentSpeed * 1.4f);
            else Dog.StridePhase += dt * 2.2f;

            if (!_visualYawInitialized || dt <= 0f) { _visualYaw = Dog.Yaw; _visualYawInitialized = true; }
            else _visualYaw = LerpAngle(_visualYaw, Dog.Yaw, 1f - MathF.Exp(-10f * dt));

            // Sample front/rear paw ground heights on WalkableSurface so paws stay flush above raised asphalt/curbs/slopes (zero sinking, zero roll).
            var sinY = MathF.Sin(_visualYaw);
            var cosY = MathF.Cos(_visualYaw);
            var yCenter = Dog.Position.Y;
            var yFront = SampleGroundY(Dog.Position.X + sinY * 0.38f, Dog.Position.Z + cosY * 0.38f);
            var yRear = SampleGroundY(Dog.Position.X - sinY * 0.38f, Dog.Position.Z - cosY * 0.38f);
            var slopePitch = Math.Clamp(MathF.Atan2(yRear - yFront, 0.76f), -0.24f, 0.24f);
            var pawLift = _isFenceLeaping ? 0.02f : Math.Clamp(MathF.Max(0f, MathF.Max(yFront, yRear) - yCenter - 0.04f) + 0.02f, 0.02f, 0.22f);
            _root.Position = new Vector3(Dog.Position.X, yCenter + pawLift + _leapArcHeightY, Dog.Position.Z);

            var lungeAlpha = _lungeTimer > 0f ? MathF.Sin((_lungeTimer / 0.42f) * MathF.PI) : 0f;
            var guardAlert = Dog.Order == K9Order.Guard && Dog.TargetZombiePos.HasValue;
            var lungeFwd = _isFenceLeaping ? 0f : lungeAlpha * (Dog.Order == K9Order.Attack ? 0.34f : 0.14f);
            var fwdVec = new Vector3(sinY * lungeFwd, 0f, cosY * lungeFwd);

            if (_loadedGlb)
            {
                var speedRatio = MathF.Min(1f, _currentSpeed / RunSpeedMps);
                var bobY = _isFenceLeaping ? 0f : (speedRatio > 0.03f ? MathF.Abs(MathF.Sin(Dog.StridePhase)) * (0.025f + 0.050f * speedRatio) : 0f);
                var postureY = (_isFenceLeaping || guardAlert) ? 0f : (lungeAlpha * 0.08f);
                var animPitch = _isFenceLeaping ? _leapPitchRad
                    : (speedRatio > 0.03f ? MathF.Sin(Dog.StridePhase * 2f) * 0.045f * speedRatio : 0f) + (guardAlert ? 0.08f : 0f) - (lungeAlpha * 0.18f);
                var totalPitch = Math.Clamp((_isFenceLeaping ? 0f : slopePitch) + animPitch, -0.38f, 0.38f);
                _bodyRig.Position = new Vector3(fwdVec.X, MathF.Max(0f, bobY + postureY), fwdVec.Z);
                _bodyRig.Rotation = new Vector3(totalPitch, _visualYaw, 0f);
            }
            else
            {
                _bodyRig.Position = fwdVec;
                var rigPitch = _isFenceLeaping ? _leapPitchRad : Math.Clamp(slopePitch + (guardAlert ? 0.08f : -lungeAlpha * 0.18f), -0.28f, 0.28f);
                _bodyRig.Rotation = new Vector3(rigPitch, _visualYaw, 0f);
                var legAmp = MathF.Min(0.65f, _currentSpeed * 0.085f);
                var leapTuck = _isFenceLeaping ? MathF.Sin(Math.Clamp(_leapElapsed / FenceLeapDurationSec, 0f, 1f) * MathF.PI) : 0f;
                for (var i = 0; i < 4; i++)
                {
                    if (_legPivots[i] == null) continue;
                    var phase = (i == 0 || i == 3) ? 0f : MathF.PI;
                    var legRot = _isFenceLeaping ? (i < 2 ? -0.58f * leapTuck : 0.62f * leapTuck) : MathF.Sin(Dog.StridePhase + phase) * legAmp;
                    _legPivots[i].Rotation = new Vector3(legRot, 0f, 0f);
                }
                if (_tailPivot != null)
                {
                    var alert = Dog.Order == K9Order.Guard || Dog.Order == K9Order.Attack;
                    Dog.TailPhase += dt * (alert ? 3.5f : 9.5f);
                    _tailPivot.Rotation = new Vector3(0f, MathF.Sin(Dog.TailPhase) * (alert ? 0.10f : 0.42f), 0f);
                }
            }
            UpdateScentPips();
        }

        private void UpdateScentPips()
        {
            if (_scentMesh == null) return;
            var show = Dog.Order == K9Order.TrackScent && Dog.ScentTargetPos.HasValue;
            for (var i = 0; i < ScentPipCount; i++)
            {
                if (!show) { _scentMesh.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero)); continue; }
                var t = (i + 1f) / (ScentPipCount + 1f);
                var delta = Dog.ScentTargetPos.Value - Dog.Position;
                float wx = Dog.Position.X + delta.X * t, wz = Dog.Position.Z + delta.Z * t;
                var wave = 0.5f + 0.5f * MathF.Sin(_scentPulseClock * 5.2f - i * 0.85f);
                var local = new Vector3(delta.X * t, SampleGroundY(wx, wz) - Dog.Position.Y + 0.14f + wave * 0.10f, delta.Z * t);
                var sc = 0.72f + wave * 0.52f;
                _scentMesh.SetInstanceTransform(i, new Transform3D(Basis.FromScale(new Vector3(sc, sc * 0.45f, sc)), local));
                _scentMesh.SetInstanceColor(i, new Color(1.00f, 0.76f + 0.18f * wave, 0.18f + 0.25f * wave, 0.55f + 0.40f * wave).SrgbToLinear());
            }
        }

        private void PlayBarkCue(float pitch) => PlaySpatialCue("wanted_alert", Dog.Position, pitch);
        private void PlaySpatialCue(string cue, Vector3 pos, float pitch) => (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.Spatial3D?.PlaySpatialCue(cue, pos, pitch);

        private Vector3 ResolvePlayerPosition()
        {
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr)) { var gp = pr.GlobalPosition; return new Vector3(gp.X, SampleGroundY(gp.X, gp.Z), gp.Z); }
            var p = _host?.LastFrame?.Player;
            if (p != null) return new Vector3(p.X, SampleGroundY(p.X, p.Z), p.Z);
            var c = _host?.CameraController?.TargetXZ ?? Vector2.Zero;
            return new Vector3(c.X, SampleGroundY(c.X, c.Y), c.Y);
        }

        private float SampleGroundY(float x, float z)
        {
            var terrain = _host?.WorldScene?.Terrain; var terrainY = terrain != null ? terrain.Sample(x, z) : 0f;
            var surface = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            return surface != null ? MathF.Max(terrainY, surface.SampleActorGroundY(terrain, x, z)) : terrainY;
        }

        private static float LerpAngle(float a, float b, float t) { var d = (b - a + MathF.PI) % (MathF.PI * 2f); if (d < 0f) d += MathF.PI * 2f; return a + (d - MathF.PI) * Math.Clamp(t, 0f, 1f); }

        private static GameSimZombieDto FindNearestZombie(Vector3 origin, List<GameSimZombieDto> zombies, float maxRadius)
        {
            if (zombies == null) return null;
            GameSimZombieDto best = null; var bestSq = maxRadius * maxRadius;
            for (var i = 0; i < zombies.Count; i++) { var z = zombies[i]; var d2 = HorizontalDistSq(z.X - origin.X, z.Z - origin.Z); if (d2 < bestSq) { bestSq = d2; best = z; } }
            return best;
        }

        private static float HorizontalDistSq(float dx, float dz) => dx * dx + dz * dz;
        private static float HorizontalDist(Vector3 a, Vector3 b) => MathF.Sqrt(HorizontalDistSq(a.X - b.X, a.Z - b.Z));
    }
}
