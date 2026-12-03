// Routes measured player travel and jump landings to the walkable surface under a shoe.
using System;
using Godot;
using Zombera.GodotSpike.WeatherWater;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private readonly GodotFootContactVfx _footContacts = new();
        private FootContactCadence _contactCadence;
        private bool _contactInitialized, _contactSession, _rightFootNext;
        internal GodotSurvivorFooting FootingForEffects { private get; set; }
        internal bool ReplacesWadingRipples => _contactInitialized && _contactSession;

        private void ResetFootContacts()
        {
            if (_contactSession) _footContacts.Clear();
            _contactSession = _rightFootNext = false;
            _contactCadence = default;
        }

        private void UpdateFootContacts(float dt)
        {
            if (!OwnsPlayerPose || _main == null || _scene?.Terrain == null || dt <= 0f) { ResetFootContacts(); return; }
            if (_main.IsSimulationPaused || _crimsonUi.IsTacticalPaused) { _contactCadence = default; return; }
            if (!_contactInitialized) { _footContacts.Initialize(_main); _contactInitialized = true; }
            _contactSession = true;
            _footContacts.Tick(dt);
            if (_isVaulting || _interactContext.IsWindowClimbActive || _main.HorseRiding?.IsMounted == true ||
                _cachedPlaytest?.WorldMeta?.MountedHorse == true || _main.WeatherWater?.AnyBoarded == true ||
                _main.WeatherWater?.Immersion == ImmersionState.Swimming)
            { _contactCadence = default; return; }

            var scale = (_actors as GodotRealActorSystem)?.Characters.PlayerBaseScale.Z ?? 1f;
            if (!_contactCadence.Advance(_directPosXZ, dt, _playerJumpOffsetY, _directMoving, scale, out var strength, out var landing)) return;
            var facing = new Vector3(Mathf.Sin(_directVisualYaw), 0f, Mathf.Cos(_directVisualYaw));
            if (!TryPlaceFoot(facing, scale, landing, out var sole, out var usedRight)) return;
            _rightFootNext = !usedRight;
            _contactCadence.Accept();
            var direction = _contactCadence.Direction;
            if (direction.IsZeroApprox()) direction = facing;
            if (!ResolveFootContact(ref sole, out var surface, out var inlandWater)) return;
            if (surface != FootContactSurface.ShallowWater && _main.CurrentWeather == WeatherPreset.Overcast) strength *= 0.72f;
            _footContacts.Emit(sole, direction, surface, strength, inlandWater);
        }

        private bool TryPlaceFoot(Vector3 facing, float scale, bool landing, out Vector3 sole, out bool right)
        {
            right = _rightFootNext;
            var rig = FootingForEffects;
            if (rig != null && GodotObject.IsInstanceValid(rig) && rig.TryGetSoleForEffects(!right, out var preferred))
            {
                sole = GroundFoot(preferred, out var clearance);
                if (clearance <= 0.095f * scale && !landing) return true;
                if (!rig.TryGetSoleForEffects(right, out var alternate)) return landing;
                var other = GroundFoot(alternate, out var otherClearance);
                if (otherClearance < clearance && (landing || _contactCadence.Overdue))
                { sole = other; right = !right; clearance = otherClearance; }
                return landing || clearance <= 0.095f * scale;
            }

            // First-person hides the full-body rig. Keep the alternating feet relative to the survivor's facing.
            var lateral = new Vector3(facing.Z, 0f, -facing.X) * ((right ? 0.12f : -0.12f) * scale);
            var foot = new Vector3(_directPosXZ.X, 0f, _directPosXZ.Y) + lateral;
            sole = GroundFoot(foot, out _);
            return true;
        }

        private Vector3 GroundFoot(Vector3 foot, out float clearance)
        {
            var ground = SampleWalkableGroundY(foot.X, foot.Z);
            clearance = foot.Y - ground;
            return new Vector3(foot.X, ground, foot.Z);
        }

        private bool ResolveFootContact(ref Vector3 sole, out FootContactSurface surface, out bool inlandWater)
        {
            surface = default;
            inlandWater = false;
            if (_main?.Subsystems?.WorldBuilder is not ZomberaSceneBuilder world) return false;
            var x = sole.X; var z = sole.Z;
            if (_main.EnterableBuildings?.TryGetActiveBuildingFloorY(x, z, out _) == true ||
                _main.Subsystems.InteriorSystem is GodotInteriorDresser dresser && dresser.TryGetActiveInteriorFloorY(x, z, out _)) return false;
            var water = world.TrySampleWaterSurface(x, z, out var waterY, out inlandWater);
            var depth = water ? waterY - sole.Y : 0f;
            var support = (_actors as GodotRealActorSystem)?.WalkableSurface;
            var paved = support?.IsPavedFootSupport(x, z, sole.Y) == true;
            var earth = GodotFootstepAcoustics.ClassifyDrySurface(_scene, x, z);
            var result = ClassifyFootSurface(depth, paved, earth, _main.CurrentWeather);
            if (result == null) return false;
            surface = result.Value;
            if (surface == FootContactSurface.ShallowWater) sole.Y = waterY;
            return true;
        }

        private static FootContactSurface? ClassifyFootSurface(float depth, bool paved, FootstepSurface terrain, WeatherPreset weather)
        {
            if (depth > 0.55f) return null;
            if (depth >= 0.015f) return FootContactSurface.ShallowWater;
            if (paved || weather == WeatherPreset.Storm) return null;
            return terrain switch
            {
                FootstepSurface.GrassDirt => FootContactSurface.Dirt,
                FootstepSurface.Gravel => FootContactSurface.Gravel,
                _ => null
            };
        }

        private struct FootContactCadence
        {
            private Vector2 _previous;
            private float _distance, _peak, _stride;
            private bool _started;
            internal Vector3 Direction { get; private set; }
            internal bool Overdue => _distance > _stride * 1.35f;

            internal bool Advance(Vector2 pos, float dt, float jumpHeight, bool moving, float scale, out float strength, out bool landing)
            {
                strength = 0f; landing = false;
                var travel = pos - _previous;
                _previous = pos;
                var distance = travel.Length();
                var step = MathF.Min(dt, 0.1f);
                if (!_started || !float.IsFinite(dt) || step <= 0f || distance > 0.06f + 10.5f * step)
                { _started = true; _peak = _distance = 0f; Direction = Vector3.Zero; return false; }
                if (distance > 0.0001f) Direction = new Vector3(travel.X, 0f, travel.Y) / distance;
                if (jumpHeight > 0f) { _peak = MathF.Max(_peak, jumpHeight); _distance = 0f; return false; }
                if (_peak >= 0.14f)
                {
                    strength = Mathf.Clamp(0.83f + _peak * 0.15f, 0.85f, 1f);
                    _peak = _distance = 0f; landing = true; return true;
                }
                _peak = 0f;
                if (!moving || distance < 0.0001f) { _distance = 0f; return false; }
                var speed = distance / step;
                _stride = Mathf.Lerp(0.75f, 1.90f, Mathf.Clamp(speed / DirectSprintSpeedMps, 0f, 1f)) * scale;
                _distance += distance;
                strength = Mathf.Lerp(0.24f, 0.74f, Mathf.Clamp((speed - DirectWalkSpeedMps) / (DirectSprintSpeedMps - DirectWalkSpeedMps), 0f, 1f));
                return _distance >= _stride;
            }

            internal void Accept() => _distance = MathF.Max(0f, MathF.Min(_distance - _stride, _stride * 0.25f));
        }
    }
}
