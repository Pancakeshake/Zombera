// Grounds the zombie's feet during standing and falling poses, turns and projectile reactions.
using System;
using Godot;
using Joint = Zombera.GodotSpike.GodotNpcSpearReach.Joint;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcRecoveryStep
    {
        private const float StepSeconds = 0.20f, ReleaseSeconds = 0.15f;
        private readonly Skeleton3D _rig;
        private readonly Node3D _root;
        private readonly Func<float, float, float> _ground;
        private readonly Foot _left, _right;
        private readonly bool _female;
        private GodotNpcFallGround _fallGround;
        private Foot _support;
        private Vector3 _previousPosition;
        private float _previousYaw, _turn, _quiet, _age, _rise, _releaseAge = ReleaseSeconds;
        private double _projectileTime = double.NaN;
        private bool _hasRoot, _recovering, _available;

        internal GodotNpcRecoveryStep(Skeleton3D rig, Node3D root, bool female, string shoeName,
            Func<float, float, float> sampleGround)
        {
            _rig = rig;
            _root = root;
            _ground = sampleGround;
            _female = female;
            if (rig == null || root == null || sampleGround == null) return;
            _left = new Foot(rig, "Left", GodotSurvivorSole.Resolve(female, true, shoeName));
            _right = new Foot(rig, "Right", GodotSurvivorSole.Resolve(female, false, shoeName));
        }

        internal void Restore()
        {
            _left?.Restore();
            _right?.Restore();
            _fallGround?.Restore();
        }

        // The incoming pose already contains the previous leg correction. Transfer it once.
        internal void HandOffProjectileStep()
        {
            if (!double.IsNaN(_projectileTime)) ClearStep();
        }

        internal void BeginProjectileStep(double time)
        {
            if (_left?.Valid != true || !_right.Valid) return;
            _recovering = _available = false;
            ClearStep();
            ReadFeet();
            TryStart(_root.GlobalBasis.Y.Length());
            if (_support != null) _projectileTime = time;
        }

        internal void Apply(bool recovering, double dt, bool staggering = false, double time = 0.0, bool constrainSoles = true) =>
            ApplyPose(recovering, dt, staggering, time, constrainSoles, false);

        internal void ApplyFall(double dt, double time) => ApplyPose(false, dt, false, time, true, true);

        private void ApplyPose(bool recovering, double dt, bool staggering, double time, bool constrainSoles, bool falling)
        {
            Restore();
            if (_left?.Valid != true || !_right.Valid) return;
            if (!double.IsFinite(dt) || dt < 0.0) return;
            var world = _root.GlobalTransform;
            var yaw = Mathf.Atan2(world.Basis.Z.X, world.Basis.Z.Z);
            float scale = world.Basis.Y.Length();
            if (falling)
            {
                _fallGround ??= new GodotNpcFallGround(_rig, _ground, _female);
                _fallGround.Apply((float)dt, scale);
            }
            ReadFeet();
            if (!_hasRoot || dt > 0.25 || world.Origin.DistanceTo(_previousPosition) > 0.65f * scale)
                Reset(world.Origin, yaw, recovering);
            else if (dt > 0.0 && !double.IsNaN(_projectileTime))
                AdvanceProjectile(staggering, time, (float)dt, world.Origin, yaw, scale);
            else if (dt > 0.0)
                Advance(recovering, (float)dt, world.Origin, yaw, scale);
            _left.Place(_rig, _ground, constrainSoles, scale, falling);
            _right.Place(_rig, _ground, constrainSoles, scale, falling);
        }

        private void ReadFeet()
        {
            _left.Read(_rig);
            _right.Read(_rig);
        }

        private void Reset(Vector3 position, float yaw, bool recovering)
        {
            _hasRoot = true;
            _available = _recovering = recovering;
            ClearStep();
            _previousPosition = position;
            _previousYaw = yaw;
        }

        private void ClearStep()
        {
            _support = null;
            _projectileTime = double.NaN;
            _turn = _quiet = _age = _rise = 0f;
            _releaseAge = ReleaseSeconds;
            _left.Offset = _right.Offset = Vector3.Zero;
        }

        private void AdvanceProjectile(bool staggering, double time, float dt, Vector3 position, float yaw, float scale)
        {
            _previousPosition = position;
            _previousYaw = yaw;
            if (!staggering) EndStep();
            if (_support != null)
                AdvanceStep((float)Math.Clamp(time - _projectileTime, 0.0, dt), scale);
            else
                Release(dt);
            _projectileTime = _support == null && _releaseAge >= ReleaseSeconds ? double.NaN : time;
        }

        private void Advance(bool recovering, float dt, Vector3 position, float yaw, float scale)
        {
            var travel = (position - _previousPosition).Slide(Vector3.Up);
            float change = Mathf.AngleDifference(_previousYaw, yaw);
            bool stationary = travel.Length() <= 0.22f * scale * dt;
            bool turning = Mathf.Abs(change) > Mathf.DegToRad(30f) * dt;
            _previousPosition = position;
            _previousYaw = yaw;
            if (recovering && !_recovering) _available = true;
            _recovering = recovering;
            _quiet = turning ? 0f : _quiet + dt;
            _turn = stationary && (turning || _quiet < 0.075f) ? _turn + change : 0f;
            if (!recovering || !stationary) EndStep();
            if (_support == null && recovering && _available && stationary && turning &&
                Mathf.Abs(_turn) >= Mathf.DegToRad(3f)) TryStart(scale);
            if (_support == null) Release(dt);
            else AdvanceStep(dt, scale);
        }

        private void AdvanceStep(float dt, float scale)
        {
            _age += dt;
            _rise = Mathf.Min(1f, _rise + dt / 0.08f);
            var t = Mathf.Min(1f, _age / StepSeconds);
            var lift = Mathf.Sin(Mathf.Pi * t);
            var swing = _support == _left ? _right : _left;
            _support.Follow(_ground, 1f, 0f, _rise, scale, dt);
            swing.Follow(_ground, 1f - Mathf.SmoothStep(0f, 1f, t), 0.065f * scale * lift * lift, _rise, scale, dt);
            if (t < 1f) return;
            if (_quiet >= 0.075f || Mathf.Abs(_turn) < Mathf.DegToRad(8f)) EndStep();
            else Begin(swing);
        }

        private void TryStart(float scale)
        {
            var leftLift = _left.GroundLift(_ground, Vector3.Zero);
            var rightLift = _right.GroundLift(_ground, Vector3.Zero);
            if (!float.IsFinite(leftLift) || !float.IsFinite(rightLift)) return;
            var lift = Mathf.Max(leftLift, rightLift);
            if (lift < -0.10f * scale || lift > 0.22f * scale) return;
            _available = false;
            _rise = 0f;
            Begin(leftLift >= rightLift ? _left : _right);
        }

        private void Begin(Foot support)
        {
            _support = support;
            _left.Anchor = _left.Ball + _left.Offset;
            _right.Anchor = _right.Ball + _right.Offset;
            _age = _turn = 0f;
        }

        private void EndStep()
        {
            if (_support == null) return;
            _support = null;
            _releaseAge = 0f;
            _left.ReleaseFrom = _left.Offset;
            _right.ReleaseFrom = _right.Offset;
        }

        private void Release(float dt)
        {
            if (_releaseAge >= ReleaseSeconds) return;
            _releaseAge = Mathf.Min(ReleaseSeconds, _releaseAge + dt);
            float remaining = 1f - Mathf.SmoothStep(0f, ReleaseSeconds, _releaseAge);
            _left.Offset = _left.ReleaseFrom * remaining;
            _right.Offset = _right.ReleaseFrom * remaining;
        }

        private sealed class Foot
        {
            private readonly Joint _hip, _knee, _ankle;
            private readonly int _toe;
            private readonly GodotSurvivorSole _sole;
            private Vector3 _heel, _tip, _toeEdge, _fallEdge, _fallToeSide, _fallToeFront;
            private Vector2 _sampleAt;
            private float _sampleLift;
            private bool _sampled;
            private bool _applied;
            internal readonly bool Valid;
            internal Vector3 Ball, Anchor, Offset, ReleaseFrom;

            internal Foot(Skeleton3D rig, string side, GodotSurvivorSole sole)
            {
                _sole = sole;
                _hip = new Joint(rig, side + "UpLeg");
                _knee = new Joint(rig, side + "Leg");
                _ankle = new Joint(rig, side + "Foot");
                _toe = rig.FindBone(side + "ToeBase");
                Valid = _hip.Valid && _knee.Valid && _ankle.Valid && _toe >= 0 &&
                    rig.GetBoneParent(_knee.Bone) == _hip.Bone && rig.GetBoneParent(_ankle.Bone) == _knee.Bone &&
                    rig.GetBoneParent(_toe) == _ankle.Bone;
            }

            internal void Read(Skeleton3D rig)
            {
                var ankle = rig.GlobalTransform * rig.GetBoneGlobalPose(_ankle.Bone);
                var toe = rig.GlobalTransform * rig.GetBoneGlobalPose(_toe);
                _heel = ankle * _sole.Heel;
                Ball = toe * _sole.Ball;
                _tip = toe * _sole.Tip;
                if (_sole.ToeEdge is Vector3 edge) _toeEdge = toe * edge;
                if (_sole.FallEdge is Vector3 side) _fallEdge = ankle * side;
                if (_sole.FallToeSide is Vector3 toeSide) _fallToeSide = toe * toeSide;
                if (_sole.FallToeFront is Vector3 toeFront) _fallToeFront = toe * toeFront;
                _sampled = false;
            }

            internal float GroundLift(Func<float, float, float> ground, Vector3 shift)
            {
                var at = new Vector2(shift.X, shift.Z);
                if (_sampled && at == _sampleAt) return _sampleLift;
                _sampleAt = at;
                _sampled = true;
                _sampleLift = Mathf.Max(ground(_heel.X + at.X, _heel.Z + at.Y) - _heel.Y,
                    Mathf.Max(ground(Ball.X + at.X, Ball.Z + at.Y) - Ball.Y,
                        ground(_tip.X + at.X, _tip.Z + at.Y) - _tip.Y));
                return _sampleLift;
            }

            internal void Follow(Func<float, float, float> ground, float hold, float swingLift, float rise, float scale, float dt)
            {
                var horizontal = (Anchor - Ball).Slide(Vector3.Up).LimitLength(0.30f * scale) * hold;
                float correction = GroundLift(ground, horizontal);
                if (!float.IsFinite(correction)) correction = 0f;
                var vertical = (Mathf.Clamp(correction, -0.08f * scale, 0.22f * scale) + swingLift) * rise;
                Offset = new Vector3(horizontal.X, Mathf.MoveToward(Offset.Y, vertical, 2.6f * scale * dt), horizontal.Z);
            }

            internal void Place(Skeleton3D rig, Func<float, float, float> ground, bool constrainSoles, float scale, bool falling)
            {
                var targetOffset = Offset;
                if (constrainSoles)
                {
                    // Only raise a penetrating sole. Preserve the clip's swing and the pivot's horizontal anchor.
                    float floor = OutsoleLift(ground, targetOffset, falling);
                    if (float.IsFinite(floor)) targetOffset.Y = Mathf.Max(targetOffset.Y, Mathf.Min(floor, 0.22f * scale));
                }
                if (targetOffset.LengthSquared() < 1e-10f) return;
                var hip = rig.GetBoneGlobalPose(_hip.Bone).Origin;
                var knee = rig.GetBoneGlobalPose(_knee.Bone).Origin;
                var ankle = rig.GetBoneGlobalPose(_ankle.Bone);
                var bend = (knee - hip).Slide((ankle.Origin - hip).Normalized());
                _hip.BeginEdit(); _knee.BeginEdit(); _ankle.BeginEdit();
                GodotSurvivorLegIk.Apply(rig, _hip.Bone, _knee.Bone, _ankle.Bone,
                    ankle.Origin + rig.GlobalBasis.Inverse() * targetOffset, bend);
                _hip.EndEdit(); _knee.EndEdit(); _ankle.EndEdit();
                _applied = true;
            }

            private float OutsoleLift(Func<float, float, float> ground, Vector3 shift, bool falling)
            {
                float lift = GroundLift(ground, shift);
                if (_sole.ToeEdge.HasValue) lift = IncludePoint(lift, _toeEdge);
                if (falling && _sole.FallEdge.HasValue) lift = IncludePoint(lift, _fallEdge);
                if (falling && _sole.FallToeSide.HasValue) lift = IncludePoint(lift, _fallToeSide);
                if (falling && _sole.FallToeFront.HasValue) lift = IncludePoint(lift, _fallToeFront);
                return lift;

                float IncludePoint(float existing, Vector3 point)
                {
                    float hit = ground(point.X + shift.X, point.Z + shift.Z) - point.Y;
                    return float.IsFinite(hit) ? Mathf.Max(existing, hit) : existing;
                }
            }

            internal void Restore()
            {
                if (!_applied) return;
                _ankle.Restore(); _knee.Restore(); _hip.Restore();
                _applied = false;
            }
        }
    }
}
