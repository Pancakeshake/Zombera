// Holds the weight-bearing forefoot in world space until the authored leg swings through.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSurvivorFooting
    {
        private FootPlant _leftPlant, _rightPlant;
        private Vector3 _previousRoot;
        private bool _hasRoot, _moving;

        internal void ResetPlants()
        {
            _leftPlant = _rightPlant = default;
            _hasRoot = _moving = false;
        }

        private void TrackRoot(Vector3 root, float scale, float dt)
        {
            var travel = root - _previousRoot;
            var moving = _hasRoot && new Vector2(travel.X, travel.Z).Length() > 0.22f * scale * dt;
            if (!_hasRoot || travel.Length() > (0.10f + 10f * dt) * scale || moving != _moving)
                _leftPlant = _rightPlant = default;
            _previousRoot = root;
            _moving = moving;
            _hasRoot = true;
        }

        private struct FootPlant
        {
            private const float StepDuration = 0.18f;
            private Vector2 _anchor, _previousOffset;
            private float _stepTime, _lastForward;
            private bool _held, _hasForward;
            internal bool Stepping { get; private set; }

            internal Vector3 ProbeOffset(Vector3 ball, float maxOffset)
            {
                if (!_held) return Vector3.Zero;
                var offset = (_anchor - new Vector2(ball.X, ball.Z)).LimitLength(maxOffset);
                return new Vector3(offset.X, 0f, offset.Y);
            }

            internal float Contact(float clearance, float ballAboveSole, float forward, float dt)
            {
                var forwardSpeed = _hasForward ? (forward - _lastForward) / dt : 0f;
                _lastForward = forward;
                _hasForward = true;
                // A walking toe can pass close to the ground while already swinging forward.
                return (1f - Mathf.SmoothStep(0.025f, 0.085f, clearance)) *
                    (1f - Mathf.SmoothStep(0.025f, 0.070f, ballAboveSole)) *
                    (1f - Mathf.SmoothStep(0.15f, 0.8f, forwardSpeed));
            }

            internal Vector3 Advance(Vector3 ball, float contact, float scale, float dt, bool canStep, float maxOffset)
            {
                var point = new Vector2(ball.X, ball.Z);
                if (contact <= 0f)
                    return Release(scale, dt);
                if (!_held)
                {
                    if (contact < 0.65f) return Release(scale, dt);
                    _anchor = point;
                    _held = true;
                }
                var offset = (_anchor - point).LimitLength(maxOffset);
                _anchor = point + offset;
                if (!Stepping && canStep && contact > 0.8f && offset.Length() > 0.09f * scale)
                {
                    Stepping = true;
                    _stepTime = 0f;
                }
                var shift = Stepping ? Replant(point, offset, contact, scale, dt) :
                    new Vector3(offset.X, 0f, offset.Y) * contact;
                var desired = new Vector2(shift.X, shift.Z);
                if (contact < 0.95f && desired.LengthSquared() < _previousOffset.LengthSquared())
                    desired = EaseOffset(desired, scale, dt);
                _previousOffset = desired;
                return new Vector3(desired.X, shift.Y, desired.Y);
            }

            internal Vector3 Release(float scale, float dt)
            {
                _held = Stepping = false;
                _previousOffset = EaseOffset(Vector2.Zero, scale, dt);
                return new Vector3(_previousOffset.X, 0f, _previousOffset.Y);
            }

            // Let a stretched running plant catch its animated ankle over several swing frames.
            private Vector2 EaseOffset(Vector2 target, float scale, float dt) =>
                _previousOffset.MoveToward(target, 4.0f * scale * dt);

            private Vector3 Replant(Vector2 point, Vector2 offset, float contact, float scale, float dt)
            {
                _stepTime += dt;
                var t = MathF.Min(1f, _stepTime / StepDuration);
                var lift = MathF.Sin(MathF.PI * t);
                offset *= 1f - Mathf.SmoothStep(0f, 1f, t);
                if (t >= 1f)
                {
                    _anchor = point;
                    Stepping = false;
                }
                return new Vector3(offset.X, 0.06f * scale * lift * lift, offset.Y) * contact;
            }
        }
    }
}
