// Measures world-space shoe contact through the shipped walk, jog, stationary turn and a warp.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotSurvivorFootplantSmoke
    {
        private const string Canvas = "G_Feet_Black_Canvas_Shoes";
        private readonly Node3D _actor;
        private readonly Skeleton3D _skeleton;
        private readonly AnimationPlayer _animation;
        private readonly GodotSurvivorFooting _footing;
        private readonly Transform3D _start;
        private readonly Marker _left, _right;
        private readonly bool _female;
        private readonly record struct Marker(int Toe, Vector3 Ball);
        private readonly record struct Feet(Vector2 Left, Vector2 Right);
        private readonly record struct TurnPose(Vector3 Left, Vector3 Right)
        {
            internal Vector3 Foot(bool left) => left ? Left : Right;
        }

        private GodotSurvivorFootplantSmoke(Node3D actor, Skeleton3D skeleton, AnimationPlayer animation,
            GodotSurvivorFooting footing, bool female)
        {
            _actor = actor;
            _skeleton = skeleton;
            _animation = animation;
            _footing = footing;
            _female = female;
            _start = actor.GlobalTransform;
            _left = new(skeleton.FindBone("LeftToeBase"), GodotSurvivorSole.Resolve(female, true, Canvas).Ball);
            _right = new(skeleton.FindBone("RightToeBase"), GodotSurvivorSole.Resolve(female, false, Canvas).Ball);
            footing.Bind(skeleton, actor, female, Canvas);
        }

        internal static void Check(Node3D actor, Skeleton3D skeleton, AnimationPlayer animation,
            GodotSurvivorFooting footing, bool female)
        {
            var fixture = new GodotSurvivorFootplantSmoke(actor, skeleton, animation, footing, female);
            foreach (var hz in new[] { 30, 60, 120 }) fixture.CheckRate(hz);
            fixture.CheckTurn(1);
            fixture.CheckTurn(-1);
            fixture.CheckRunningCut();
            fixture.CheckTurningTakeoff();
            fixture.CheckCurbBesideShoe();
        }

        private void CheckRate(int hz)
        {
            var raw = Walk(hz, false);
            var held = Walk(hz, true);
            var length = _animation.GetAnimation("Walk").Length;
            var left = CheckStance(raw, held, hz, length, 0.27f, true);
            var right = CheckStance(raw, held, hz, length, 0.78f, false);
            var walkSwing = 0f;
            for (int i = (int)Math.Ceiling(0.75 * length * hz); i <= (int)(0.84 * length * hz); i++)
                walkSwing = MathF.Max(walkSwing, raw[i].Left.DistanceTo(held[i].Left));
            Require(walkSwing < 0.002f, hz, $"left shoe retained its walk contact in swing ({walkSwing:F4} m)");
            var lastTime = (held.Length - 1d) / hz;
            var correction = raw[^1].Right.DistanceTo(held[^1].Right);
            Require(correction > 0.012f, hz, $"warp fixture needs a previously displaced right shoe ({correction:F4} m)");
            _actor.GlobalPosition += new Vector3(7f, 0f, -4f);
            var warped = Sample("Walk", lastTime, hz, true);
            var fresh = Sample("Walk", lastTime, hz, false);
            var warpError = MathF.Max(warped.Left.DistanceTo(fresh.Left), warped.Right.DistanceTo(fresh.Right));
            Require(warpError < 0.002f, hz, $"retained a stale contact after a warp ({warpError:F4} m)");
            var swingError = CheckJog(hz);
            GD.Print($"[SurvivorFootplants] rig={(_female ? "female" : "male")} hz={hz} " +
                $"leftRawMm={left.X * 1000:F1} leftHeldMm={left.Y * 1000:F1} " +
                $"rightRawMm={right.X * 1000:F1} rightHeldMm={right.Y * 1000:F1} " +
                $"walkSwingErrorMm={walkSwing * 1000:F2} jogSwingErrorMm={swingError * 1000:F2} warpErrorMm={warpError * 1000:F2}");
        }

        private Feet[] Walk(int hz, bool temporal)
        {
            var length = _animation.GetAnimation("Walk").Length;
            var track = new Feet[(int)Math.Floor(hz * length * 0.91) + 1];
            _footing.ResetPlants();
            for (int i = 0; i < track.Length; i++)
            {
                var time = (double)i / hz;
                Move((float)time, _female ? 0.92f : 0.94f);
                track[i] = Sample("Walk", time, hz, temporal);
            }
            return track;
        }

        private Vector2 CheckStance(Feet[] raw, Feet[] held, int hz, double length, float phase, bool left)
        {
            // All three rates score the same authored poses and elapsed time at the window boundaries.
            int first = (int)Math.Ceiling(phase * length * 30) * (hz / 30);
            int last = (int)Math.Floor((phase + 0.12f) * length * 30) * (hz / 30);
            float Drift(Feet[] trace)
            {
                var anchor = left ? trace[first].Left : trace[first].Right;
                var max = 0f;
                for (int i = first + 1; i <= last; i++)
                    max = MathF.Max(max, anchor.DistanceTo(left ? trace[i].Left : trace[i].Right));
                return max;
            }
            var before = Drift(raw);
            var after = Drift(held);
            var side = left ? "left" : "right";
            Require(before > 0.02f, hz, $"{side} stance fixture travelled only {before:F4} m");
            Require(after < 0.009f && after < before * 0.4f, hz, $"{side} stance drift {before:F4} to {after:F4} m");
            return new(before, after);
        }

        private float CheckJog(int hz)
        {
            _footing.ResetPlants();
            var length = _animation.GetAnimation("Jog").Length;
            int last = (int)Math.Round(0.45 * length * hz);
            Feet pose = default;
            for (int i = 0; i <= last; i++)
            {
                var time = (double)i / hz;
                Move((float)time, _female ? 5.61f : 5.72f);
                pose = Sample("Jog", time, hz, true);
            }
            var fresh = Sample("Jog", (double)last / hz, hz, false);
            var error = pose.Left.DistanceTo(fresh.Left);
            Require(error < 0.002f, hz, $"airborne left shoe pulled off the authored jog ({error:F4} m)");
            return error;
        }

        private void Move(float time, float forwardSpeed)
        {
            // A shallow turn and modest lateral travel expose residual slide at calibrated stride speed.
            var velocity = _start.Basis.Z * forwardSpeed + _start.Basis.X * 0.30f;
            _actor.GlobalTransform = new Transform3D(_start.Basis.Rotated(Vector3.Up, 0.11f * time), _start.Origin + velocity * time);
        }

        private void CheckTurn(int direction)
        {
            var raw = Turn(direction, false);
            var held = Turn(direction, true);
            var left = CheckTurnStep(raw, held, true);
            var right = CheckTurnStep(raw, held, false);
            var crossedFrames = 0;
            var narrowest = float.PositiveInfinity;
            for (int i = 1; i < held.Length; i++)
            {
                var current = held[i];
                var side = _start.Basis.X.Rotated(Vector3.Up, direction * TurnAngle(i)).Normalized();
                var spacing = (current.Left - current.Right).Dot(side) * MathF.Sign((raw[i].Left - raw[i].Right).Dot(side));
                narrowest = MathF.Min(narrowest, spacing);
                crossedFrames = spacing < -0.005f ? crossedFrames + 1 : 0;
                Require(crossedFrames < 4, 60, "shoes crossed for four frames during the idle turn");
            }
            GD.Print($"[SurvivorFootplants] rig={(_female ? "female" : "male")} idleTurnDegrees={90 * direction} " +
                $"leftLiftMm={left.X * 1000:F1} rightLiftMm={right.X * 1000:F1} " +
                $"supportSlipMm={MathF.Max(left.Y, right.Y) * 1000:F2} minStanceWidthMm={narrowest * 1000:F1}");
        }

        private Vector2 CheckTurnStep(TurnPose[] raw, TurnPose[] held, bool left)
        {
            var label = left ? "left" : "right";
            var stepStart = Vector2.Zero;
            var supportStart = Vector2.Zero;
            var peakLift = 0f;
            var travel = 0f;
            var supportSlip = 0f;
            var airborne = false;
            for (int i = 1; i < held.Length; i++)
            {
                var foot = held[i].Foot(left);
                var reference = raw[i].Foot(left);
                Require(XZ(foot).DistanceTo(XZ(reference)) < 0.25f * _start.Basis.Y.Length(), 60, $"{label} turn correction exceeded reach");
                var lift = foot.Y - reference.Y;
                peakLift = MathF.Max(peakLift, lift);
                if (lift <= 0.012f) { airborne = false; continue; }
                if (!airborne)
                {
                    stepStart = XZ(held[i - 1].Foot(left));
                    supportStart = XZ(held[i - 1].Foot(!left));
                    airborne = true;
                }
                var support = held[i].Foot(!left);
                Require(MathF.Abs(support.Y - raw[i].Foot(!left).Y) < 0.008f, 60, "both shoes lifted during the idle turn");
                travel = MathF.Max(travel, stepStart.DistanceTo(XZ(foot)));
                supportSlip = MathF.Max(supportSlip, supportStart.DistanceTo(XZ(support)));
            }
            Require(peakLift > 0.03f && travel > 0.07f, 60, $"{label} shoe failed to lift and step during the idle turn");
            Require(supportSlip < 0.006f, 60, $"support shoe slipped {supportSlip * 1000:F1} mm while {label} was raised");
            CheckSettled(raw, held, left);
            return new(peakLift, supportSlip);
        }

        private void CheckSettled(TurnPose[] raw, TurnPose[] held, bool left)
        {
            var anchor = XZ(held[^13].Foot(left));
            for (int i = held.Length - 13; i < held.Length; i++)
            {
                var shoe = held[i].Foot(left);
                var reference = raw[i].Foot(left);
                var lift = MathF.Abs(shoe.Y - reference.Y);
                var drift = anchor.DistanceTo(XZ(shoe));
                Require(lift < 0.005f && drift < 0.004f, 60,
                    $"shoe failed to settle at end of idle turn (lift {lift * 1000:F1} mm, drift {drift * 1000:F1} mm)");
                Require(XZ(shoe).DistanceTo(XZ(reference)) < 0.14f * _start.Basis.Y.Length(),
                    60, "shoe ended the idle turn stretched away from the authored stance");
            }
        }

        private TurnPose[] Turn(int direction, bool temporal)
        {
            // Twelve standing frames, then a 90-degree turn over 0.55 seconds and a 0.75-second hold.
            var track = new TurnPose[91];
            _footing.ResetPlants();
            for (int i = 0; i < track.Length; i++)
            {
                _actor.GlobalTransform = new Transform3D(_start.Basis.Rotated(Vector3.Up, direction * TurnAngle(i)), _start.Origin);
                Apply("Idle", i / 60d % _animation.GetAnimation("Idle").Length, 60, temporal);
                track[i] = new(Read(_left), Read(_right));
            }
            return track;
        }

        private static float TurnAngle(int frame) => Mathf.Pi * 0.5f * Math.Clamp((frame - 12) / 33f, 0f, 1f);

        private readonly record struct CutSample(Vector2 Ball, float Height, Vector2 Correction);

        private void CheckRunningCut()
        {
            var trace = RunningCut();
            int first = Array.FindIndex(trace, pose => MathF.Abs(pose.Height) <= 0.01f);
            Require(first >= 0, 60, "Jog cut missed forefoot contact after heel strike");
            int release = Array.FindIndex(trace, first + 1, pose => MathF.Abs(pose.Height) > 0.01f);
            Require(release - first >= 6, 60, "Jog cut missed sustained forefoot contact after heel strike");
            var drift = 0f;
            for (int i = first + 1; i < release; i++)
                drift = MathF.Max(drift, trace[first].Ball.DistanceTo(trace[i].Ball));
            var peakRelease = 0f;
            var peakTravel = 0f;
            for (int i = release; i < trace.Length; i++)
            {
                peakRelease = MathF.Max(peakRelease, trace[i].Correction.DistanceTo(trace[i - 1].Correction) * 60f);
                peakTravel = MathF.Max(peakTravel, trace[i].Ball.DistanceTo(trace[i - 1].Ball));
            }
            GD.Print($"[SurvivorFootplants] rig={(_female ? "female" : "male")} jogCutDegrees=90 " +
                $"contactFrames={release - first} supportSlipMm={drift * 1000:F2} peakReleaseMps={peakRelease:F2} " +
                $"peakToeOffTravelMm={peakTravel * 1000:F1} settledSwingErrorMm={trace[^1].Correction.Length() * 1000:F2}");
            Require(drift < 0.008f, 60, $"grounded forefoot slid {drift * 1000:F1} mm during the Jog cut");
            Require(peakRelease < 5f, 60, $"toe-off correction snapped toward authored swing at {peakRelease:F2} m/s");
            Require(trace[^1].Correction.Length() < 0.002f, 60, "running cut held its plant through mid-swing");
        }

        private CutSample[] RunningCut()
        {
            const float speed = 4.4f;
            var cadence = speed / (_female ? 5.61f : 5.72f);
            var basis = _start.Basis.Orthonormalized();
            _actor.GlobalTransform = new Transform3D(basis, _start.Origin);
            var length = _animation.GetAnimation("Jog").Length;
            var strike = FirstHeelStrike(length);
            _footing.ResetPlants();
            var position = _start.Origin;
            var yaw = 0f;
            // Follow the first landing through toe-off into clear mid-swing.
            var trace = new CutSample[25];
            for (int i = -12; i < trace.Length; i++)
            {
                // Direct-control running changes velocity immediately and damps facing at 14 per second.
                position += (i < 0 ? basis.Z : -basis.X) * (speed / 60f);
                if (i >= 0) yaw = Mathf.LerpAngle(yaw, -Mathf.Pi / 2f, 1f - MathF.Exp(-14f / 60f));
                _actor.GlobalTransform = new Transform3D(basis.Rotated(Vector3.Up, yaw), position);
                var time = (length + strike + i * cadence / 60d) % length;
                _animation.Play("Jog", 0);
                _animation.Seek(time, true);
                var authored = XZ(Read(_left));
                _footing.ApplyPose(_skeleton, Ground, 1d / 60d);
                var ball = Read(_left);
                if (i >= 0) trace[i] = new(XZ(ball), ball.Y - position.Y, XZ(ball) - authored);
            }
            return trace;
        }

        private double FirstHeelStrike(double length)
        {
            var heel = GodotSurvivorSole.Resolve(_female, true, Canvas).Heel;
            int ankle = _skeleton.FindBone("LeftFoot");
            _animation.Play("Jog", 0);
            for (double time = 0; time < length; time += 1d / 240)
            {
                _animation.Seek(time, true);
                var point = _skeleton.GlobalTransform * (_skeleton.GetBoneGlobalPose(ankle) * heel);
                if (point.Y <= _start.Origin.Y) return time;
            }
            throw new InvalidOperationException("native Jog has no left heel strike");
        }

        private void CheckTurningTakeoff()
        {
            const float speed = 4.4f;
            var initial = _start.Basis.Orthonormalized();
            var turn = Mathf.DegToRad(-155f);
            var heading = initial.Z.Rotated(Vector3.Up, turn);
            var position = _start.Origin;
            var yaw = 0f;
            var leftSole = GodotSurvivorSole.Resolve(_female, true, Canvas);
            var rightSole = GodotSurvivorSole.Resolve(_female, false, Canvas);
            var lowestLeft = Vector3.One;
            var lowestRight = Vector3.One;
            _actor.GlobalTransform = new Transform3D(initial, position);
            _footing.ResetPlants();
            _animation.Stop();
            _animation.Play("Idle", 0);
            _animation.SpeedScale = 1f;
            _animation.Seek(0.85, true);
            for (int i = 0; i < 12; i++)
            {
                _animation.Advance(1d / 60);
                _footing.ApplyPose(_skeleton, Ground, 1d / 60);
            }
            _animation.SpeedScale = speed / (_female ? 5.61f : 5.72f);
            _animation.Play("Jog", 0.08);
            _animation.Seek(0.095 * _animation.GetAnimation("Jog").Length);
            for (int i = 0; i < 24; i++)
            {
                position += heading * (speed / 60f);
                yaw = Mathf.LerpAngle(yaw, turn, 1f - MathF.Exp(-14f / 60f));
                _actor.GlobalTransform = new Transform3D(initial.Rotated(Vector3.Up, yaw), position);
                _animation.Advance(1d / 60);
                _footing.ApplyPose(_skeleton, Ground, 1d / 60);
                lowestLeft = lowestLeft.Min(SoleHeights(_left, leftSole));
                lowestRight = lowestRight.Min(SoleHeights(_right, rightSole));
            }
            var low = lowestLeft.Min(lowestRight);
            GD.Print($"[SurvivorFootplants] rig={(_female ? "female" : "male")} takeoffDegrees=155 " +
                $"leftHeelBallTipMm={(lowestLeft * 1000f).ToString("F2")} rightHeelBallTipMm={(lowestRight * 1000f).ToString("F2")}");
            Require(MathF.Min(low.X, MathF.Min(low.Y, low.Z)) >= -0.003f, 60, "a shoe penetrated the ground on turning takeoff");
        }

        private Vector3 SoleHeights(Marker marker, GodotSurvivorSole sole)
        {
            var toe = _skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(marker.Toe);
            var ankle = _skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(_skeleton.GetBoneParent(marker.Toe));
            return new Vector3((ankle * sole.Heel).Y, (toe * sole.Ball).Y, (toe * sole.Tip).Y) - Vector3.One * _start.Origin.Y;
        }

        private void CheckCurbBesideShoe()
        {
            var sole = GodotSurvivorSole.Resolve(_female, true, Canvas);
            var foot = _skeleton.GetBoneParent(_left.Toe);
            _actor.GlobalTransform = _start;
            _animation.Play("Idle", 0);
            var time = 0.35 * _animation.GetAnimation("Idle").Length;
            _animation.Seek(time, true);
            var toe = _skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(_left.Toe);
            var heel = XZ(_skeleton.GlobalTransform * (_skeleton.GetBoneGlobalPose(foot) * sole.Heel));
            var tip = XZ(toe * sole.Tip) - heel;
            var ball = XZ(toe * sole.Ball) - heel;
            var forward = tip.Normalized();
            var outward = new Vector2(forward.Y, -forward.X);
            if (outward.X < 0f) outward = -outward;
            // Start the raised strip 5 cm beyond the outermost contact. Both shoes stand on the level floor.
            var edge = MathF.Max(0f, ball.Dot(outward)) + 0.05f;
            float Beside(float x, float z)
            {
                var relative = new Vector2(x, z) - heel;
                var side = relative.Dot(outward) - edge;
                var along = relative.Dot(forward);
                return _start.Origin.Y + (side >= 0f && side <= 0.14f && along >= -0.08f && along <= tip.Length() + 0.08f ? 0.055f : 0f);
            }
            _footing.ApplyPose(_skeleton, Ground);
            var flat = SoleHeights(_left, sole);
            var orientation = _skeleton.GetBoneGlobalPose(foot).Basis.GetRotationQuaternion();
            _animation.Seek(time, true);
            _footing.ApplyPose(_skeleton, Beside);
            var heightChange = (SoleHeights(_left, sole) - flat).Abs();
            var angle = Mathf.RadToDeg(orientation.AngleTo(_skeleton.GetBoneGlobalPose(foot).Basis.GetRotationQuaternion()));
            var error = MathF.Max(heightChange.X, MathF.Max(heightChange.Y, heightChange.Z));
            GD.Print($"[SurvivorFootplants] rig={(_female ? "female" : "male")} nearCurbHeightDeltaMm={error * 1000:F2} ankleAngleDeltaDeg={angle:F2}");
            Require(error < 0.002f && angle < 0.5f, 60, "curb beside the shoe tilted a planted foot on level ground");
        }

        private static Vector2 XZ(Vector3 point) => new(point.X, point.Z);

        private Feet Sample(string clip, double time, int hz, bool temporal)
        {
            Apply(clip, time, hz, temporal);
            return new(XZ(Read(_left)), XZ(Read(_right)));
        }

        private void Apply(string clip, double time, int hz, bool temporal)
        {
            _animation.Play(clip, 0);
            _animation.Seek(time, true);
            if (temporal) _footing.ApplyPose(_skeleton, Ground, 1d / hz);
            else _footing.ApplyPose(_skeleton, Ground);
        }

        private Vector3 Read(Marker marker) => _skeleton.GlobalTransform * (_skeleton.GetBoneGlobalPose(marker.Toe) * marker.Ball);

        private float Ground(float x, float z) => _start.Origin.Y;

        private void Require(bool valid, int hz, string message)
        {
            if (!valid) throw new InvalidOperationException($"{(_female ? "female" : "male")} {hz} Hz {message}");
        }
    }
}
