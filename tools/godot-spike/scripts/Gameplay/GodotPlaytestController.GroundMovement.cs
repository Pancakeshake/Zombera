// Ground input and collision-resolved travel shared by WASD and click-to-move.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private float _directGaitSpeedMps;

        private static Vector2 ReadDirectGroundInput(Vector2 forward, Vector2 right)
        {
            var move = Vector2.Zero;
            if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) move += forward;
            if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) move -= forward;
            if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) move += right;
            if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) move -= right;
            return move;
        }

        private void AdvanceDirectPosition(Vector2 direction, float speed, float dt, float distanceRemaining = float.PositiveInfinity)
        {
            if (dt <= 0f || !float.IsFinite(dt)) return;
            var stepSeconds = MathF.Min(dt, 0.1f);
            var stepDistance = MathF.Min(distanceRemaining, speed * stepSeconds);
            var previous = _directPosXZ;
            PrepareWalkedStorey(previous);
            _directPosXZ = ResolvePlayerMovementWithCollision(previous, previous + direction * stepDistance);
            if (_actors?.PlayerRoot is { } player && _main?.Subsystems?.WorldBuilder is ZomberaSceneBuilder builder)
                _directPosXZ = builder.SceneData?.ConstrainCrossingSide(previous, _directPosXZ, player.GlobalPosition.Y) ?? _directPosXZ;
            _directPosXZ = FollowStorey(previous, _directPosXZ);

            // A collision pushout can move the capsule farther than the requested step.
            var travelled = MathF.Min(previous.DistanceTo(_directPosXZ), stepDistance);
            _directSpeedMps = travelled / dt;
            // Keep the gait on a long frame. Cadence still covers only the distance actually travelled.
            _directGaitSpeedMps = travelled / stepSeconds;
            _directMoving = _directSpeedMps >= 0.05f;
            if (!_directMoving) _directSpeedMps = 0f;
        }

        internal static bool RunGroundSpeedSelfTest()
        {
            var actor = new GodotPlaytestController { _colInitialized = true, _livingStreetscapeSynced = true };
            actor._coopLobby.Free(); // This headless fixture never attaches its UI to a scene tree.
            actor.AddStaticSegment(new WorldCollisionSegment(30f, -4f, 30f, 4f, 3f, false, 0.08f));
            actor._directPosXZ = new Vector2(29.5f, 0f);
            actor.AdvanceDirectPosition(Vector2.Right, 4f, 0.02f);
            var blocked = !actor._directMoving && actor._directSpeedMps == 0f;

            var diagonal = new Vector2(0.6f, 0.8f);
            actor.AdvanceDirectPosition(diagonal, 4f, 0.02f);
            var slideSpeed = actor._directSpeedMps;
            actor._directMoveTargetXZ = new Vector2(32f, actor._directPosXZ.Y);
            actor.StepAutoWalkTargetOnly(0.02f);
            var orderStopped = !actor._directMoving && !actor._directMoveTargetXZ.HasValue;

            actor._directPosXZ = Vector2.Zero;
            actor._directMoveTargetXZ = new Vector2(0f, 5f);
            actor.StepAutoWalkTargetOnly(0.2f);
            var hitchSpeed = actor._directSpeedMps;
            var pass = blocked && orderStopped && MathF.Abs(slideSpeed - 3.2f) < 0.01f
                && MathF.Abs(hitchSpeed - DirectWalkSpeedMps * 0.5f) < 0.01f
                && MathF.Abs(actor._directGaitSpeedMps - DirectWalkSpeedMps) < 0.01f;
            GD.Print($"[GroundMovement] SelfTest={(pass ? "PASS" : "FAIL")} WallStopped={blocked} " +
                $"OrderStopped={orderStopped} SlideMps={slideSpeed:F2} LongFrameMps={hitchSpeed:F2}");
            return pass;
        }
    }
}
