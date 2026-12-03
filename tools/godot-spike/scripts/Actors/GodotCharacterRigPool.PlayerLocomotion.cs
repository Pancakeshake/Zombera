// Places the simulated survivor, samples ground velocity and maintains the move-order marker.
using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterRigPool
    {
        private Vector2 _previousSimPosition;
        private bool _hasSimPosition;
        private float _simGaitSpeed, _sampleAge, _lastDisplacementSpeed;
        private GodotPlaytestController _footingController;
        internal GodotSurvivorGuardModifier PlayerGuard { get; private set; }

        private void BindPlayerGuard(AnimationPlayer animator)
        {
            PlayerGuard = null;
            if (_playerSkeleton == null || animator == null) return;
            PlayerGuard = new GodotSurvivorGuardModifier { Name = "SurvivorGuard" };
            _playerSkeleton.AddChild(PlayerGuard);
            _playerSkeleton.MoveChild(PlayerGuard, 0);
        }

        internal static readonly Vector3 ProceduralCrouchScale = new(1.03f, 0.78f, 1.03f);

        internal void SetFootingController(GodotPlaytestController controller)
        {
            _footingController = controller;
            RefreshPlayerFooting();
        }

        private void RefreshPlayerFooting()
        {
            if (_footingController == null || _playerSkeleton == null) return;
            var footing = _playerSkeleton.GetNodeOrNull<GodotSurvivorFooting>("SurvivorFooting");
            if (footing == null)
            {
                footing = new GodotSurvivorFooting { Name = "SurvivorFooting" };
                _playerSkeleton.AddChild(footing);
            }
            footing.SetController(_footingController);
            string shoe = null;
            foreach (var garment in _playerGarments)
            {
                var name = garment.Name.ToString();
                if (!name.StartsWith("G_Feet_", StringComparison.OrdinalIgnoreCase)) continue;
                shoe = name;
                break;
            }
            footing.Bind(_playerSkeleton, _playerRoot, _playerIsFemale, shoe);
        }

        private void SyncPlayer(GameSimPlayerDto player, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface,
            float dt, bool crouched, bool oneShot, bool gameplayOwnsPose)
        {
            if (player == null || _playerRoot == null) return;
            var y = SampleWalkableY(terrain, surface, player.X, player.Z, player.Y);
            if (gameplayOwnsPose)
            {
                _hasSimPosition = false;
            }
            else
            {
                var speed = SampleSimGaitSpeed(player, dt);
                var fallback = !oneShot && PlayerLocomotion.Play(speed, crouched, actorScale: _playerScale.Z);
                _playerRoot.GlobalPosition = new Vector3(player.X, y, player.Z);
                _playerRoot.Rotation = new Vector3(fallback ? Mathf.DegToRad(15f) : 0f, -player.Yaw, 0f);
                _playerRoot.Scale = fallback ? _playerScale * ProceduralCrouchScale : _playerScale;
            }
            if (_targetRing == null) return;
            _targetRing.Visible = player.Moving && player.TargetX.HasValue && player.TargetZ.HasValue;
            if (_targetRing.Visible)
                _targetRing.GlobalPosition = new Vector3(player.TargetX.Value,
                    SampleWalkableY(terrain, surface, player.TargetX.Value, player.TargetZ.Value, y) + 0.12f, player.TargetZ.Value);
        }

        private float SampleSimGaitSpeed(GameSimPlayerDto player, float dt)
        {
            var position = new Vector2(player.X, player.Z);
            var distance = _previousSimPosition.DistanceTo(position);
            if (!_hasSimPosition || distance > 6f)
            {
                _simGaitSpeed = player.Moving ? player.Speed : 0f;
                _lastDisplacementSpeed = 0f;
                _sampleAge = 0f;
                _hasSimPosition = true;
                _previousSimPosition = position;
                return _simGaitSpeed;
            }
            // A sim snapshot can span several render frames. Use the time between changed positions.
            _sampleAge += dt;
            if (distance > 0f && _sampleAge > 0f)
            {
                _lastDisplacementSpeed = distance / _sampleAge;
                _sampleAge = 0f;
            }
            var speed = _sampleAge <= 0.10f ? _lastDisplacementSpeed : 0f;
            if (player.Moving && player.Speed > 0.05f) speed = player.Speed;
            _simGaitSpeed = Mathf.Lerp(_simGaitSpeed, speed, 1f - MathF.Exp(-16f * dt));
            _previousSimPosition = position;
            return _simGaitSpeed;
        }
    }
}
