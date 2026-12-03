// GodotPlaytestController.ParkourAndProps.cs — Live scene/streetscape solid world-prop sync,
// automatic one-hand guard-rail vaulting, level & stamina-gated One-Hand Vault / Two-Hand
// Pull-Over / Utility Pole Climbing / Fail-Stumble bounce-back, UmaParkourPoseModifier sync,
// and deterministic headless self-test.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private const float AutoVaultMinSpeedMps = 1.5f;
        private const float AutoVaultMinFacingDot = 0.5736f; // cos(55 deg)
        private const float AutoVaultStaminaCost = 6f, MedVaultStaminaCost = 10f, TallPullOverStaminaCost = 20f, FailStumbleStaminaCost = 6f;
        private const float PoleClimbMinStamina = 18f, PoleClimbDrainPerSec = 14f, PoleClimbMaxHeightM = 4.8f;

        private readonly WorldSolidPropIndex _solidProps = new();

        private int _guardRailSegCount, _vaultAltCount, _climbingPoleIdx = -1;
        private bool _livingStreetscapeSynced, _isPoleClimbing, _parkourUseLeftHand = true, _hasTestStatsOverride;
        private WorldObstacleCircle _climbingPole;
        private Vector2 _poleClimbFaceDir, _stumbleRecoilStartXZ, _stumbleRecoilEndXZ;
        private ParkourKind _parkourKind = ParkourKind.None;
        private float _vaultDurationSec = VaultDurationSec, _vaultPeakHeightM = VaultPeakHeightM;
        private float _poleClimbHeightM, _poleClimbCycle, _poleSlipCheckAccum;
        private float _autoVaultCooldownSec, _lowStaminaToastCooldown, _sceneSyncAccum, _lastParkourDt = 0.016f;
        private float _fallbackStamina = 100f, _fallbackStaminaDelaySec;
        private uint _parkourRng = 0x9E3779B9u;
        private UmaParkourPoseModifier _cachedParkourMod;
        private int _testAgilityLv = 3, _testStrengthLv = 3, _testPoleInputDir;
        private static bool _parkourSelfTestLogged;

        public int SolidPropObstacleCount => _solidProps.Count;
        public int ClimbablePoleCount => _solidProps.ClimbablePoleCount;
        public int GuardRailSegmentCount => _guardRailSegCount;
        public ParkourKind ActiveParkourKind => _parkourKind;
        public bool IsPlayerClimbingPole => _isPoleClimbing;

        private void InitializeWorldPropsAndParkour()
        {
            _solidProps.Clear();
            _guardRailSegCount = 0; _livingStreetscapeSynced = false;
            _isPoleClimbing = false; _climbingPoleIdx = -1; _parkourKind = ParkourKind.None;
            _autoVaultCooldownSec = 0f; _lowStaminaToastCooldown = 0f; _sceneSyncAccum = 0f;
            _solidProps.LoadPlacementFiles(_main?.AssetPaths?.SceneJsonPath, seg => { AddStaticSegment(seg); _guardRailSegCount++; });
            SyncLiveSceneObstaclesIfNeeded(99f);
        }

        private void RunParkourSelfTestOnce()
        {
            if (_parkourSelfTestLogged) return;
            _parkourSelfTestLogged = true;
            GD.Print(RunParkourAndSolidWorldSelfTest().FormatSmokeLine());
        }

        private void SyncLiveSceneObstaclesIfNeeded(float dt)
        {
            if (_main == null) return;
            if (!_livingStreetscapeSynced) SyncLivingStreetscapeObstacles();
            _sceneSyncAccum += dt;
            if (_sceneSyncAccum < 1.5f) return;
            _sceneSyncAccum = 0f;
            ScanSceneSolidMultiMeshes(_main);
        }

        private void SyncLivingStreetscapeObstacles()
        {
            var ls = _main?.LivingStreetscape;
            if (ls == null || (ls.Guardrails.Count == 0 && ls.PowerSpans.Count == 0 && ls.StreetLamps.Count == 0 && ls.Signals.Count == 0)) return;
            _livingStreetscapeSynced = true;
            for (var i = 0; i < ls.Guardrails.Count; i++) { var g = ls.Guardrails[i]; AddStaticSegment(new WorldCollisionSegment(g.StartPos.X, g.StartPos.Z, g.EndPos.X, g.EndPos.Z, 0.85f, true, 0.14f, isGuardRail: true)); _guardRailSegCount++; }
            for (var i = 0; i < ls.PowerSpans.Count; i++) { var sp = ls.PowerSpans[i]; _solidProps.Add(new WorldObstacleCircle(sp.PoleA.X, sp.PoleA.Z, 0.24f, 7.5f, true, 1), true); _solidProps.Add(new WorldObstacleCircle(sp.PoleB.X, sp.PoleB.Z, 0.24f, 7.5f, true, 1), true); }
            for (var i = 0; i < ls.StreetLamps.Count; i++) _solidProps.Add(new WorldObstacleCircle(ls.StreetLamps[i].PosXZ.X, ls.StreetLamps[i].PosXZ.Y, 0.20f, 6.2f, true, 2), true);
            for (var i = 0; i < ls.Signals.Count; i++) _solidProps.Add(new WorldObstacleCircle(ls.Signals[i].MastPosXZ.X, ls.Signals[i].MastPosXZ.Y, 0.24f, 6.0f, true, 1), true);
            for (var i = 0; i < ls.Signs.Count; i++) _solidProps.Add(new WorldObstacleCircle(ls.Signs[i].PosXZ.X, ls.Signs[i].PosXZ.Y, 0.16f, 2.6f, false, 5), true);
            for (var i = 0; i < ls.Pois.Count; i++)
            {
                var poi = ls.Pois[i];
                if (poi.PoiKind == ParkWildernessPoiKind.FootpathTrail || poi.PoiKind == ParkWildernessPoiKind.CampsiteClearing) continue;
                _solidProps.Add(new WorldObstacleCircle(poi.PosXZ.X, poi.PosXZ.Y, poi.PoiKind == ParkWildernessPoiKind.CityParkBench ? 0.65f : 1.65f, 1.4f, false, 5), true);
            }
        }

        private void ScanSceneSolidMultiMeshes(Node node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node) || node is CanvasLayer) return;
            if (node is MultiMeshInstance3D mmi && mmi.Visible && mmi.Multimesh != null) TryIndexSolidMultiMesh(mmi);
            var nName = node.Name.ToString();
            if (nName == "RealCharacters" || nName == "DirectAimVisuals" || nName == "ZomberaWalkableInteriors") return;
            for (var i = 0; i < node.GetChildCount(); i++) ScanSceneSolidMultiMeshes(node.GetChild(i));
        }

        private void TryIndexSolidMultiMesh(MultiMeshInstance3D mmi)
        {
            var mm = mmi.Multimesh;
            var count = mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
            if (count <= 0) return;
            if (!_solidProps.CheckOrUpdateMultiMeshSig(mmi.GetInstanceId(), mm.GetRid().Id ^ ((ulong)(uint)count << 32))) return;
            if (!ParkourObstacleRules.TryClassifyMultiMeshNode(mmi.Name.ToString(), out var kind, out var isPole, out var isGuardRail, out var defRad, out var heightM)) return;

            var gt = mmi.GlobalTransform; var isId = gt == Transform3D.Identity;
            var meshAabb = mm.Mesh != null ? mm.Mesh.GetAabb() : new Aabb(new Vector3(-0.5f, 0f, -0.5f), Vector3.One);
            var meshSpan = MathF.Max(meshAabb.Size.X, meshAabb.Size.Z) * 0.5f;
            for (var i = 0; i < count; i++)
            {
                var xf = isId ? mm.GetInstanceTransform(i) : gt * mm.GetInstanceTransform(i);
                if (isGuardRail) { AddMultiMeshGuardRailSegment(in xf, meshAabb); continue; }
                var sx = MathF.Sqrt(xf.Basis.X.X * xf.Basis.X.X + xf.Basis.X.Z * xf.Basis.X.Z);
                var sz = MathF.Sqrt(xf.Basis.Z.X * xf.Basis.Z.X + xf.Basis.Z.Z * xf.Basis.Z.Z);
                if (sx < 0.04f && sz < 0.04f) continue;
                var estR = isPole ? defRad : Math.Clamp(MathF.Max(defRad, meshSpan * (sx + sz) * 0.42f), 0.20f, 2.20f);
                _solidProps.Add(new WorldObstacleCircle(xf.Origin.X, xf.Origin.Z, estR, heightM, isPole, kind), deduplicate: true);
            }
        }

        private void AddMultiMeshGuardRailSegment(in Transform3D xf, Aabb aabb)
        {
            var bx = new Vector2(xf.Basis.X.X, xf.Basis.X.Z); var bz = new Vector2(xf.Basis.Z.X, xf.Basis.Z.Z);
            float lx = bx.Length() * MathF.Max(0.5f, aabb.Size.X), lz = bz.Length() * MathF.Max(0.5f, aabb.Size.Z);
            var axis = lx >= lz ? bx : bz;
            if (axis.LengthSquared() < 1e-4f) return;
            var dir = axis.Normalized(); var halfL = Math.Clamp(MathF.Max(lx, lz) * 0.5f, 0.5f, 6.5f);
            AddStaticSegment(new WorldCollisionSegment(xf.Origin.X - dir.X * halfL, xf.Origin.Z - dir.Y * halfL, xf.Origin.X + dir.X * halfL, xf.Origin.Z + dir.Y * halfL, 0.85f, true, 0.14f, isGuardRail: true));
            _guardRailSegCount++;
        }

        private void ResolveSolidWorldPropPushout(ref Vector2 pos, Vector2 moveDir)
        {
            _solidProps.ResolveCirclePushout(ref pos, moveDir, PlayerColRadiusM, _playerJumpOffsetY, _isPoleClimbing ? _climbingPoleIdx : -1);
            if ((_actors as GodotRealActorSystem)?.WalkableSurface is { } ws)
            { float px = pos.X, pz = pos.Y; if (ws.ResolveParkedVehiclePushout(ref px, ref pz)) pos = new Vector2(px, pz); }
        }

        private bool TryAutoVaultGuardRail(Vector2 prevXZ, Vector2 moveDir, float stepDist)
        {
            if (_isVaulting || _isPoleClimbing || _autoVaultCooldownSec > 0f) return false;
            if (MathF.Max(_directSpeedMps, stepDist / MathF.Max(0.004f, _lastParkourDt)) <= AutoVaultMinSpeedMps) return false;
            var bestIdx = -1; var bestT = MathF.Max(1.05f, PlayerColRadiusM + stepDist + 0.45f);
            Vector2 bestHit = Vector2.Zero; WorldCollisionSegment bestSeg = default;
            for (var i = 0; i < _colQueryScratch.Count; i++)
            {
                var idx = _colQueryScratch[i]; var seg = _colSegs[idx];
                if (!seg.IsGuardRail && !(seg.IsFence && seg.HeightM <= 0.95f)) continue;
                if (MathF.Abs(moveDir.Dot(ParkourObstacleRules.ComputeSegmentNormal(in seg))) < AutoVaultMinFacingDot) continue;
                if (TryIntersectRay2DSegment(prevXZ, moveDir, bestT, in seg, out var t)) { bestT = t; bestIdx = idx; bestHit = prevXZ + moveDir * t; bestSeg = seg; }
            }
            if (bestIdx < 0) return false;
            if (GetPlayerStamina() < AutoVaultStaminaCost)
            {
                if (_lowStaminaToastCooldown <= 0f) { _lowStaminaToastCooldown = 1.2f; _lastActionToast = "Low Stamina — Cannot Vault Guard Rail"; }
                return false;
            }
            StartObstacleParkour(bestIdx, bestHit, moveDir, in bestSeg, isAutoGuardRail: true);
            return _isVaulting;
        }

        private bool TryFindVaultableObstacleAhead(Vector2 fwdXZ, float rangeM, out int hitIdx, out Vector2 hitPt, out WorldCollisionSegment hitSeg)
        {
            hitIdx = -1; hitPt = Vector2.Zero; hitSeg = default;
            if (!_colInitialized) InitializeWorldCollision();
            QueryNearbyStaticSegments(_directPosXZ, rangeM + 2f);
            CollectDynamicWallSegments(_directPosXZ, 2f);
            var bestT = rangeM;
            for (var i = 0; i < _colQueryScratch.Count; i++)
            {
                var idx = _colQueryScratch[i]; var seg = _colSegs[idx];
                if (!seg.IsFence && !seg.IsGuardRail && seg.HeightM > 2.55f) continue;
                if (TryIntersectRay2DSegment(_directPosXZ, fwdXZ, bestT, in seg, out var t)) { bestT = t; hitIdx = idx; hitPt = _directPosXZ + fwdXZ * t; hitSeg = seg; }
            }
            for (var i = 0; i < _dynamicWallScratch.Count; i++)
            {
                var seg = _dynamicWallScratch[i];
                if (!seg.IsFence && !seg.IsGuardRail && seg.HeightM > 2.55f) continue;
                if (TryIntersectRay2DSegment(_directPosXZ, fwdXZ, bestT, in seg, out var t)) { bestT = t; hitIdx = -2; hitPt = _directPosXZ + fwdXZ * t; hitSeg = seg; }
            }
            return hitIdx >= 0 || hitIdx == -2;
        }

        private bool TryFindClimbablePoleAhead(Vector2 fwdXZ, float rangeM, out int hitIdx, out WorldObstacleCircle hitPole)
        {
            if (!_colInitialized) InitializeWorldCollision();
            if (!_livingStreetscapeSynced) SyncLivingStreetscapeObstacles();
            return _solidProps.TryFindClimbablePoleAhead(_directPosXZ, fwdXZ, rangeM, out hitIdx, out hitPole);
        }

        private void StartObstacleParkour(int segIdx, Vector2 hitPt, Vector2 fwdXZ, in WorldCollisionSegment seg, bool isAutoGuardRail)
        {
            ResolvePlayerParkourStats(out var agi, out var str);
            var stamina = GetPlayerStamina();
            var isGuardRail = seg.IsGuardRail || seg.HeightM <= 0.95f;
            var isTall = !isGuardRail && (seg.HeightM > 1.35f || (seg.HeightM > 1.30f && agi < 2));
            var chance = ParkourObstacleRules.ComputeSuccessChance(seg.HeightM, isGuardRail, agi, str, stamina);
            var crossN = ParkourObstacleRules.ComputeSegmentNormal(in seg);
            if (crossN.Dot(fwdXZ) < 0f) crossN = -crossN;
            if (chance <= 0.001f || (chance < 0.999f && NextParkourRand01() > chance)) { StartFailStumble(crossN, agi); return; }

            ConsumePlayerStamina(isGuardRail ? AutoVaultStaminaCost : (isTall ? TallPullOverStaminaCost : MedVaultStaminaCost), isTall ? 0.70f : 0.45f);
            _parkourKind = isTall ? ParkourKind.TwoHandPullOver : ParkourKind.OneHandVault;
            _parkourUseLeftHand = ResolveVaultUseLeftHand();
            _vaultDurationSec = isGuardRail ? 0.40f : (isTall ? 0.78f / (0.92f + Math.Min(agi + str, 20) * 0.014f) : 0.48f / (0.94f + Math.Min(agi, 20) * 0.012f));
            _vaultPeakHeightM = isGuardRail ? 0.96f : (isTall ? Math.Clamp(seg.HeightM + 0.14f, 1.48f, 2.20f) : Math.Clamp(seg.HeightM + 0.10f, 1.15f, 1.45f));
            _vaultStartXZ = _directPosXZ;
            var clearDist = isTall ? 1.55f : (isGuardRail ? 1.45f : VaultClearDistM);
            var desiredEnd = hitPt + crossN * MathF.Max(1.00f, clearDist - (hitPt - _directPosXZ).Length() * 0.35f);
            _vaultIgnoredSegIdx = segIdx; _isVaulting = true; _vaultElapsed = 0f; _playerVertVel = 0f; _directMoveTargetXZ = null; _autoVaultCooldownSec = 0.55f;
            _vaultEndXZ = ResolvePlayerMovementWithCollision(hitPt, desiredEnd);
            _directVisualYaw = MathF.Atan2(crossN.X, crossN.Y);
            _main?.SquadJobs?.AwardSkillXp("player", SquadSkill.Athletics, isTall ? 6.0f : (isGuardRail ? 2.0f : 3.5f));
            _audio.PlayCue("ui_click");
            _lastActionToast = isAutoGuardRail ? "Auto-Vaulted Guard Rail (One-Hand)" : (isTall ? $"Two-Hand Pull-Over (Agility Lv {agi})" : $"One-Hand Vault (Agility Lv {agi})");
            SyncParkourPoseModifier(0.02f, 1f);
        }

        private void StartFailStumble(Vector2 intoDir, int agi)
        {
            ConsumePlayerStamina(FailStumbleStaminaCost, 0.75f);
            _parkourKind = ParkourKind.FailStumble; _vaultDurationSec = 0.48f; _vaultElapsed = 0f; _vaultIgnoredSegIdx = -1;
            _isVaulting = true; _playerVertVel = 0f; _directMoveTargetXZ = null; _autoVaultCooldownSec = 0.65f;
            _stumbleRecoilStartXZ = _directPosXZ;
            _stumbleRecoilEndXZ = ResolvePlayerMovementWithCollision(_directPosXZ, _directPosXZ - intoDir * 0.48f);
            _directVisualYaw = MathF.Atan2(intoDir.X, intoDir.Y);
            _audio.PlayCue("melee_hit");
            _lastActionToast = $"Climb failed! (Agility Lv {agi} · Stamina {MathF.Round(GetPlayerStamina()):F0}%)";
            SyncParkourPoseModifier(0.02f, 1f);
        }

        private void TryStartPoleClimb(int poleIdx, in WorldObstacleCircle pole)
        {
            ResolvePlayerParkourStats(out var agi, out _);
            var toPole = new Vector2(pole.X - _directPosXZ.X, pole.Z - _directPosXZ.Y);
            var faceDir = toPole.LengthSquared() > 1e-4f ? toPole.Normalized() : new Vector2(MathF.Sin(_directVisualYaw), MathF.Cos(_directVisualYaw));
            if (GetPlayerStamina() < PoleClimbMinStamina) { StartFailStumble(faceDir, agi); return; }

            ConsumePlayerStamina(5f, 0.50f);
            _isPoleClimbing = true; _isVaulting = true; _parkourKind = ParkourKind.PoleClimb;
            _climbingPoleIdx = poleIdx; _climbingPole = pole; _poleClimbFaceDir = faceDir;
            _directPosXZ = new Vector2(pole.X, pole.Z) - faceDir * (pole.RadiusM + 0.30f);
            _directVisualYaw = MathF.Atan2(faceDir.X, faceDir.Y);
            _poleClimbHeightM = MathF.Max(0.35f, _playerJumpOffsetY);
            _poleClimbCycle = 0f; _poleSlipCheckAccum = 0f; _playerJumpOffsetY = _poleClimbHeightM;
            _playerVertVel = 0f; _directMoveTargetXZ = null; _directMoving = false; _directSpeedMps = 0f;
            _audio.PlayCue("ui_click");
            _lastActionToast = $"Climbing Pole [W Up / S Down / Space Hop Off] · Agility Lv {agi}";
            SyncParkourPoseModifier(0f, 1f);
        }

        private void HopOffClimbingPole()
        {
            _isPoleClimbing = false; _isVaulting = false; _climbingPoleIdx = -1; _parkourKind = ParkourKind.None;
            _directPosXZ = ResolvePlayerMovementWithCollision(_directPosXZ, _directPosXZ - _poleClimbFaceDir * 0.90f);
            _playerVertVel = 3.2f; ClearParkourPoseModifier(); _audio.PlayCue("ui_click");
            _lastActionToast = "Hopped Off Pole [Space]";
        }

        private void StepPoleClimb(float cdt)
        {
            if (!_isVaulting) { _isPoleClimbing = false; _parkourKind = ParkourKind.None; ClearParkourPoseModifier(); return; }
            ResolvePlayerParkourStats(out var agi, out var str);
            var dir = _testPoleInputDir != 0 ? _testPoleInputDir
                : ((Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) ? 1 : ((Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) ? -1 : 0));
            var upSpeed = Math.Clamp(1.35f + agi * 0.055f + str * 0.035f, 1.40f, 3.20f);
            var drain = dir > 0 ? PoleClimbDrainPerSec * Math.Clamp(1.08f - (agi + str) * 0.012f, 0.68f, 1.08f) : (dir < 0 ? 3.0f : 4.5f);
            ConsumePlayerStamina(drain * cdt, 0.60f);

            var prevH = _poleClimbHeightM;
            _poleClimbHeightM = Math.Clamp(_poleClimbHeightM + (dir > 0 ? upSpeed : (dir < 0 ? -2.40f : 0f)) * cdt, 0f, MathF.Min(PoleClimbMaxHeightM, MathF.Max(2.2f, _climbingPole.HeightM - 1.6f)));
            _poleClimbCycle += (_poleClimbHeightM - prevH) * 1.15f;
            _playerJumpOffsetY = _poleClimbHeightM; _directVisualYaw = MathF.Atan2(_poleClimbFaceDir.X, _poleClimbFaceDir.Y);
            _directMoving = false; _directSpeedMps = 0f;

            if (dir < 0 && _poleClimbHeightM <= 0.05f)
            { _isPoleClimbing = false; _isVaulting = false; _climbingPoleIdx = -1; _playerJumpOffsetY = 0f; _parkourKind = ParkourKind.None; ClearParkourPoseModifier(); _lastActionToast = "Dismounted Pole"; return; }

            var stamina = GetPlayerStamina();
            if (stamina <= 0.1f || CheckHighPoleSlip(cdt, dir, agi, stamina))
            {
                _isPoleClimbing = false; _isVaulting = false; _climbingPoleIdx = -1;
                _directPosXZ = ResolvePlayerMovementWithCollision(_directPosXZ, _directPosXZ - _poleClimbFaceDir * 0.55f);
                _playerVertVel = -1.2f; _parkourKind = ParkourKind.None; ClearParkourPoseModifier(); _audio.PlayCue("melee_hit");
                _lastActionToast = $"Climb failed! Lost grip on pole (Agility Lv {agi} · Stamina {MathF.Round(stamina):F0}%)";
                return;
            }
            if (dir > 0 && _poleClimbHeightM > prevH + 0.001f) _main?.SquadJobs?.AwardSkillXp("player", SquadSkill.Athletics, 1.8f * cdt);
            SyncParkourPoseModifier(0.5f, 0.96f);
        }

        private bool CheckHighPoleSlip(float cdt, int dir, int agi, float stamina)
        {
            if (dir <= 0 || _poleClimbHeightM < 2.6f || agi >= 5) return false;
            if ((_poleSlipCheckAccum += cdt) < 0.95f) return false;
            _poleSlipCheckAccum = 0f;
            return NextParkourRand01() < (5 - agi) * 0.055f * (stamina < 35f ? 1.5f : 0.65f);
        }

        private void StepActiveParkourVaultOrStumble(float cdt)
        {
            _vaultElapsed += cdt;
            var u = Math.Clamp(_vaultElapsed / MathF.Max(0.15f, _vaultDurationSec), 0f, 1f);
            if (_parkourKind == ParkourKind.FailStumble)
            {
                if (u < 0.38f)
                {
                    var p1 = u / 0.38f;
                    _directPosXZ = _stumbleRecoilStartXZ + new Vector2(MathF.Sin(_directVisualYaw), MathF.Cos(_directVisualYaw)) * (0.20f * MathF.Sin(p1 * MathF.PI));
                    _playerJumpOffsetY = MathF.Sin(p1 * MathF.PI) * 0.38f;
                }
                else { _directPosXZ = _stumbleRecoilStartXZ.Lerp(_stumbleRecoilEndXZ, (u - 0.38f) / 0.62f); _playerJumpOffsetY = 0f; }
                _directMoving = false; _directSpeedMps = 0f;
            }
            else
            {
                _directPosXZ = _vaultStartXZ.Lerp(_vaultEndXZ, u);
                _playerJumpOffsetY = _parkourKind == ParkourKind.TwoHandPullOver
                    ? (u < 0.45f ? (u / 0.45f) * _vaultPeakHeightM : MathF.Cos(((u - 0.45f) / 0.55f) * MathF.PI * 0.5f) * _vaultPeakHeightM)
                    : MathF.Sin(u * MathF.PI) * _vaultPeakHeightM;
                _directMoving = true; _directSpeedMps = DirectSprintSpeedMps;
            }
            SyncParkourPoseModifier(u, u < 0.90f ? 0.96f : (1f - (u - 0.90f) * 10f));
            if (u >= 1f) { _isVaulting = false; _vaultIgnoredSegIdx = -1; _playerJumpOffsetY = 0f; _parkourKind = ParkourKind.None; ClearParkourPoseModifier(); }
        }

        private float ComputeParkourRootPitchRad() => _parkourKind switch
        {
            ParkourKind.OneHandVault => Mathf.DegToRad(10f * MathF.Sin(Math.Clamp(_vaultElapsed / MathF.Max(0.1f, _vaultDurationSec), 0f, 1f) * MathF.PI)),
            ParkourKind.FailStumble => Mathf.DegToRad(-8f * MathF.Sin(Math.Clamp(_vaultElapsed / MathF.Max(0.1f, _vaultDurationSec), 0f, 1f) * MathF.PI)),
            _ => 0f
        };

        private void SyncParkourPoseModifier(float phase01, float blendWeight)
        {
            if (_actors?.PlayerRoot == null) return;
            if (_cachedParkourMod == null || !GodotObject.IsInstanceValid(_cachedParkourMod)) _cachedParkourMod = UmaParkourPoseModifier.EnsureAttached(_actors.PlayerRoot);
            _cachedParkourMod?.SetParkourPose(_parkourKind, phase01, _parkourUseLeftHand, blendWeight, _poleClimbCycle);
        }

        private void ClearParkourPoseModifier() { if (_cachedParkourMod != null && GodotObject.IsInstanceValid(_cachedParkourMod)) _cachedParkourMod.ClearParkourPose(); }

        private bool ResolveVaultUseLeftHand()
        {
            var key = (_actors as GodotRealActorSystem)?.ActiveEquippedWeaponKey;
            return (!string.IsNullOrEmpty(key) && !GodotOrchWeaponCatalog.IsOffhandWeapon(key)) || ((_vaultAltCount++ & 1) == 0);
        }

        private void ResolvePlayerParkourStats(out int agilityLv, out int strengthLv)
        {
            if (_hasTestStatsOverride) { agilityLv = _testAgilityLv; strengthLv = _testStrengthLv; return; }
            agilityLv = 3; strengthLv = 3; var found = false;
            var sj = _main?.SquadJobs;
            if (sj != null && sj.MemberCount > 0)
            {
                sj.GetMemberSkillReadout("player", 2, out var aD, out _, out _, out _);
                sj.GetMemberSkillReadout("player", 0, out var sD, out _, out _, out _);
                var ath = sj.Level("player", SquadSkill.Athletics);
                if (aD > 1 || sD > 1 || ath > 1) { agilityLv = Math.Max(aD, ath); strengthLv = Math.Max(sD, ath); found = true; }
            }
            var skills = _cachedPlaytest?.Combat?.SkillLevels;
            if (skills != null)
            {
                if (skills.TryGetValue("Agility", out var av) || skills.TryGetValue("Athletics", out av)) { agilityLv = Math.Max(1, (int)MathF.Round(av)); found = true; }
                if (skills.TryGetValue("Strength", out var sv)) { strengthLv = Math.Max(1, (int)MathF.Round(sv)); found = true; }
            }
            if (!found) { agilityLv = 3; strengthLv = 3; }
        }

        private float GetPlayerStamina() => _main?.MedicalNeeds?.Needs != null ? _main.MedicalNeeds.Needs.Stamina : _fallbackStamina;

        private void ConsumePlayerStamina(float amount, float regenDelaySec)
        {
            if (amount <= 0f) return;
            if (_main?.MedicalNeeds != null) _main.MedicalNeeds.DrainStamina(amount, regenDelaySec);
            else { _fallbackStamina = Math.Clamp(_fallbackStamina - amount, 0f, 100f); _fallbackStaminaDelaySec = MathF.Max(_fallbackStaminaDelaySec, regenDelaySec); }
        }

        private void StepFallbackStamina(float cdt)
        {
            _lastParkourDt = cdt;
            if (_autoVaultCooldownSec > 0f) _autoVaultCooldownSec = MathF.Max(0f, _autoVaultCooldownSec - cdt);
            if (_lowStaminaToastCooldown > 0f) _lowStaminaToastCooldown = MathF.Max(0f, _lowStaminaToastCooldown - cdt);
            if (_main?.MedicalNeeds != null) return;
            if (_fallbackStaminaDelaySec > 0f) _fallbackStaminaDelaySec = MathF.Max(0f, _fallbackStaminaDelaySec - cdt);
            else if (_fallbackStamina < 100f) _fallbackStamina = MathF.Min(100f, _fallbackStamina + 14.5f * cdt);
        }

        private float NextParkourRand01() { _parkourRng ^= _parkourRng << 13; _parkourRng ^= _parkourRng >> 17; _parkourRng ^= _parkourRng << 5; return (_parkourRng & 0xFFFFu) * (1f / 65536f); }

        public ParkourAndSolidWorldSelfTestResult RunParkourAndSolidWorldSelfTest()
        {
            var t = new GodotPlaytestController { _colInitialized = true, _hasTestStatsOverride = true, _testAgilityLv = 3, _testStrengthLv = 3 };
            t._solidProps.Add(new WorldObstacleCircle(10f, 0f, 0.24f, 7.5f, true, 1), false);
            t.AddStaticSegment(new WorldCollisionSegment(20f, -4f, 20f, 4f, 0.85f, true, 0.14f, isGuardRail: true)); t._guardRailSegCount++;
            t.AddStaticSegment(new WorldCollisionSegment(30f, -4f, 30f, 4f, 1.65f, true, 0.08f, isGuardRail: false));

            var blocked = t.ResolvePlayerMovementWithCollision(new Vector2(8.6f, 0f), new Vector2(11.4f, 0f));
            var poleDist = blocked.DistanceTo(new Vector2(10f, 0f));
            var slidePos = t.ResolvePlayerMovementWithCollision(new Vector2(8.8f, 0.22f), new Vector2(11.2f, 0.22f));
            var poleBlockOk = poleDist >= PlayerColRadiusM + 0.24f - 0.02f && blocked.X < 9.5f && slidePos.DistanceTo(new Vector2(10f, 0f)) >= PlayerColRadiusM + 0.24f - 0.02f;

            t._directPosXZ = new Vector2(19.15f, 0f); t._directMoving = true; t._directSpeedMps = 5.2f; t._fallbackStamina = 100f;
            t._directPosXZ = t.ResolvePlayerMovementWithCollision(t._directPosXZ, new Vector2(20.4f, 0f));
            var autoStarted = t._isVaulting && t._parkourKind == ParkourKind.OneHandVault;
            for (var s = 0; s < 35 && t._isVaulting; s++) t.StepJumpAndVault(0.02f);
            var guardRailAutoVaultOk = autoStarted && !t._isVaulting && t._directPosXZ.X > 20.5f && t._fallbackStamina < 99f;

            t._testAgilityLv = 1; t._testStrengthLv = 1; t._fallbackStamina = 10f; t._directPosXZ = new Vector2(29.1f, 0f); t._directVisualYaw = MathF.PI * 0.5f;
            t.TryTriggerSpaceJumpOrVault();
            var lowFailed = t._isVaulting && t._parkourKind == ParkourKind.FailStumble && t._lastActionToast.Contains("Climb failed!", StringComparison.Ordinal);
            for (var s = 0; s < 40 && t._isVaulting; s++) t.StepJumpAndVault(0.02f);
            var stayedTakeoff = t._directPosXZ.X < 29.8f;

            t._testAgilityLv = 10; t._testStrengthLv = 10; t._fallbackStamina = 100f; t._directPosXZ = new Vector2(29.1f, 0f); t._directVisualYaw = MathF.PI * 0.5f;
            t.TryTriggerSpaceJumpOrVault();
            var highPull = t._isVaulting && t._parkourKind == ParkourKind.TwoHandPullOver;
            for (var s = 0; s < 60 && t._isVaulting; s++) t.StepJumpAndVault(0.02f);
            var skillFailGateOk = lowFailed && stayedTakeoff && highPull && t._directPosXZ.X > 30.4f;

            t._testAgilityLv = 5; t._testStrengthLv = 5; t._fallbackStamina = 32f; t._directPosXZ = new Vector2(9.1f, 0f); t._directVisualYaw = MathF.PI * 0.5f;
            t.TryTriggerSpaceJumpOrVault();
            var climbStarted = t._isPoleClimbing && t._parkourKind == ParkourKind.PoleClimb;
            t._testPoleInputDir = 1; var peakH = 0f;
            for (var s = 0; s < 160 && t._isPoleClimbing; s++) { t.StepJumpAndVault(0.03f); if (t._playerJumpOffsetY > peakH) peakH = t._playerJumpOffsetY; }
            var slippedOut = !t._isPoleClimbing && t._fallbackStamina <= 0.2f;
            for (var s = 0; s < 120 && t._playerJumpOffsetY > 0f; s++) t.StepJumpAndVault(0.03f);
            var poleClimbOk = climbStarted && peakH > 1.5f && slippedOut && t._playerJumpOffsetY <= 0.001f;

            return new ParkourAndSolidWorldSelfTestResult(poleBlockOk && guardRailAutoVaultOk && skillFailGateOk && poleClimbOk,
                poleBlockOk, guardRailAutoVaultOk, skillFailGateOk, poleClimbOk, _solidProps.Count, _guardRailSegCount, _solidProps.ClimbablePoleCount,
                $"poleDist={poleDist:F2}m peakClimb={peakH:F2}m");
        }
    }
}
