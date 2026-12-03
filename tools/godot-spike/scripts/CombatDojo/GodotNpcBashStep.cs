// Plants the weight-bearing shoe and steps the other foot forward through an authored shield bash.
using System;
using Godot;
using Joint = Zombera.GodotSpike.GodotNpcSpearReach.Joint;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcBashStep
    {
        private const float SupportReturnSeconds = 0.34f, OtherReturnSeconds = 0.25f;
        private readonly Skeleton3D _rig;
        private readonly Node3D _root;
        private readonly Func<float, float, float> _ground;
        private readonly Foot _left, _right;
        private Foot _support, _step;
        private Vector3 _advance;
        private float _scale, _phase, _release;
        private bool _releasing;

        internal GodotNpcBashStep(Skeleton3D rig, Node3D root, bool female, string shoeName,
            Func<float, float, float> sampleGround)
        {
            _rig = rig;
            _root = root;
            _ground = sampleGround;
            if (rig == null || root == null || sampleGround == null) return;
            _left = new Foot(rig, "Left", GodotSurvivorSole.Resolve(female, true, shoeName));
            _right = new Foot(rig, "Right", GodotSurvivorSole.Resolve(female, false, shoeName));
        }

        internal void Begin()
        {
            _support = null;
            if (_left?.Valid != true || !_right.Valid) return;
            var left = _left.Capture(_rig, _ground);
            var right = _right.Capture(_rig, _ground);
            if (!float.IsFinite(left) || !float.IsFinite(right)) return;
            _support = left <= right ? _left : _right;
            _step = _support == _left ? _right : _left;
            _scale = _root.GlobalBasis.Y.Length();
            var forward = _root.GlobalBasis.Z.Slide(Vector3.Up).Normalized();
            var trail = (_support.Start - _step.Start).Dot(forward);
            _advance = forward * Mathf.Clamp(trail + 0.24f * _scale, 0.08f * _scale, 0.43f * _scale);
            _phase = _release = 0f;
            _releasing = false;
        }

        internal void Restore()
        {
            _left?.Restore();
            _right?.Restore();
        }

        internal void Release() => _releasing = true;

        internal void Apply(float phase, double dt)
        {
            if (_support == null) return;
            if (_releasing)
            {
                ReturnToStance((float)Math.Max(0.0, dt));
                return;
            }
            _phase = Mathf.Clamp(phase, 0f, 1f);
            var progress = Mathf.SmoothStep(0f, 0.88f, _phase);
            float lift = 0.065f * _scale * Mathf.Sin(Mathf.Pi * progress);
            _support.Place(_rig, _ground, Vector3.Zero, 0f, _phase, 1f);
            _step.Place(_rig, _ground, _advance * progress, lift, _phase, 1f);
        }

        private void ReturnToStance(float dt)
        {
            _release += dt;
            if (_release >= SupportReturnSeconds + OtherReturnSeconds)
            {
                _support = null;
                return;
            }
            float progress = Mathf.SmoothStep(0f, 0.88f, _phase);
            float initialLift = 0.065f * _scale * Mathf.Sin(Mathf.Pi * progress);
            float first = Mathf.Clamp(_release / SupportReturnSeconds, 0f, 1f);
            float second = Mathf.Clamp((_release - SupportReturnSeconds) / OtherReturnSeconds, 0f, 1f);
            _support.Return(_rig, _ground, Vector3.Zero, 0f, _phase, first, _scale);
            _step.Return(_rig, _ground, _advance * progress, initialLift, _phase, second, _scale);
        }

        private sealed class Foot
        {
            private readonly Joint _hip, _knee, _ankle, _toe;
            private readonly GodotSurvivorSole _sole;
            private Quaternion _ankleRotation, _toeRotation;
            private float _clearance;
            private int _point;
            private bool _applied;
            internal bool Valid { get; }
            internal Vector3 Start { get; private set; }

            internal Foot(Skeleton3D rig, string side, GodotSurvivorSole sole)
            {
                _sole = sole;
                _hip = new Joint(rig, side + "UpLeg");
                _knee = new Joint(rig, side + "Leg");
                _ankle = new Joint(rig, side + "Foot");
                _toe = new Joint(rig, side + "ToeBase");
                Valid = _hip.Valid && _knee.Valid && _ankle.Valid && _toe.Valid &&
                    rig.GetBoneParent(_knee.Bone) == _hip.Bone && rig.GetBoneParent(_ankle.Bone) == _knee.Bone;
            }

            internal float Capture(Skeleton3D rig, Func<float, float, float> ground)
            {
                var ankle = rig.GlobalTransform * rig.GetBoneGlobalPose(_ankle.Bone);
                var toe = rig.GlobalTransform * rig.GetBoneGlobalPose(_toe.Bone);
                _ankleRotation = ankle.Basis.Orthonormalized().GetRotationQuaternion();
                _toeRotation = rig.GetBonePoseRotation(_toe.Bone);
                _clearance = float.PositiveInfinity;
                for (var i = 0; i < 3; i++)
                {
                    var p = Landmark(i, ankle, toe);
                    var clearance = p.Y - ground(p.X, p.Z);
                    if (!float.IsFinite(clearance) || clearance >= _clearance) continue;
                    _clearance = clearance;
                    _point = i;
                    Start = p;
                }
                return _clearance;
            }

            private Vector3 Landmark(int index, Transform3D ankle, Transform3D toe) =>
                index == 0 ? ankle * _sole.Heel : toe * (index == 1 ? _sole.Ball : _sole.Tip);

            internal void Return(Skeleton3D rig, Func<float, float, float> ground, Vector3 advance,
                float startLift, float phase, float fraction, float scale)
            {
                if (fraction >= 1f) return;
                float weight = 1f - Mathf.SmoothStep(0f, 1f, fraction);
                var ankle = rig.GlobalTransform * rig.GetBoneGlobalPose(_ankle.Bone);
                var toe = rig.GlobalTransform * rig.GetBoneGlobalPose(_toe.Bone);
                float travel = (Start + advance - Landmark(_point, ankle, toe)).Slide(Vector3.Up).Length();
                float lift = Mathf.Min(0.13f * scale, travel * 0.4f) * Mathf.Sin(Mathf.Pi * fraction);
                Place(rig, ground, advance, startLift * weight + lift, phase, weight);
            }

            internal void Place(Skeleton3D rig, Func<float, float, float> ground,
                Vector3 advance, float lift, float phase, float weight)
            {
                _toe.BeginEdit();
                rig.SetBonePoseRotation(_toe.Bone, rig.GetBonePoseRotation(_toe.Bone).Slerp(_toeRotation, weight));
                _toe.EndEdit();
                var anklePose = rig.GetBoneGlobalPose(_ankle.Bone);
                var ankle = rig.GlobalTransform * anklePose;
                var toe = rig.GlobalTransform * rig.GetBoneGlobalPose(_toe.Bone);
                var source = ankle.Basis.Orthonormalized().GetRotationQuaternion();
                var turn = (source.Slerp(_ankleRotation, weight) * source.Inverse()).Normalized();
                var pivot = ankle.Origin + turn * (Landmark(_point, ankle, toe) - ankle.Origin);
                var offset = (Start + advance - pivot).Slide(Vector3.Up) * weight;
                float floor = FloorLift(ground, ankle, toe, turn, offset);
                offset.Y = float.IsFinite(floor) ? (floor + _clearance * (1f - phase)) * weight + lift : 0f;
                var hip = rig.GetBoneGlobalPose(_hip.Bone).Origin;
                var knee = rig.GetBoneGlobalPose(_knee.Bone).Origin;
                var bend = (knee - hip).Slide((anklePose.Origin - hip).Normalized());
                _hip.BeginEdit(); _knee.BeginEdit(); _ankle.BeginEdit();
                var rotation = (rig.GlobalBasis.Orthonormalized().GetRotationQuaternion().Inverse() * turn * source).Normalized();
                GodotSurvivorLegIk.Apply(rig, _hip.Bone, _knee.Bone, _ankle.Bone,
                    anklePose.Origin + rig.GlobalBasis.Inverse() * offset, bend, rotation);
                _hip.EndEdit(); _knee.EndEdit(); _ankle.EndEdit();
                _applied = true;
            }

            private float FloorLift(Func<float, float, float> ground, Transform3D ankle, Transform3D toe,
                Quaternion turn, Vector3 shift)
            {
                var correction = float.NegativeInfinity;
                for (var i = 0; i < 3; i++)
                {
                    var p = ankle.Origin + turn * (Landmark(i, ankle, toe) - ankle.Origin) + shift;
                    var floor = ground(p.X, p.Z);
                    if (float.IsFinite(floor)) correction = Mathf.Max(correction, floor - p.Y);
                }
                return correction;
            }

            internal void Restore()
            {
                if (!_applied) return;
                _hip.Restore(); _knee.Restore(); _ankle.Restore(); _toe.Restore();
                _applied = false;
            }
        }
    }
}