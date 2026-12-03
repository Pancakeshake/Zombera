// Post-animation leg placement against the walkable surface beneath each shoe.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSurvivorFooting : SkeletonModifier3D
    {
        private const float MaxStep = 0.22f;
        private const float MaxPelvisDrop = 0.14f;
        private Node3D _actor;
        private Skeleton3D _skeleton;
        private GodotPlaytestController _controller;
        private Func<float, float, float> _sampleGround;
        private Leg _left, _right;
        private int _hips, _hipsParent;

        private readonly record struct Leg(int Thigh, int Shin, int Foot, int Toe, GodotSurvivorSole Sole)
        {
            internal bool IsValid(Skeleton3D skeleton) =>
                Thigh >= 0 && Shin >= 0 && Foot >= 0 && Toe >= 0 &&
                skeleton.GetBoneParent(Shin) == Thigh && skeleton.GetBoneParent(Foot) == Shin &&
                skeleton.GetBoneParent(Toe) == Foot;
        }

        private readonly record struct Support(Vector3 TargetWorld, Quaternion AnkleRotation, float Weight,
            float PelvisDrop, float MinAnkleY = float.NegativeInfinity, bool HasTarget = true);

        internal void SetController(GodotPlaytestController controller)
        {
            _controller = controller;
            controller.FootingForEffects = this;
            _sampleGround = controller.SampleFootSupportHeight;
        }

        internal void Bind(Skeleton3D skeleton, Node3D actor, bool female, string shoeName)
        {
            ResetPlants();
            _skeleton = skeleton;
            _actor = actor;
            _left = BindLeg("Left", true, female, shoeName);
            _right = BindLeg("Right", false, female, shoeName);
            _hips = skeleton.FindBone("Hips");
            _hipsParent = _hips >= 0 ? skeleton.GetBoneParent(_hips) : -1;
            Active = _hips >= 0 && _left.IsValid(skeleton) && _right.IsValid(skeleton);
        }

        internal bool TryGetSoleForEffects(bool left, out Vector3 sole)
        {
            sole = default;
            if (!Active || _skeleton == null || !_actor.IsVisibleInTree()) return false;
            var leg = left ? _left : _right;
            sole = _skeleton.GlobalTransform * (_skeleton.GetBoneGlobalPose(leg.Toe) * leg.Sole.Ball);
            return true;
        }

        private Leg BindLeg(string side, bool left, bool female, string shoeName) =>
            new(_skeleton.FindBone(side + "UpLeg"), _skeleton.FindBone(side + "Leg"),
                _skeleton.FindBone(side + "Foot"), _skeleton.FindBone(side + "ToeBase"),
                GodotSurvivorSole.Resolve(female, left, shoeName));

        public override void _ProcessModificationWithDelta(double delta)
        {
            if (_controller?.CanPlantSurvivorFeet == true && _actor.IsVisibleInTree())
                ApplyPose(_skeleton, _sampleGround, delta);
            else if (_hasRoot) ResetPlants();
        }

        internal void ApplyPose(Skeleton3D skeleton, Func<float, float, float> sampleGround, double delta = 0.0)
        {
            if (!Active) return;
            var xf = skeleton.GlobalTransform;
            var inverse = xf.AffineInverse();
            var root = _actor.GlobalPosition;
            var scale = _actor.GlobalBasis.Y.Length();
            var dt = delta > 0.0 && delta <= 0.25 ? (float)delta : 0f;
            if (dt > 0f) TrackRoot(root, scale, dt);
            else ResetPlants();
            var facing = _actor.GlobalBasis.Z;
            facing.Y = 0f;
            var frame = new FootingFrame(xf, root, facing.Normalized(), scale, dt, sampleGround);
            var left = FindSupport(_left, frame, ref _leftPlant, !_moving && !_rightPlant.Stepping);
            var right = FindSupport(_right, frame, ref _rightPlant, !_moving && !_leftPlant.Stepping);
            var drop = MathF.Max(left.PelvisDrop, right.PelvisDrop);
            if (drop > 0f)
            {
                var shift = inverse.Basis * (Vector3.Down * drop);
                if (_hipsParent >= 0) shift = skeleton.GetBoneGlobalPose(_hipsParent).Basis.Inverse() * shift;
                skeleton.SetBonePosePosition(_hips, skeleton.GetBonePosePosition(_hips) + shift);
            }
            var forward = (inverse.Basis * _actor.GlobalBasis.Z).Normalized();
            PlaceLeg(_left, left, inverse, forward, drop);
            PlaceLeg(_right, right, inverse, forward, drop);
        }

        private readonly record struct FootingFrame(Transform3D Rig, Vector3 Root, Vector3 Facing,
            float Scale, float Dt, Func<float, float, float> Ground);

        private Support FindSupport(Leg leg, in FootingFrame frame, ref FootPlant plant, bool canStep)
        {
            var anklePose = _skeleton.GetBoneGlobalPose(leg.Foot);
            var ankleWorld = frame.Rig * anklePose;
            var toeWorld = frame.Rig * _skeleton.GetBoneGlobalPose(leg.Toe);
            var heel = ankleWorld * leg.Sole.Heel;
            var ball = toeWorld * leg.Sole.Ball;
            var tip = toeWorld * leg.Sole.Tip;
            var low = MathF.Min(heel.Y, MathF.Min(ball.Y, tip.Y));
            var clearance = (low - frame.Root.Y) / frame.Scale;
            var weight = 1f - Mathf.SmoothStep(0.035f, 0.12f, clearance);
            var contact = frame.Dt > 0f ? plant.Contact(clearance, (ball.Y - low) / frame.Scale,
                (ball - frame.Root).Dot(frame.Facing) / frame.Scale, frame.Dt) : 0f;
            // A running turn can carry the hip past the support foot before the authored toe-off.
            var maxOffset = (_moving ? 0.55f : 0.24f) * frame.Scale;
            var probeOffset = plant.ProbeOffset(ball, maxOffset) * contact;
            if (clearance > MaxStep + MaxPelvisDrop)
            {
                var carry = plant.Release(frame.Scale, frame.Dt);
                if (carry.IsZeroApprox()) return default;
                return new Support(ankleWorld.Origin + carry, anklePose.Basis.GetRotationQuaternion(), 0f, 0f);
            }
            if (!TryGroundPlane(frame, heel + probeOffset, ball + probeOffset, tip + probeOffset, out var plane))
            {
                plant = default;
                return default;
            }
            var tilt = Quaternion.Identity.Slerp(new Quaternion(Vector3.Up, plane.Normal), weight);
            var ankle = ankleWorld.Origin;
            var pivot = ankle + tilt * (ball - ankle);
            var shift = plant.Advance(pivot, contact, frame.Scale, frame.Dt, canStep, maxOffset);
            var horizontal = new Vector3(shift.X, 0f, shift.Z);
            var lift = MathF.Max(RequiredLift(heel), MathF.Max(RequiredLift(ball), RequiredLift(tip)));
            var target = ankle + shift + Vector3.Up * (Math.Clamp(lift, -MaxStep * frame.Scale, MaxStep * frame.Scale) * weight);
            var basis = frame.Rig.Basis.Orthonormalized().GetRotationQuaternion();
            var rotation = (basis.Inverse() * tilt * basis * anklePose.Basis.GetRotationQuaternion()).Normalized();
            var drop = weight > 0f ? RequiredPelvisDrop(leg, frame.Rig, ankle, target, frame.Scale) : 0f;
            return new Support(target, rotation, weight, drop, ankle.Y + MathF.Min(lift, MaxStep * frame.Scale));

            float RequiredLift(Vector3 point) => -plane.DistanceTo(ankle + horizontal + tilt * (point - ankle)) / plane.Normal.Y;
        }

        private static bool TryGroundPlane(in FootingFrame frame, Vector3 heel, Vector3 ball, Vector3 tip, out Plane plane)
        {
            plane = default;
            heel.Y = frame.Ground(heel.X, heel.Z);
            ball.Y = frame.Ground(ball.X, ball.Z);
            tip.Y = frame.Ground(tip.X, tip.Z);
            var height = MathF.Max(heel.Y, MathF.Max(ball.Y, tip.Y));
            if (!float.IsFinite(height) || MathF.Abs(height - frame.Root.Y) > MaxStep * frame.Scale) return false;
            // Three sole contacts keep a curb beside the shoe from pitching the ankle into the grass.
            var axis = new Vector3(tip.X - heel.X, 0f, tip.Z - heel.Z);
            if (axis.LengthSquared() < 0.0025f * frame.Scale * frame.Scale)
            {
                plane = new Plane(Vector3.Up, height);
                return true;
            }
            var across = axis.Normalized().Cross(Vector3.Up);
            var width = (ball - heel).Dot(across);
            if (MathF.Abs(width) < 0.025f * frame.Scale)
            {
                // The markers can line up during toe-off. Sample across the width of the sole.
                ball = (heel + tip) * 0.5f + across * (0.035f * frame.Scale);
                ball.Y = frame.Ground(ball.X, ball.Z);
                if (!float.IsFinite(ball.Y)) return false;
            }
            var normal = (tip - heel).Cross(ball - heel).Normalized();
            if (normal.Y < 0f) normal = -normal;
            plane = normal.Y < 0.8f ? new Plane(Vector3.Up, height) : new Plane(normal, heel);
            return true;
        }

        private float RequiredPelvisDrop(Leg leg, Transform3D xf, Vector3 ankle, Vector3 target, float scale)
        {
            var hip = xf * _skeleton.GetBoneGlobalPose(leg.Thigh).Origin;
            var knee = xf * _skeleton.GetBoneGlobalPose(leg.Shin).Origin;
            var reach = hip.DistanceTo(knee) + knee.DistanceTo(ankle) - 0.004f * scale;
            var offset = target - hip;
            var verticalReach = MathF.Sqrt(MathF.Max(0f, reach * reach - offset.X * offset.X - offset.Z * offset.Z));
            return Math.Clamp(-offset.Y - verticalReach, 0f, MaxPelvisDrop * scale);
        }

        private void PlaceLeg(Leg leg, Support support, Transform3D inverse, Vector3 forward, float drop)
        {
            if (!support.HasTarget) return;
            var target = support.TargetWorld + Vector3.Down * (drop * (1f - support.Weight));
            // Lowering the pelvis for one leg can bring the other shoe back into the ground.
            target.Y = MathF.Max(target.Y, support.MinAnkleY);
            GodotSurvivorLegIk.Apply(_skeleton, leg.Thigh, leg.Shin, leg.Foot, inverse * target, forward, support.AnkleRotation);
        }
    }
}
