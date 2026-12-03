// Keeps the polearm wielder's two-handed guard on the approaching face of an equipped shield.
using Godot;
using Arm = Zombera.GodotSpike.GodotNpcSpearReach.Arm;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcBashDeflection
    {
        private readonly Limb _left, _right;
        private Vector3 _offset;
        private bool _applied;

        internal GodotNpcBashDeflection(Skeleton3D rig)
        {
            _left = new Limb(rig, "Left");
            _right = new Limb(rig, "Right");
        }

        internal void Restore()
        {
            if (!_applied) return;
            _left.Arm.Restore();
            _right.Arm.Restore();
            _applied = false;
        }

        internal void Apply(Vector3 face, Vector3 outward, Vector3 across, Vector3 up,
            Vector2 halfSize, float weight, double dt, GodotNpcShieldSurface surface = null, Transform3D plateWorld = default)
        {
            Restore();
            if (!_left.Valid || !_right.Valid) return;
            if (weight <= 0f || halfSize.X <= 0f || halfSize.Y <= 0f || outward.IsZeroApprox())
            {
                Release(dt);
                return;
            }
            var plate = new Plate(face, outward.Normalized(), across.Normalized(), up.Normalized(), halfSize, surface,
                surface == null ? Transform3D.Identity : plateWorld.AffineInverse(), plateWorld.Basis.Z.Length());
            var need = Mathf.Max(_left.Pressure(plate), _right.Pressure(plate));
            // An impact transition can carry the previous deflection into the new base pose.
            // Measure the remaining penetration directly so that pose receives the correction once.
            Place(plate.Normal * need);
        }

        internal void Release(double dt)
        {
            Restore();
            if (_offset.IsZeroApprox()) return;
            Place(Decay(dt));
        }

        private Vector3 Decay(double dt) =>
            _offset.MoveToward(Vector3.Zero, 5.5f * _right.Length * Mathf.Max(0f, (float)dt));

        private void Place(Vector3 shift)
        {
            var distance = shift.Length();
            if (distance < 0.0001f) { _offset = Vector3.Zero; return; }
            var direction = shift / distance;
            distance = Mathf.Min(distance, Mathf.Min(_left.Room(direction), _right.Room(direction)));
            _offset = direction * distance;
            if (distance <= 0.0001f) return;
            // One translation preserves the hand spacing, wrist rotations and direction of the mounted spear.
            _left.Arm.Place(_left.Arm.Wrist.Origin + _offset, _left.Arm.WorldRotation);
            _right.Arm.Place(_right.Arm.Wrist.Origin + _offset, _right.Arm.WorldRotation);
            _applied = true;
        }

        private readonly record struct Plate(Vector3 Face, Vector3 Normal, Vector3 Across, Vector3 Up, Vector2 HalfSize,
            GodotNpcShieldSurface Surface, Transform3D ToLocal, float DepthScale)
        {
            internal float Depth(Vector3 position, float radius)
            {
                var delta = position - Face;
                var projected = new Vector2(delta.Dot(Across) / HalfSize.X, delta.Dot(Up) / HalfSize.Y);
                var edge = Mathf.Max(0f, (projected.Length() - 1f) * Mathf.Min(HalfSize.X, HalfSize.Y));
                if (edge >= radius) return 0f;
                var allowance = Mathf.Sqrt(Mathf.Max(0f, radius * radius - edge * edge));
                return Mathf.Max(0f, allowance - Clearance(position, delta, radius));
            }

            private float Clearance(Vector3 position, Vector3 delta, float radius)
            {
                if (Surface == null) return delta.Dot(Normal);
                var local = ToLocal * position;
                var depth = Surface.FrontDepth(local);
                if (!float.IsFinite(depth))
                {
                    // A cuff can overlap the rim with its centre just outside the plate.
                    var inward = delta.Slide(Normal).Normalized() * radius;
                    depth = Surface.FrontDepth(ToLocal * (position - inward));
                }
                return (local.Z - depth) * DepthScale;
            }
        }

        private sealed class Limb
        {
            private readonly Skeleton3D _rig;
            private readonly int _elbow, _knuckle, _tip;
            internal readonly Arm Arm;
            internal readonly float Length;
            internal bool Valid => Arm.Valid && _knuckle >= 0 && _tip >= 0;

            internal Limb(Skeleton3D rig, string side)
            {
                _rig = rig;
                Arm = new Arm(rig, side);
                _elbow = rig.FindBone(side + "ForeArm");
                _knuckle = rig.FindBone(side + "HandFinger03_01");
                _tip = rig.FindBone(side + "HandFinger03_03");
                Length = Arm.Valid ? Arm.MaxReach() : 0f;
            }

            private Vector3 Position(int bone) => _rig.ToGlobal(_rig.GetBoneGlobalPose(bone).Origin);

            internal float Pressure(Plate plate)
            {
                var wrist = Arm.Wrist.Origin;
                var elbow = Position(_elbow);
                var palm = plate.Depth(Position(_knuckle), 0.10f * Length);
                var finger = plate.Depth(Position(_tip), 0.065f * Length);
                var cuff = plate.Depth(wrist, 0.105f * Length);
                var sleeve = plate.Depth(wrist.Lerp(elbow, 0.48f), 0.12f * Length);
                return Mathf.Max(Mathf.Max(palm, finger), Mathf.Max(cuff, sleeve));
            }

            internal float Room(Vector3 direction)
            {
                var reach = Arm.Wrist.Origin - Arm.Upper.Origin;
                var along = reach.Dot(direction);
                var perpendicular = reach - along * direction;
                var available = Mathf.Sqrt(Mathf.Max(0f, Length * Length - perpendicular.LengthSquared()));
                return Mathf.Max(0f, available - along);
            }
        }
    }
}
