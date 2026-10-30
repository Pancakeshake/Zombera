// Scope: four-wheel ground sampling and the smoothed contact-plane pose that keeps the body on the road.
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        private const float ContactInset = 0.8f;
        private const float GroundingMoveSpeed = 0.1f;

        private void SnapGrounding()
        {
            var target = SampleGroundingTarget();
            TrafficCarGrounding.Snap(ref _grounding, in target);
            WritePose();
        }

        private void TickGrounding(float dt)
        {
            if (_state.Speed < GroundingMoveSpeed) return;

            _groundingTimer -= dt;
            if (_groundingTimer > 0f) return;

            _groundingTimer = GroundingIntervalSeconds;
            var target = SampleGroundingTarget();
            TrafficCarGrounding.Smooth(
                ref _grounding,
                in target,
                GroundingIntervalSeconds,
                TrafficCarGrounding.DefaultSmoothingSeconds);
        }

        private TrafficCarGrounding.Target SampleGroundingTarget()
        {
            var sin = Mathf.Sin(_state.Yaw);
            var cos = Mathf.Cos(_state.Yaw);
            var front = _footprint.HalfLength * ContactInset;
            var side = _footprint.HalfWidth * ContactInset;

            var frontLeft = SampleGround(front, -side, sin, cos);
            var frontRight = SampleGround(front, side, sin, cos);
            var rearLeft = SampleGround(-front, -side, sin, cos);
            var rearRight = SampleGround(-front, side, sin, cos);

            return TrafficCarGrounding.FromContacts(
                frontLeft,
                frontRight,
                rearLeft,
                rearRight,
                front * 2f,
                side * 2f);
        }

        private float SampleGround(float forward, float right, float sin, float cos)
        {
            var x = _state.X + (sin * forward) + (cos * right);
            var z = _state.Z + (cos * forward) - (sin * right);
            var fallbackY = _grounding.Initialized ? _grounding.Y : transform.position.y;
            return CityTerrainFootprintFlattener.SampleGroundHeight(new Vector2(x, z), null, fallbackY);
        }
    }
}
