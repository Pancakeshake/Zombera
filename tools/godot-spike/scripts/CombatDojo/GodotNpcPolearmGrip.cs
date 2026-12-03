// Turns the displayed pole around its rear-hand grip during authored two-hand poses.
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcPolearmGrip
    {
        private readonly Skeleton3D _skeleton;
        private readonly Node3D _holder;
        private readonly Transform3D _rest, _metric;
        private readonly int _right, _left;
        private readonly Vector3 _shaftAxis, _palm;
        private Quaternion _correction = Quaternion.Identity;
        private float _weight;
        private bool _initialized;

        private GodotNpcPolearmGrip(Skeleton3D skeleton, BoneAttachment3D mount, Node3D holder, Marker3D tip, int left)
        {
            _skeleton = skeleton;
            _holder = holder;
            _rest = holder.Transform;
            _metric = ((Node3D)holder.GetParent()).Transform;
            _right = mount.BoneIdx;
            _left = left;
            _shaftAxis = (_rest.Basis * tip.Position).Normalized();
            _palm = SupportPalm(skeleton, left);
        }

        internal static GodotNpcPolearmGrip Bind(Skeleton3D skeleton, BoneAttachment3D mount)
        {
            var holder = mount?.GetNodeOrNull<Node3D>("WeaponMetricScaleRoot/WeaponGripHolder");
            var tip = holder?.GetNodeOrNull<Marker3D>("BladeTipSocket");
            var left = GodotWeaponGripModifier.FindLeftHandBone(skeleton);
            return tip != null && tip.Position.LengthSquared() > 0f && left >= 0 && mount.BoneIdx >= 0
                ? new GodotNpcPolearmGrip(skeleton, mount, holder, tip, left) : null;
        }

        private static Vector3 SupportPalm(Skeleton3D skeleton, int left)
        {
            if (GodotCharacterRigPool.TryResolveUmaBoneName(skeleton, "LeftHandFinger03_01", out var middle) &&
                GodotCharacterRigPool.TryResolveUmaBoneName(skeleton, "LeftHandFinger05_01", out var thumb))
            {
                var a = skeleton.GetBoneGlobalRest(skeleton.FindBone(middle)).Origin;
                var b = skeleton.GetBoneGlobalRest(skeleton.FindBone(thumb)).Origin;
                return skeleton.GetBoneGlobalRest(left).AffineInverse() * ((a + b) * 0.5f);
            }
            // Midpoint of the same knuckle roots on the shipped UMA male hand, in wrist-local units.
            return new Vector3(-1.83f, 7.03f, 0.76f);
        }

        internal void Apply(string clip, double elapsed)
        {
            var supported = clip is "KI_Pole_Idle" or "KI_Pole_Parry_Loop" or "KI_Pole_Parry_Hit" or
                "KI_Pole_Attack_1" or "KI_Pole_Attack_2" or "KI_Pole_Attack_3";
            var target = supported ? 1f : 0f;
            _weight = _initialized ? Mathf.MoveToward(_weight, target, (float)elapsed / 0.09f) : target;
            _initialized = true;
            if (_weight <= 0f) { _holder.Transform = _rest; return; }
            if (supported)
            {
                // Both hands come from this animation sample, independent of BoneAttachment's update order.
                var rear = _skeleton.GetBoneGlobalPose(_right) * _metric;
                var palm = _skeleton.GetBoneGlobalPose(_left) * _palm;
                var toPalm = rear.AffineInverse() * palm - _rest.Origin;
                if (toPalm.LengthSquared() > 0.001f)
                {
                    var aim = toPalm.Normalized();
                    var axis = _shaftAxis.Cross(aim);
                    var w = 1f + _shaftAxis.Dot(aim);
                    _correction = w > 0.00001f ? new Quaternion(axis.X, axis.Y, axis.Z, w).Normalized()
                        : new Quaternion(_rest.Basis.X.Normalized(), Mathf.Pi);
                }
            }
            var blend = Mathf.SmoothStep(0f, 1f, _weight);
            var turn = new Basis(Quaternion.Identity.Slerp(_correction, blend));
            _holder.Transform = new Transform3D(turn * _rest.Basis, _rest.Origin);
        }
    }
}
