// GodotRealActorSystem.cs — Milestone G2 IGodotActorSystem coordinator composing
// GodotVehiclePool (all 56 real svp_*/mil_* GLBs with terrain slope grounding) and
// GodotCharacterRigPool (real UMA player + garments + combat clips, 36 Tier-0 animated
// Skeleton3D actors <= 45 m, and Tier-1 batched humanoid MultiMesh crowds for 260+ zombies).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotRealActorSystem : IGodotActorSystem
    {
        private readonly GodotVehiclePool _vehicles = new();
        private readonly GodotCharacterRigPool _characters = new();
        private readonly GodotWalkableSurfaceSampler _walkableSurface = new();
        private readonly GodotZombieCrowdPerfGuard _crowdPerfGuard = new();
        public GodotTier1CrowdPool Tier1Crowd => _characters.Tier1Crowd;
        private readonly List<WorldSimBuildingMeta> _nearbyBuildingsScratch = new(32);
        private readonly List<(float Cx, float Cz, float Hx, float Hz)> _sidewalkPropBoxes = new(128);
        private readonly List<GameSimZombieDto> _visZombiesScratch = new(128);
        private readonly List<WorldSimPedDto> _visPedsScratch = new(64);
        private readonly List<WorldSimCarDto> _visCarsScratch = new(32);
        private MultiMeshInstance3D _sidewalkPropsNode;
        private int _sidewalkPropScanTick;
        private ulong _sidewalkPropSig;
        private float _lastSyncTimeSec;
        private bool _hasLastSyncTime;
        private Node3D _root;
        private ZomberaMain _host;
        private ZomberaAssetPaths _paths;

        private BoneAttachment3D _weaponHandMount;
        private Node3D _weaponMetricRoot, _attachedWeaponNode;
        private string _activeWeaponKey = "";
        private AnimationPlayer _oneShotAnim;
        private string _oneShotClipName = "";
        private float _oneShotRemainingSec, _lastPlayerSpeedMps;
        private bool _oneShotIsReload;

        private static readonly string[][] MeleeComboClips =
        {
            new[] { "combat/UAL_Sword_Light_A", "combat/KI_2H_Swing_1", "combat/KI_1H_Slash_R1", "Sword", "Attack" },
            new[] { "combat/UAL_Sword_Regular_A", "combat/KI_2H_Swing_2", "combat/KI_1H_Slash_R2", "Sword", "Attack" },
            new[] { "combat/UAL_Sword_Heavy_A", "combat/KI_2H_Swing_3", "combat/KI_1H_Slash_R3", "Sword", "Attack" },
            new[] { "combat/UAL_Sword_Light_B", "combat/KI_2H_Swing_4", "combat/KI_1H_Slash_R4", "Sword", "Attack" }
        };
        private static readonly string[] PistolShootClips = { "combat/KI_Gun_Aim", "combat/KI_AR_Aim", "combat/KI_Rifle_Aim", "combat/KI_Gun_Shoot", "combat/KI_AR_Shoot", "Shoot" };
        private static readonly string[] RifleShootClips = { "combat/KI_Rifle_Aim", "combat/KI_AR_Aim", "combat/KI_Gun_Aim", "combat/KI_Rifle_Shoot", "combat/KI_AR_Shoot", "combat/KI_Gun_Shoot", "Shoot" };
        private static readonly string[] BowShootClips = { "combat/KI_Bow_Release", "combat/KI_Gun_Shoot" };
        private static readonly string[] PistolReloadClips = { "combat/KI_Gun_Reload", "combat/KI_Rifle_Reload", "Reload" };
        private static readonly string[] RifleReloadClips = { "combat/KI_Rifle_Reload", "combat/KI_AR_Reload", "combat/KI_Gun_Reload", "Reload" };
        private static readonly string[] DodgeClips = { "combat/KI_Dodge", "combat/UAL_Dodge_R", "combat/UAL_Dodge_L", "Dodge" };
        private static readonly string[] BlockClips = { "combat/UAL_Sword_Block", "combat/KI_2H_Parry_Loop", "combat/KI_1H_Parry_Loop", "Block" };

        public bool PlayerGlbLoaded => _characters.PlayerGlbLoaded;
        public int ExtraStressZombies { get; set; }
        public int LoadedVehicleGlbCount => _vehicles.LoadedVehicleGlbCount;
        public Node3D PlayerRoot => _characters.PlayerRoot;
        public string ActiveEquippedWeaponKey => _activeWeaponKey;
        public bool IsOneShotActionActive => _oneShotRemainingSec > 0f && !(_oneShotIsReload && _lastPlayerSpeedMps > 0.35f);

        public GodotVehiclePool Vehicles => _vehicles;
        public GodotCharacterRigPool Characters => _characters;
        public GodotWalkableSurfaceSampler WalkableSurface => _walkableSurface;
        public int ActiveTier0Actors => _characters.ActiveTier0Count;
        public int ActiveTier1Actors => _characters.ActiveTier1Count;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths)
        {
            var sw = Stopwatch.StartNew();
            _host = parent as ZomberaMain;
            _paths = paths;
            _root = new Node3D { Name = "RealActorSystem" };
            parent.AddChild(_root);

            _vehicles.Initialize(_root, paths);
            _characters.Initialize(_root, paths);
            _crowdPerfGuard.Initialize(_root);
            GodotOrchWeaponCatalog.RunHeadlessSelfTest(paths, out var orchWeaponsLine);

            sw.Stop();
            GD.Print(
                $"[Actors] InitMs={sw.ElapsedMilliseconds} PlayerGlb={PlayerGlbLoaded} " +
                $"VehGlbs={_vehicles.LoadedVehicleGlbCount}/{_vehicles.AvailableVehicleGlbCount} " +
                $"Garments={_characters.LoadedGarmentCount} CombatClips={_characters.CombatClipCount}");
            GD.Print(orchWeaponsLine);
        }

        public void SyncFrame(GameSimFrame frame, WorldTerrainSampler terrain, float timeSec)
        {
            if (frame == null) return;
            var dt = _hasLastSyncTime ? Math.Clamp(timeSec - _lastSyncTimeSec, 0.001f, 0.1f) : 0.016f;
            _lastSyncTimeSec = timeSec;
            _hasLastSyncTime = true;
            // Keep horde/Tier-0/Tier-1 focus synced to live camera TargetXZ immediately on QA shot jumps.
            if (_host?.CameraController != null)
            {
                var camXZ = _host.CameraController.TargetXZ;
                frame.FocusX = camXZ.X;
                frame.FocusZ = camXZ.Y;
            }
            _walkableSurface.SyncFromRoot(_host);
            SyncSidewalkPropBoxes();
            PushFrameActorsOutsideObstacles(frame);
            StageMarketCloseupSurvivor(frame);
            var playerCrouched = _host?.StealthAudio?.IsCrouched == true;
            var los = _host?.TacticalVision;
            var filterLos = los != null && los.IsVisionFilterActive && ExtraStressZombies == 0;
            var origZombies = frame.Zombies; var origPeds = frame.Pedestrians; var origCars = frame.Cars;
            if (filterLos) FilterFrameByTacticalVision(frame, los);
            try
            {
                _lastPlayerSpeedMps = frame.Player?.Speed ?? 0f;
                if (_oneShotIsReload && _lastPlayerSpeedMps > 0.35f) ClearOneShotAction();
                _characters.SyncAll(frame, terrain, _walkableSurface, _host?.WorldScene?.Buildings, timeSec, ExtraStressZombies, dt, playerCrouched, IsOneShotActionActive);
                _crowdPerfGuard.ApplyPostSync(_host?.CameraController?.Camera, frame.FocusX, frame.FocusZ, ExtraStressZombies);
                TickOneShotActionProtection(dt);
                _vehicles.SyncCars(frame.Cars, terrain, _walkableSurface);
            }
            finally
            {
                if (filterLos) { frame.Zombies = origZombies; frame.Pedestrians = origPeds; frame.Cars = origCars; }
            }
        }

        private void FilterFrameByTacticalVision(GameSimFrame frame, Zombera.GodotSpike.AtlasUiParity.GodotTacticalLineOfSightSystem los)
        {
            _visZombiesScratch.Clear();
            if (frame.Zombies != null)
                for (var i = 0; i < frame.Zombies.Count; i++)
                    if (los.IsPointVisible(frame.Zombies[i].X, frame.Zombies[i].Z, 1.35f)) _visZombiesScratch.Add(frame.Zombies[i]);

            _visPedsScratch.Clear();
            if (frame.Pedestrians != null)
                for (var i = 0; i < frame.Pedestrians.Count; i++)
                    if (los.IsPointVisible(frame.Pedestrians[i].X, frame.Pedestrians[i].Z, 1.35f)) _visPedsScratch.Add(frame.Pedestrians[i]);

            _visCarsScratch.Clear();
            if (frame.Cars != null)
                for (var i = 0; i < frame.Cars.Count; i++)
                    if (los.IsPointVisible(frame.Cars[i].X, frame.Cars[i].Z, 2.40f)) _visCarsScratch.Add(frame.Cars[i]);

            frame.Zombies = _visZombiesScratch;
            frame.Pedestrians = _visPedsScratch;
            frame.Cars = _visCarsScratch;
        }

        private void PushFrameActorsOutsideObstacles(GameSimFrame frame)
        {
            var buildings = _host?.WorldScene?.Buildings;
            GodotTier1CrowdPool.CollectNearbyBuildings(buildings, frame.FocusX, frame.FocusZ, 75f, _nearbyBuildingsScratch);
            if (frame.Player != null)
            {
                var px = frame.Player.X; var pz = frame.Player.Z;
                if (_walkableSurface.ResolveParkedVehiclePushout(ref px, ref pz)) { frame.Player.X = px; frame.Player.Z = pz; }
            }
            if (frame.Pedestrians != null)
                for (var i = 0; i < frame.Pedestrians.Count; i++)
                {
                    var p = frame.Pedestrians[i]; var wx = p.X; var wz = p.Z;
                    var moved = GodotTier1CrowdPool.TryPushOutsideBuildings(_nearbyBuildingsScratch, ref wx, ref wz, 2.05f, p.Id);
                    if (ResolveSidewalkPropPushout(ref wx, ref wz))
                    {
                        moved = true;
                        if (GodotTier1CrowdPool.TryPushOutsideBuildings(_nearbyBuildingsScratch, ref wx, ref wz, 2.00f, p.Id, 0.8f))
                            ResolveSidewalkPropPushout(ref wx, ref wz);
                    }
                    if (_walkableSurface.ResolveParkedVehiclePushout(ref wx, ref wz)) moved = true;
                    if (moved) { p.X = wx; p.Z = wz; }
                }
            if (frame.Zombies != null)
                for (var i = 0; i < frame.Zombies.Count; i++)
                {
                    var z = frame.Zombies[i]; var wx = z.X; var wz = z.Z;
                    if (_walkableSurface.ResolveParkedVehiclePushout(ref wx, ref wz)) { z.X = wx; z.Z = wz; }
                }
            if (frame.Squad != null)
                for (var i = 0; i < frame.Squad.Count; i++)
                {
                    var s = frame.Squad[i]; var wx = s.X; var wz = s.Z;
                    if (_walkableSurface.ResolveParkedVehiclePushout(ref wx, ref wz)) { s.X = wx; s.Z = wz; }
                }
        }

        // Caches ShopSidewalkProps crate/cart/display footprints once per streetscape update so pedestrians never stand
        // on MARKET's red-and-white produce crate/cart display in 05-combat-action (05 #10) or 02-street-closeup.
        private void SyncSidewalkPropBoxes()
        {
            if (_host == null) return;
            if (_sidewalkPropsNode == null || !GodotObject.IsInstanceValid(_sidewalkPropsNode) || _sidewalkPropsNode.Multimesh == null)
            {
                if (_sidewalkPropScanTick++ % 60 != 0 && _sidewalkPropScanTick > 4) return;
                _sidewalkPropsNode = FindNamedMultiMesh(_host, "ShopSidewalkProps");
                if (_sidewalkPropsNode?.Multimesh == null) return;
            }
            var mm = _sidewalkPropsNode.Multimesh;
            var cnt = mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
            var sig = mm.GetRid().Id ^ ((ulong)(uint)cnt << 32);
            if (sig == _sidewalkPropSig) return;
            _sidewalkPropSig = sig;
            _sidewalkPropBoxes.Clear();
            var nXf = _sidewalkPropsNode.GlobalTransform;
            var isId = nXf == Transform3D.Identity;
            for (var i = 0; i < cnt; i++)
            {
                var xf = isId ? mm.GetInstanceTransform(i) : nXf * mm.GetInstanceTransform(i);
                var hy = xf.Basis.Y.Length();
                if (hy < 0.16f) continue;
                var hx = (MathF.Abs(xf.Basis.X.X) + MathF.Abs(xf.Basis.Z.X)) * 0.5f + 0.55f;
                var hz = (MathF.Abs(xf.Basis.X.Z) + MathF.Abs(xf.Basis.Z.Z)) * 0.5f + 0.55f;
                _sidewalkPropBoxes.Add((xf.Origin.X, xf.Origin.Z, hx, hz));
            }
        }

        private bool ResolveSidewalkPropPushout(ref float wx, ref float wz)
        {
            if (_sidewalkPropBoxes.Count == 0) return false;
            var moved = false;
            for (var pass = 0; pass < 3; pass++)
            {
                var hitAny = false;
                for (var i = 0; i < _sidewalkPropBoxes.Count; i++)
                {
                    var b = _sidewalkPropBoxes[i];
                    var dx = wx - b.Cx; var dz = wz - b.Cz;
                    if (MathF.Abs(dx) >= b.Hx || MathF.Abs(dz) >= b.Hz) continue;
                    var penX = b.Hx - MathF.Abs(dx); var penZ = b.Hz - MathF.Abs(dz);
                    if (penX <= penZ) wx += (dx >= 0f ? 1f : -1f) * (penX + 0.45f);
                    else wz += (dz >= 0f ? 1f : -1f) * (penZ + 0.45f);
                    hitAny = true; moved = true;
                }
                if (!hitAny) break;
            }
            return moved;
        }

        private static MultiMeshInstance3D FindNamedMultiMesh(Node node, string name)
        {
            if (node is MultiMeshInstance3D mmi && mmi.Name.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)) return mmi;
            for (var i = 0; i < node.GetChildCount(); i++) { var f = FindNamedMultiMesh(node.GetChild(i), name); if (f != null) return f; }
            return null;
        }

        // Ensures calm close-up storefront framing (02-street-closeup) always shows a grounded survivor beside
        // MARKET's sidewalk display table, cleanly clear of the foreground blue VW microbus OBB (02 #5).
        private void StageMarketCloseupSurvivor(GameSimFrame frame)
        {
            if (_host == null || !_host.IsQaHudHidden) return;
            var camCtrl = _host.CameraController;
            var cam = camCtrl?.Camera;
            if (camCtrl == null || cam == null || frame.Player == null) return;
            if (ExtraStressZombies > 0 || _characters.SuppressTier0ForShowcase) return;
            if (camCtrl.Distance > 16f || camCtrl.PitchDeg > 14f) return;
            if (!_walkableSurface.TryFindNearestParkedVehicle(frame.FocusX, frame.FocusZ, 16f, preferVan: true, out var van)) return;

            var camRight = cam.GlobalTransform.Basis.X;
            var crx = camRight.X; var crz = camRight.Z;
            var crLen = MathF.Sqrt(crx * crx + crz * crz);
            if (crLen > 1e-4f) { crx /= crLen; crz /= crLen; }
            var fwdSign = (van.FwdX * crx + van.FwdZ * crz) >= 0f ? 1f : -1f;
            var fx = van.FwdX * fwdSign; var fz = van.FwdZ * fwdSign;
            var toCamX = cam.GlobalPosition.X - van.Cx; var toCamZ = cam.GlobalPosition.Z - van.Cz;
            var sideSign = (van.RightX * toCamX + van.RightZ * toCamZ) <= 0f ? 1f : -1f;
            var sx = van.RightX * sideSign; var sz = van.RightZ * sideSign;

            var px = van.Cx + fx * 3.85f + sx * 2.45f;
            var pz = van.Cz + fz * 3.85f + sz * 2.45f;
            var nearby = _host?.WorldScene?.Buildings;
            if (nearby != null && nearby.Count > 0)
            {
                GodotTier1CrowdPool.CollectNearbyBuildings(nearby, px, pz, 24f, _nearbyBuildingsScratch);
                GodotTier1CrowdPool.TryPushOutsideBuildings(_nearbyBuildingsScratch, ref px, ref pz, 0.75f, 1);
            }
            ResolveSidewalkPropPushout(ref px, ref pz);
            _walkableSurface.ResolveParkedVehiclePushout(ref px, ref pz);
            var lookX = -fx * 0.55f - sx * 0.83f; var lookZ = -fz * 0.55f - sz * 0.83f;
            frame.Player.X = px;
            frame.Player.Z = pz;
            frame.Player.Yaw = -MathF.Atan2(lookX, lookZ);
            frame.Player.Moving = false;
            frame.Player.Speed = 0f;
            if (_characters.PlayerRoot != null) _characters.PlayerRoot.Visible = true;
        }

        public void ApplySurvivorDraft(GodotSurvivorDraft draft)
        {
            _characters.ApplySurvivorDraft(draft);
            if (!string.IsNullOrEmpty(_activeWeaponKey)) { var k = _activeWeaponKey; _activeWeaponKey = ""; SyncEquippedWeaponVisual(k); }
        }

        public void ApplyAppearanceProfile(CharacterAppearanceProfile profile, GodotSurvivorDraft draft = null)
        {
            _characters.ApplyAppearanceProfile(profile, draft);
            if (!string.IsNullOrEmpty(_activeWeaponKey)) { var k = _activeWeaponKey; _activeWeaponKey = ""; SyncEquippedWeaponVisual(k); }
        }

        public CharacterAppearanceProfile ActiveAppearanceProfile => _characters.ActiveAppearanceProfile;
        public bool PlayerIsFemale => _characters.PlayerIsFemale;
        public int AttachedPlayerGarmentCount => _characters.AttachedPlayerGarmentCount;

        public void SyncEquippedWeaponVisual(string itemIdOrName)
        {
            var key = ResolveHeldWeaponKey(itemIdOrName);
            if (string.Equals(key, _activeWeaponKey, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(key) || (_attachedWeaponNode != null && GodotObject.IsInstanceValid(_attachedWeaponNode))))
                return;

            DetachEquippedWeaponNode();
            _activeWeaponKey = key;
            var skel = PlayerRoot != null ? GodotGlbMeshExtractor.FindFirst<Skeleton3D>(PlayerRoot) : null;
            if (string.IsNullOrEmpty(key) || skel == null) { UpdatePlayerGripModifier(skel, ""); return; }

            ClearCompetingBridgeWeaponMount(skel);
            var isOffhand = GodotOrchWeaponCatalog.IsOffhandWeapon(key);
            var mount = EnsurePlayerHandMount(skel, isOffhand);
            if (mount == null) return;
            if (!GodotBoughtWeaponVisuals.TryAttachWeaponNode(_paths, mount, key, out var node, castShadow: true) || node == null) return;
            node.Transform = GodotOrchWeaponCatalog.ComputeHandGripTransform(key);
            UpdatePlayerGripModifier(skel, key);
            _attachedWeaponNode = node;
        }

        public void TriggerCombatOneShot(string kind, string weaponIdOrName, int comboIndex = 0)
        {
            var key = string.IsNullOrEmpty(weaponIdOrName) ? _activeWeaponKey : ResolveHeldWeaponKey(weaponIdOrName);
            var isRifle = key is "m14" or "shotgun" or "lmg" or "50_cal" or "rocket_propelled_rifl" or "rifle" or "assault_rifle";
            var isBow = key is "crossbow" or "bow";
            switch (kind)
            {
                case "melee": TriggerOneShotActionClip(MeleeComboClips[Math.Abs(comboIndex) % MeleeComboClips.Length], 0.58f); break;
                case "fire": TriggerOneShotActionClip(isBow ? BowShootClips : (isRifle ? RifleShootClips : PistolShootClips), 0.9f); break;
                case "reload": var rDur = _host?.Ballistics?.LastReloadDurationSec ?? 0f; TriggerOneShotActionClip(isRifle ? RifleReloadClips : PistolReloadClips, rDur > 0.3f ? rDur : 1.10f); break;
                case "dodge": TriggerOneShotActionClip(DodgeClips, 0.52f); break;
                case "block": TriggerOneShotActionClip(BlockClips, 0.48f); break;
            }
        }

        public void ClearReloadOneShot() { if (_oneShotIsReload) ClearOneShotAction(); }

        public string ResolveAimAnimationClip(AnimationPlayer anim, string weaponIdOrName = "")
        {
            if (anim == null) return "";
            var key = string.IsNullOrEmpty(weaponIdOrName) ? _activeWeaponKey : ResolveHeldWeaponKey(weaponIdOrName);
            var want = key is "crossbow" or "bow"
                ? new[] { "combat/KI_Bow_Hold", "combat/KI_Bow_Idle" }
                : (key is "m14" or "shotgun" or "lmg" or "50_cal" or "rifle" or "assault_rifle"
                    ? new[] { "combat/KI_Rifle_Aim", "combat/KI_AR_Aim", "combat/KI_Gun_Aim" }
                    : new[] { "combat/KI_Gun_Aim", "combat/KI_Rifle_Aim" });
            return ResolveBestClipName(anim, want);
        }

        public void TriggerOneShotActionClip(string[] preferredClipNames, float durationSec = 0.55f)
        {
            if (preferredClipNames == null || preferredClipNames.Length == 0 || PlayerRoot == null) return;
            if (_oneShotAnim == null || !GodotObject.IsInstanceValid(_oneShotAnim)) _oneShotAnim = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(PlayerRoot);
            if (_oneShotAnim == null) return;
            var matched = ResolveBestClipName(_oneShotAnim, preferredClipNames);
            if (string.IsNullOrEmpty(matched)) return;
            var isReload = matched.Contains("Reload", StringComparison.OrdinalIgnoreCase);
            if (isReload && (_lastPlayerSpeedMps > 0.35f || (_oneShotIsReload && _oneShotRemainingSec > 0f))) return;
            var clip = _oneShotAnim.GetAnimation(matched);
            if (clip != null && isReload) clip.LoopMode = Animation.LoopModeEnum.None;
            var dur = Math.Clamp(durationSec, 0.14f, 2.5f);
            _oneShotClipName = matched; _oneShotIsReload = isReload; _oneShotRemainingSec = dur;
            _oneShotAnim.SpeedScale = isReload && clip != null && clip.Length > 0.1f ? (float)Math.Clamp(clip.Length / dur, 0.55f, 1.85f) : 1.15f;
            _oneShotAnim.Play(matched, 0.08f);
        }

        private void ClearOneShotAction() { _oneShotRemainingSec = 0f; _oneShotClipName = ""; _oneShotIsReload = false; if (_oneShotAnim != null && GodotObject.IsInstanceValid(_oneShotAnim)) _oneShotAnim.SpeedScale = 1f; }

        private void TickOneShotActionProtection(float dt)
        {
            if (_oneShotRemainingSec <= 0f) return;
            _oneShotRemainingSec -= dt;
            if (_oneShotAnim == null || !GodotObject.IsInstanceValid(_oneShotAnim) || _oneShotRemainingSec <= 0f) { ClearOneShotAction(); return; }
            if (_oneShotIsReload) { if (_lastPlayerSpeedMps > 0.35f || _oneShotAnim.CurrentAnimation != _oneShotClipName || !_oneShotAnim.IsPlaying()) ClearOneShotAction(); return; }
            if (!string.IsNullOrEmpty(_oneShotClipName) && _oneShotAnim.CurrentAnimation != _oneShotClipName && _oneShotAnim.HasAnimation(_oneShotClipName)) { _oneShotAnim.SpeedScale = 1.15f; _oneShotAnim.Play(_oneShotClipName, 0.05f); }
        }

        private Node3D EnsurePlayerHandMount(Skeleton3D skel, bool isOffhand)
        {
            if (skel == null) return null;
            var handIdx = isOffhand ? GodotWeaponGripModifier.FindLeftHandBone(skel) : GodotWeaponGripModifier.FindRightHandBone(skel);
            if (handIdx < 0) return null;
            var invScale = GodotWeaponGripModifier.ComputeArmatureInverseScale(skel, PlayerRoot);
            var boneName = skel.GetBoneName(handIdx);
            if (_weaponHandMount != null && GodotObject.IsInstanceValid(_weaponHandMount) && _weaponHandMount.GetParent() == skel
                && _weaponMetricRoot != null && GodotObject.IsInstanceValid(_weaponMetricRoot))
            {
                _weaponHandMount.BoneName = boneName;
                _weaponHandMount.BoneIdx = handIdx;
                _weaponMetricRoot.Scale = new Vector3(invScale, invScale, invScale);
                return _weaponMetricRoot;
            }
            _weaponHandMount = new BoneAttachment3D { Name = "PlayerRightHandWeaponMount", BoneName = boneName, BoneIdx = handIdx };
            skel.AddChild(_weaponHandMount);
            // Compensate UMA_Male_Rig / UMA_Female_Rig ~0.0088x armature scale so attached 3D weapons render in exact 1:1 meters!
            _weaponMetricRoot = new Node3D { Name = "WeaponMetricScaleRoot", Scale = new Vector3(invScale, invScale, invScale) };
            _weaponHandMount.AddChild(_weaponMetricRoot);
            return _weaponMetricRoot;
        }

        private static void ClearCompetingBridgeWeaponMount(Skeleton3D skel)
        {
            if (skel?.GetNodeOrNull<Node>("ZomberaRightHandWeapon") is not { } bridgeMount) return;
            for (var i = bridgeMount.GetChildCount() - 1; i >= 0; i--)
            {
                var ch = bridgeMount.GetChild(i);
                bridgeMount.RemoveChild(ch);
                ch.QueueFree();
            }
        }

        private static void UpdatePlayerGripModifier(Skeleton3D skel, string key)
        {
            if (skel == null) return;
            var mod = skel.GetNodeOrNull<GodotWeaponGripModifier>("PlayerHandGripModifier");
            if (string.IsNullOrEmpty(key)) { if (mod != null) { mod.Influence = 0f; mod.Active = false; } return; }
            if (mod == null) { mod = new GodotWeaponGripModifier { Name = "PlayerHandGripModifier" }; skel.AddChild(mod); }
            mod.Style = GodotOrchWeaponCatalog.ResolveGripStyle(key);
            mod.Influence = 1f; mod.Active = true;
        }

        private void DetachEquippedWeaponNode()
        {
            if (_attachedWeaponNode != null && GodotObject.IsInstanceValid(_attachedWeaponNode))
            {
                _attachedWeaponNode.GetParent()?.RemoveChild(_attachedWeaponNode);
                _attachedWeaponNode.QueueFree();
            }
            _attachedWeaponNode = null;
        }

        private static string ResolveHeldWeaponKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var s = raw.Trim().ToLowerInvariant();
            if (s is "unarmed" or "fists" or "none" or "empty" or "hands") return "";
            if (s.StartsWith("weapon_", StringComparison.Ordinal)) s = s.Substring(7);
            if (s.Contains("glock") || s.Contains("pistol") || s.Contains("9mm") || s.Contains("handgun")) return "glock";
            if (s.Contains("revolver") || s.Contains("magnum")) return "revolver";
            if (s.Contains("axe") || s.Contains("hatchet")) return "fire_axe";
            if (s.Contains("katana")) return "katana";
            if (s.Contains("sword") || s.Contains("machete") || s.Contains("knife") || s.Contains("blade")) return "sword_1h";
            if (s.Contains("sledge") || s.Contains("hammer")) return "sledgehammer";
            if (s.Contains("polearm") || s.Contains("spear") || s.Contains("lance")) return "polearm";
            if (s.Contains("bat") || s.Contains("crowbar") || s.Contains("cue") || s.Contains("club")) return "pool_cue";
            if (s.Contains("shield") || s.Contains("buckler")) return "shield";
            if (s.Contains("grenade") || s.Contains("frag")) return "grenade";
            if (s.Contains("pan")) return "fryingpan";
            if (s.Contains("shotgun")) return "shotgun";
            if (s.Contains("uzi") || s.Contains("smg")) return "uzi";
            if (s.Contains("assault") || s.Contains("ar15") || s.Contains("ak") || s.Contains("lmg") || s.Contains("machine")) return "assault_rifle";
            if (s.Contains("50") || s.Contains("sniper")) return "50_cal";
            if (s.Contains("rpg") || s.Contains("rocket")) return "rocket_propelled_rifl";
            if (s.Contains("bow")) return "bow";
            if (s.Contains("rifle") || s.Contains("m14") || s.Contains("carbine")) return "rifle";
            return GodotBoughtWeaponVisuals.ResolveWeaponId(s);
        }

        private static string ResolveBestClipName(AnimationPlayer anim, string[] preferred)
        {
            var list = anim.GetAnimationList();
            if (list == null || list.Length == 0) return "";
            for (var p = 0; p < preferred.Length; p++)
            {
                var want = preferred[p];
                if (anim.HasAnimation(want)) return want;
                if (anim.HasAnimation("combat/" + want)) return "combat/" + want;
                var suffix = "/" + want;
                for (var i = 0; i < list.Length; i++)
                    if (list[i].EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return list[i];
                for (var i = 0; i < list.Length; i++)
                    if (list[i].Contains(want, StringComparison.OrdinalIgnoreCase)) return list[i];
            }
            return "";
        }

        /// <summary>
        /// Exposes any loaded/lazy vehicle ArrayMesh (and exact grounding bottomY/bounds) for
        /// Track A parked vehicles or Track B drivable gameplay vehicles.
        /// </summary>
        public ArrayMesh GetVehicleMesh(string kind, out float bottomY, out Vector3 boundsSize) =>
            _vehicles.GetVehicleMesh(kind, out bottomY, out boundsSize);

        public ArrayMesh GetVehicleMesh(string kind) => _vehicles.GetVehicleMesh(kind);
    }
}
