// Presents one dressed duelist at the authored pose selected by CombatArenaSim.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotNpcDuelFighter
    {
        private static readonly string[] ShieldOutfit =
            { "G_Chest_Swat_Armour", "G_Legs_Swat_Pants", "G_Feet_Swat_Boots", "G_Hands_Swat_Gloves" };
        private static readonly string[] PoleOutfit =
            { "G_Chest_Denim_Jacket", "G_Legs_Police_Pants", "G_Feet_Camo_boots", "G_Helmet_Camo_Hat", "G_Hands_Swat_Gloves" };
        private static readonly string[] ZombieOutfit =
            { "G_Chest_Button_Up_Shirt", "G_Legs_Denim_Shorts", "G_Feet_Black_Canvas_Shoes" };
        private readonly AnimationPlayer _animator;
        private readonly Skeleton3D _skeleton;
        private readonly int _chest, _head;
        private readonly int _hips, _leftHand, _rightHand;
        private readonly Marker3D _bladeTip;
        private readonly GodotNpcPolearmGrip _polearm;
        private GodotNpcSpearReach _spearReach;
        private GodotNpcSwordReach _swordReach;
        private GodotNpcSwordParryGuard _swordGuard;
        private GodotNpcTorsoHitReaction _torsoHit;
        private GodotNpcZombieShieldReaction _zombieBlock;
        private GodotNpcImpactTransition _impactTransition;
        private GodotNpcRecoveryStep _recoveryStep;
        private GodotNpcShieldBash _bashReach;
        private GodotNpcBashStep _bashStep;
        private float _bashStride;
        private GodotNpcBashDeflection _bashDeflection;
        private GodotNpcShieldBash _pressingBash;
        private float _pressDistance;
        private int _bashSwing = -1;
        private (int Swing, GodotNpcDuelFighter Target, Vector3 Point, double Time)? _pendingBash;
        private double _bashStart, _bashArrival, _bashRecover;
        private bool _bashReturning, _bashPressure;
        private GodotNpcTorsoContact _torsoContact;
        private readonly Dictionary<string, StringName> _clips = new(StringComparer.Ordinal);
        private readonly string _guard;
        private string _requested, _gaitClip;
        private double _length, _time;
        private bool _finishing, _finishAction;
        private bool _backpedaling;
        private float _gaitOffset;

        internal Node3D Root { get; }
        internal float ClipProgress => _length > 0.0 ? (float)(_time / _length) : 0f;
        internal bool CarryingImpactPose => _impactTransition?.Active == true;
        internal double StaggerTurnUntil = double.NegativeInfinity;
        internal Marker3D Muzzle { get; }
        internal GodotNpcKickAim KickAim { get; private set; }
        internal Vector3 HeadPosition => _head >= 0
            ? _skeleton.ToGlobal(_skeleton.GetBoneGlobalPose(_head).Origin) : ChestFrame.Origin;
        internal Vector3 HipPosition => CameraBonePosition(_hips);
        internal Vector3 ShieldHandPosition => CameraBonePosition(_leftHand);
        internal Vector3 WeaponHandPosition => CameraBonePosition(_rightHand);
        internal Vector3 CameraBladeEnd => _swordReach?.EdgeWorld ?? _bladeTip?.GlobalPosition ?? WeaponHandPosition;
        internal Vector3 CameraShieldNormal => _swordGuard?.FaceNormalWorld ?? Vector3.Zero;
        internal Vector3 CameraShieldPoint => _swordGuard?.FacePointWorld ?? ShieldHandPosition;
        private Vector3 CameraBonePosition(int bone) =>
            bone >= 0 ? _skeleton.ToGlobal(_skeleton.GetBoneGlobalPose(bone).Origin) : ChestFrame.Origin;
        internal GodotNpcSpearReach SpearReach => _polearm == null ? null : _spearReach ??= GodotNpcSpearReach.Bind(_skeleton);
        internal GodotNpcSwordReach SwordReach => _swordReach ??= GodotNpcSwordReach.Bind(_skeleton);
        internal GodotNpcSwordParryGuard SwordGuard => _swordGuard ??= GodotNpcSwordParryGuard.Bind(Root);
        internal Transform3D ChestFrame => _chest >= 0
            ? _skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(_chest) : Root.GlobalTransform;

        private GodotNpcDuelFighter(Node3D root, Skeleton3D skeleton, AnimationPlayer animator, CombatWeaponKind weapon, GodotNpcPolearmGrip polearm)
        {
            Root = root;
            _skeleton = skeleton;
            _chest = skeleton.FindBone("Spine1");
            _head = skeleton.FindBone("Head");
            _hips = skeleton.FindBone("Hips");
            _leftHand = skeleton.FindBone("LeftHand");
            _rightHand = skeleton.FindBone("RightHand");
            if (weapon is CombatWeaponKind.Katana or CombatWeaponKind.SwordAndShield)
                _bladeTip = skeleton.GetNodeOrNull<Marker3D>("ZomberaRightHandWeapon/WeaponMetricScaleRoot/WeaponGripHolder/BladeTipSocket");
            _animator = animator;
            _polearm = polearm;
            if (weapon == CombatWeaponKind.Rifle)
                Muzzle = root.FindChild("MuzzleSocket", true, false) as Marker3D;
            _animator.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
            _animator.SpeedScale = 1f;
            _guard = WeaponCombatCatalog.For(weapon).BlockClip;
            foreach (var name in _animator.GetAnimationList())
            {
                var full = name.ToString();
                if (full.StartsWith("combat/", StringComparison.Ordinal)) _clips[full.Substring(7)] = name;
                else if (full.StartsWith("zcombat/", StringComparison.Ordinal)) _clips[full.Substring(8)] = name;
                else if (!full.Contains('/')) _clips[full] = name;
            }
        }

        internal static GodotNpcDuelFighter Create(Node3D arena, GodotRealActorSystem actors, ZomberaAssetPaths paths,
            ArenaFighterState state, Func<float, float, float> sampleGround = null)
        {
            if (arena == null || actors?.Characters == null || state == null || string.IsNullOrEmpty(paths?.CombatAssetsDir)) return null;
            var zombie = state.Faction == CombatFaction.Zombie;
            var survivor = state.Faction == CombatFaction.Survivor;
            var outfit = zombie ? ZombieOutfit : (survivor ? ShieldOutfit : PoleOutfit);
            var female = string.Equals(state.Sex, "female", StringComparison.OrdinalIgnoreCase);
            var rig = actors.Characters.InstantiateDressedShowcaseRig(outfit, zombie, null, out var anim, female);
            if (rig == null) return null;
            var skeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(rig);
            if (anim == null || skeleton == null) { rig.Free(); return null; }

            var root = new Node3D { Name = state.Name };
            root.SetMeta("fighter_id", state.Id);
            root.SetMeta("faction", state.Faction.ToString());
            root.SetMeta("weapon", state.Weapon.ToString());
            root.AddChild(rig);
            arena.AddChild(root);
            if (!Equip(skeleton, paths.CombatAssetsDir, state.Weapon, out var polearm)) { root.Free(); return null; }
            var fighter = new GodotNpcDuelFighter(root, skeleton, anim, state.Weapon, polearm);
            if (polearm != null) fighter.KickAim = new GodotNpcKickAim(skeleton, female);
            if (state.Weapon == CombatWeaponKind.SwordAndShield && sampleGround != null)
                fighter._bashStep = new GodotNpcBashStep(skeleton, root, female, outfit[2], sampleGround);
            if (zombie && sampleGround != null)
                fighter._recoveryStep = new GodotNpcRecoveryStep(skeleton, root, female, ZombieOutfit[2], sampleGround);
            fighter.Present(state, 0.0);
            return fighter;
        }

        internal void PresentRecoveryStep(ArenaFighterState state, bool finished, double dt, double time)
        {
            if (state.Phase == MeleePhase.Dead)
            {
                // The death clip keeps advancing while the spectator holds the round result.
                _recoveryStep?.ApplyFall(dt, time);
                return;
            }
            bool planting = !finished && !double.IsNegativeInfinity(StaggerTurnUntil) &&
                state.Phase is MeleePhase.Ready or MeleePhase.Windup;
            var staggering = !finished && state.Phase is MeleePhase.StaggerLight or MeleePhase.StaggerHeavy;
            bool upright = !finished && state.IsAlive && state.Phase is
                MeleePhase.Ready or MeleePhase.Windup or MeleePhase.Release or MeleePhase.Recovery
                or MeleePhase.StaggerLight or MeleePhase.StaggerHeavy;
            _recoveryStep?.Apply(planting, dt, staggering, time, upright);
        }

        private static bool Equip(Skeleton3D skeleton, string assetsDir, CombatWeaponKind weapon, out GodotNpcPolearmGrip polearm)
        {
            var dir = Path.Combine(assetsDir, "weapons");
            polearm = null;
            if (weapon is CombatWeaponKind.ZombieClaw or CombatWeaponKind.ZombieLunge) return true;
            if (weapon == CombatWeaponKind.Katana) return Attach("katana", GripStyle.TwoHandBlade) != null;
            if (weapon == CombatWeaponKind.Rifle) return Attach("rifle", GripStyle.Rifle) != null;
            if (weapon == CombatWeaponKind.Polearm)
            {
                var mount = Attach("polearm", GripStyle.Polearm);
                if (mount != null) polearm = GodotNpcPolearmGrip.Bind(skeleton, mount);
                return mount != null;
            }
            if (weapon != CombatWeaponKind.SwordAndShield ||
                Attach("sword_1h", GripStyle.OneHandBlade) == null || Attach("shield", GripStyle.Shield) == null) return false;
            // The standard mount now curls the left hand for the shield. Keep the sword's right-hand grip too.
            skeleton.AddChild(new GodotWeaponGripModifier { Name = "DuelSwordGrip", Style = GripStyle.OneHandBlade });
            return true;

            BoneAttachment3D Attach(string key, GripStyle style)
            {
                var path = Path.Combine(dir, key + ".glb");
                return File.Exists(path) ? GodotWeaponGripModifier.AttachWeaponToSkeleton(skeleton, path, style) : null;
            }
        }

        internal void Present(ArenaFighterState state, double dt) => Present(state, dt, state.ClipNormTime);

        internal bool TryResolveTorsoContact(Vector3 from, Vector3 simPoint, out Vector3 result)
        {
            result = simPoint;
            _torsoContact ??= GodotNpcTorsoContact.Bind(_skeleton);
            return _torsoContact != null && _torsoContact.TryResolve(from, simPoint, out result);
        }

        internal void BeginTorsoHit(Vector3 incoming, double time, long tick)
        {
            CancelZombieBlock();
            _torsoHit ??= new GodotNpcTorsoHitReaction(_skeleton);
            _torsoHit.Capture(incoming, time, tick);
            _impactTransition?.Cancel();
        }

        internal float TorsoFrontOffset(Vector3 point, Vector3 inward) => _torsoContact?.FrontOffset(point, inward) ?? 0f;

        internal void BeginZombieBlock(double time, long tick)
        {
            _zombieBlock ??= new GodotNpcZombieShieldReaction(_skeleton, _animator);
            _zombieBlock.Capture(time, tick);
        }

        internal void CancelZombieBlock() => _zombieBlock?.Cancel();

        internal void CarryPoseIntoImpact(double time, bool restart = false, double duration = GodotNpcImpactTransition.Duration)
        {
            _impactTransition ??= new GodotNpcImpactTransition(_skeleton);
            _impactTransition.Capture(time, restart, duration);
            _recoveryStep?.HandOffProjectileStep();
        }

        internal void BeginProjectileStep(double time, bool directionalChestHit)
        {
            if (!directionalChestHit)
                CarryPoseIntoImpact(time, restart: true, duration: 0.14);
            _recoveryStep?.BeginProjectileStep(time);
        }

        internal void Present(ArenaFighterState state, double dt, float normTime, double time = double.PositiveInfinity)
        {
            _finishing = false;
            var sample = GaitTime(state, normTime);
            Select(state.ActiveClip);
            Sample(Math.Clamp(sample, 0f, 1f) * _length, dt, state, time);
        }

        private float GaitTime(ArenaFighterState state, float phase)
        {
            if (state.Phase != MeleePhase.Ready || state.ActiveClip is not ("Walk" or "Jog"))
            {
                _gaitClip = null;
                return phase;
            }
            var sameGait = _gaitClip == state.ActiveClip;
            _gaitClip = state.ActiveClip;
            var velocity = new Vector2(state.Vel.x, state.Vel.z);
            var yaw = Mathf.DegToRad(state.YawDeg);
            var forwardSpeed = velocity.Dot(new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw)));
            // Keep the planted leg when reversing direction within a stride or circling sideways.
            var threshold = 0.35f * velocity.Length();
            var reverse = forwardSpeed < -threshold || (sameGait && _backpedaling && forwardSpeed <= threshold);
            var signedPhase = reverse ? -phase : phase;
            if (!sameGait) _gaitOffset = 0f;
            else if (reverse != _backpedaling && _length > 0.0)
                _gaitOffset = (float)(_time / _length) - signedPhase;
            _backpedaling = reverse;
            return Mathf.PosMod(signedPhase + _gaitOffset, 1f);
        }

        internal void PresentFinish(ArenaFighterState state, double dt)
        {
            if (!_finishing)
            {
                Present(state, 0.0);
                _finishing = true;
                _finishAction = state.IsAlive && state.Phase is not (MeleePhase.Ready or MeleePhase.Guard);
            }
            var elapsed = Math.Max(0.0, dt);
            if (!state.IsAlive || _finishAction)
            {
                if (_time < _length) Sample(Math.Min(_time + elapsed, _length), elapsed);
                if (_time >= _length) _finishAction = false;
                return;
            }
            Select(_guard);
            if (_length > 0.0) Sample((_time + elapsed) % _length, elapsed);
        }

        private void Select(string requested)
        {
            if (_requested == requested && _length > 0.0) return;
            if (string.IsNullOrEmpty(requested) || !_clips.TryGetValue(requested, out var name))
            {
                GD.PushWarning($"Duel fighter {Root.Name} has no animation for '{requested}'.");
                if (!_clips.TryGetValue("Idle", out name)) return;
            }
            _animator.Play(name, _length > 0.0 && _impactTransition?.Active != true ? 0.065 : 0.0, 0f);
            _requested = requested;
            _length = _animator.GetAnimation(name).Length;
            _time = 0.0;
        }

        private void Sample(double seconds, double dt, ArenaFighterState state = null, double time = double.PositiveInfinity)
        {
            if (_length <= 0.0) return;
            _bashStep?.Restore();
            _bashDeflection?.Restore();
            _bashReach?.Restore();
            _recoveryStep?.Restore();
            KickAim?.Restore();
            _spearReach?.Restore();
            _swordReach?.Restore();
            _swordGuard?.Restore();
            _impactTransition?.Restore();
            _zombieBlock?.Restore();
            _torsoHit?.Restore();
            _time = seconds;
            // A zero per-clip speed leaves the sim in charge of pose time. Advance still ticks the crossfade.
            _animator.Seek(seconds);
            _animator.Advance(Math.Max(0.0, dt));
            _torsoHit?.Apply(state, time);
            _zombieBlock?.Apply(state, time);
            _impactTransition?.Apply(time, dt);
            _polearm?.Apply(_requested, Math.Max(0.0, dt));
        }
    }
}
