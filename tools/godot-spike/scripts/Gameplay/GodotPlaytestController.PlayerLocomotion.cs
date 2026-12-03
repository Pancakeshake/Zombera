// Presents the collision-resolved player pose during on-foot control.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private readonly GodotSurvivorLocomotion _fallbackLocomotion = new();
        private Node3D _fallbackRoot;
        private AnimationPlayer _aimRig;
        private string _aimWeapon, _aimClip;

        internal bool CanPlantSurvivorFeet => OwnsPlayerPose && _scene?.Terrain != null && !_isVaulting &&
            _playerJumpOffsetY <= 0f && _playerVertVel <= 0f && !_interactContext.IsWindowClimbActive &&
            _main?.HorseRiding?.IsMounted != true && _main?.WeatherWater?.AnyBoarded != true &&
            _main?.WeatherWater?.Immersion != WeatherWater.ImmersionState.Swimming &&
            (_actors as GodotRealActorSystem)?.IsOneShotActionActive != true;

        internal float SampleFootSupportHeight(float x, float z) => SampleWalkableGroundY(x, z);

        private void ApplyDirectPlayerRig(float groundY, float pitch)
        {
            var root = _actors?.PlayerRoot;
            if (root == null) return;
            var realActors = _actors as GodotRealActorSystem;
            var scale = realActors?.Characters.PlayerBaseScale ?? Vector3.One;
            var crouched = _main?.StealthAudio?.IsCrouched == true;
            var locomotion = realActors?.Characters.PlayerLocomotion ?? FallbackLocomotion(root);
            var procedural = false;
            if (realActors?.IsOneShotActionActive != true)
            {
                var aim = !crouched && !_directMoving ? StationaryAimClip(realActors, locomotion.Animator) : null;
                procedural = locomotion.Play(_directSpeedMps, crouched, aim, scale.Z, _directGaitSpeedMps) && !_isVaulting;
            }
            root.GlobalPosition = new Vector3(_directPosXZ.X, groundY, _directPosXZ.Y);
            root.Rotation = new Vector3(pitch + (procedural ? Mathf.DegToRad(15f) : 0f), _directVisualYaw, 0f);
            root.Scale = procedural ? scale * GodotCharacterRigPool.ProceduralCrouchScale : scale;
        }

        private string StationaryAimClip(GodotRealActorSystem actors, AnimationPlayer animator)
        {
            if (!_isAimingRmb || _isMeleeWeaponEquipped || actors == null || animator == null) return null;
            if (_aimRig != animator || _aimWeapon != actors.ActiveEquippedWeaponKey)
            {
                _aimRig = animator;
                _aimWeapon = actors.ActiveEquippedWeaponKey;
                _aimClip = actors.ResolveAimAnimationClip(animator);
            }
            return string.IsNullOrEmpty(_aimClip) ? null : _aimClip;
        }

        private GodotSurvivorLocomotion FallbackLocomotion(Node3D root)
        {
            if (_fallbackRoot != root)
            {
                _fallbackRoot = root;
                _fallbackLocomotion.Bind(GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(root));
            }
            return _fallbackLocomotion;
        }
    }
}
