// Aligns the mounted spear and both palms with a world-space contact while preserving the sampled elbow planes.
using Godot;
using Mount = Zombera.GodotSpike.GodotNpcShieldClash.Mount;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcSpearReach
    {
        private readonly Mount _spear;
        private readonly Joint _back;
        private readonly Arm _right, _left;
        private bool _applied;

        internal Vector3 TipWorld => _spear.World * _spear.MetalTip;
        internal Vector3 GripWorld => _spear.World * _spear.GripLocal;
        internal float LastGapMeters { get; private set; }

        private GodotNpcSpearReach(Mount spear)
        {
            _spear = spear;
            _back = new Joint(spear.Rig, "LowerBack");
            _right = new Arm(spear.Rig, "Right");
            _left = new Arm(spear.Rig, "Left");
        }

        internal static GodotNpcSpearReach Bind(Skeleton3D rig)
        {
            var spear = Mount.Bind(rig, false);
            if (spear == null) return null;
            var reach = new GodotNpcSpearReach(spear);
            return reach._back.Valid && reach._right.Valid && reach._left.Valid ? reach : null;
        }

        internal void Restore()
        {
            if (!_applied) return;
            _right.Restore();
            _left.Restore();
            _back.Restore();
            _applied = false;
        }

        internal void Apply(Vector3 target, float weight)
        {
            Restore();
            if (!target.IsFinite()) return;
            var tip = TipWorld;
            LastGapMeters = tip.DistanceTo(target);
            weight = Mathf.Clamp(weight, 0f, 1f);
            if (weight <= 0f || LastGapMeters < 0.0001f) return;
            var goal = tip.Lerp(target, weight);
            var rear = _right.Wrist.Origin;
            var lead = _left.Wrist.Origin;
            var rightRotation = _right.WorldRotation;
            var leftRotation = _left.WorldRotation;
            var point = tip - rear;
            if (point.LengthSquared() < 0.0001f || goal.DistanceSquaredTo(rear) < 0.0001f) return;

            // Share the turn with the chest before solving the wrists, leaving hips and feet on the source pose.
            var flatFrom = point.Slide(Vector3.Up);
            var flatTo = (goal - rear).Slide(Vector3.Up);
            if (!flatFrom.IsZeroApprox() && !flatTo.IsZeroApprox())
            {
                var yaw = Mathf.Clamp(flatFrom.SignedAngleTo(flatTo, Vector3.Up) * 0.52f, -0.46f, 0.46f);
                _back.Turn(new Quaternion(Vector3.Up, yaw));
            }
            _applied = true;
            var rightShoulder = _right.Upper.Origin;
            var leftShoulder = _left.Upper.Origin;
            float rightLength = _right.MaxReach(), leftLength = _left.MaxReach();
            var solved = rear;
            var turn = Quaternion.Identity;
            var spacing = lead - rear;
            // Refining around the feasible grip also handles targets beyond full extension.
            for (int i = 0; i < 3; i++)
            {
                if (goal.DistanceSquaredTo(solved) < 0.0001f) break;
                turn = GodotNpcShieldClash.Arc(point, goal - solved);
                solved = SharedGrip(goal - turn * point, rightShoulder, rightLength,
                    leftShoulder - turn * spacing, leftLength);
            }
            _right.Place(solved, turn * rightRotation);
            _left.Place(solved + turn * spacing, turn * leftRotation);
            LastGapMeters = TipWorld.DistanceTo(target);
        }

        // Both wrist destinations receive one rigid transform. The rear grip must lie inside both reach spheres.
        private static Vector3 SharedGrip(Vector3 wanted, Vector3 a, float ra, Vector3 b, float rb)
        {
            var onA = a + (wanted - a).LimitLength(ra);
            if (onA.DistanceSquaredTo(b) <= rb * rb) return onA;
            var onB = b + (wanted - b).LimitLength(rb);
            if (onB.DistanceSquaredTo(a) <= ra * ra) return onB;
            var axis = b - a;
            float distance = axis.Length();
            if (distance < 0.0001f) return onA;
            axis /= distance;
            if (distance >= ra + rb) return a + axis * ra;
            float along = (ra * ra - rb * rb + distance * distance) / (2f * distance);
            var center = a + axis * along;
            var radial = (wanted - center).Slide(axis);
            if (radial.IsZeroApprox()) radial = axis.Cross(Mathf.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right);
            return center + radial.Normalized() * Mathf.Sqrt(Mathf.Max(0f, ra * ra - along * along));
        }

        internal sealed class Joint
        {
            private readonly Skeleton3D _rig;
            private readonly int _parent;
            private Quaternion _before, _after;
            internal readonly int Bone;
            internal bool Valid => _parent >= 0;
            internal Vector3 Origin => _rig.ToGlobal(_rig.GetBoneGlobalPose(Bone).Origin);

            internal Joint(Skeleton3D rig, string name)
            {
                _rig = rig;
                Bone = rig.FindBone(name);
                _parent = Bone < 0 ? -1 : rig.GetBoneParent(Bone);
            }

            internal void BeginEdit() => _before = _rig.GetBonePoseRotation(Bone);
            internal void EndEdit() => _after = _rig.GetBonePoseRotation(Bone);

            internal void Restore()
            {
                // A source animation may already have written a newer sample to this joint.
                if (_rig.GetBonePoseRotation(Bone).IsEqualApprox(_after))
                    _rig.SetBonePoseRotation(Bone, _before);
            }

            internal void Turn(Quaternion worldRotation)
            {
                BeginEdit();
                var parent = (_rig.GlobalBasis * _rig.GetBoneGlobalPose(_parent).Basis)
                    .Orthonormalized().GetRotationQuaternion();
                _rig.SetBonePoseRotation(Bone, (parent.Inverse() * worldRotation * parent * _before).Normalized());
                EndEdit();
            }
        }

        internal sealed class Arm
        {
            private readonly Skeleton3D _rig;
            internal readonly Joint Upper, Wrist;
            private readonly Joint _elbow;
            internal bool Valid => Upper.Valid && _elbow.Valid && Wrist.Valid;
            internal Quaternion WorldRotation => (_rig.GlobalBasis * _rig.GetBoneGlobalPose(Wrist.Bone).Basis)
                .Orthonormalized().GetRotationQuaternion();

            internal Arm(Skeleton3D rig, string side)
            {
                _rig = rig;
                Upper = new Joint(rig, side + "Arm");
                _elbow = new Joint(rig, side + "ForeArm");
                Wrist = new Joint(rig, side + "Hand");
            }

            internal float MaxReach() => 0.998f * (Upper.Origin.DistanceTo(_elbow.Origin) + _elbow.Origin.DistanceTo(Wrist.Origin));

            internal void Place(Vector3 position, Quaternion rotation)
            {
                var shoulder = _rig.GetBoneGlobalPose(Upper.Bone).Origin;
                var elbow = _rig.GetBoneGlobalPose(_elbow.Bone).Origin;
                var wrist = _rig.GetBoneGlobalPose(Wrist.Bone).Origin;
                var bend = (elbow - shoulder).Slide((wrist - shoulder).Normalized());
                var localRotation = _rig.GlobalBasis.Orthonormalized().GetRotationQuaternion().Inverse() * rotation;
                Upper.BeginEdit(); _elbow.BeginEdit(); Wrist.BeginEdit();
                GodotSurvivorLegIk.Apply(_rig, Upper.Bone, _elbow.Bone, Wrist.Bone,
                    _rig.ToLocal(position), bend, localRotation.Normalized());
                Upper.EndEdit(); _elbow.EndEdit(); Wrist.EndEdit();
            }

            internal void Restore()
            {
                Wrist.Restore(); _elbow.Restore(); Upper.Restore();
            }
        }
    }
}
