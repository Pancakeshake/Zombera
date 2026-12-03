// Presents the incoming side of the shield and lets the authored parry take its weight.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcSwordParryGuard
    {
        private readonly GodotNpcShieldClash.Mount _shield;
        private readonly GodotNpcSpearReach.Arm _arm;
        private readonly int[] _joints, _parents;
        private readonly Quaternion[] _source = new Quaternion[3], _written = new Quaternion[3];
        private readonly Vector3[] _points = new Vector3[2], _normals = new Vector3[2];
        private int _side;
        private float _weight;
        private double _impact = double.NegativeInfinity;
        private Vector3 _blockWrist, _incoming, _tilt;
        private Quaternion _blockRotation;
        private bool _applied, _blockApplied, _selectSide = true;
        internal bool BlockActive { get; private set; }

        internal Transform3D ShieldWorld => _shield.World;
        internal Vector3 FacePointWorld => ShieldWorld * _points[_side];
        internal Vector3 FaceNormalWorld => (ShieldWorld.Basis * _normals[_side]).Normalized();

        private GodotNpcSwordParryGuard(GodotNpcShieldClash.Mount shield, int[] joints)
        {
            _shield = shield;
            _arm = new GodotNpcSpearReach.Arm(shield.Rig, "Left");
            _joints = joints;
            _parents = Array.ConvertAll(joints, shield.Rig.GetBoneParent);
            for (int i = 0; i < 2; i++)
            {
                // Land outside the 8.5 cm boss on the nearer upper quadrant of the physical plate.
                var xy = new Vector3(i == 0 ? -0.175f : 0.175f, 0.09f, -1f);
                _points[i] = Surface(xy);
                var dx = Surface(xy + Vector3.Right * 0.004f) - Surface(xy - Vector3.Right * 0.004f);
                var dy = Surface(xy + Vector3.Up * 0.004f) - Surface(xy - Vector3.Up * 0.004f);
                _normals[i] = dx.Cross(dy).Normalized();
            }
        }

        internal static GodotNpcSwordParryGuard Bind(Node3D shieldRoot)
        {
            if (shieldRoot == null) return null;
            var rig = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(shieldRoot);
            var shield = GodotNpcShieldClash.Mount.Bind(rig, true);
            if (shield == null) return null;
            int[] joints = { rig.FindBone("LeftArm"), rig.FindBone("LeftForeArm"), rig.FindBone("LeftHand") };
            if (Array.Exists(joints, b => b < 0 || rig.GetBoneParent(b) < 0)) return null;
            var guard = new GodotNpcSwordParryGuard(shield, joints);
            return guard._normals[0].LengthSquared() > 0.9f && guard._normals[1].LengthSquared() > 0.9f ? guard : null;
        }

        private Vector3 Surface(Vector3 probe) =>
            _shield.Surface.TryLimitTip(probe, 1f, out var point) ? point : Vector3.Zero;

        internal void Capture(double eventTime)
        {
            _impact = eventTime;
            BlockActive = false;
        }

        internal void CaptureBlock(double eventTime, Vector3 attackerWorld)
        {
            SelectSide(ShieldWorld, attackerWorld);
            _blockWrist = _arm.Wrist.Origin;
            _blockRotation = _arm.WorldRotation;
            _incoming = (attackerWorld - FacePointWorld).Normalized();
            if (_incoming.IsZeroApprox()) _incoming = FaceNormalWorld;
            _tilt = Vector3.Up.Cross(_incoming).Normalized();
            _impact = eventTime;
            BlockActive = true;
        }

        internal void Restore()
        {
            if (_blockApplied)
            {
                _arm.Restore();
                _blockApplied = false;
            }
            if (!_applied) return;
            for (int i = 0; i < _joints.Length; i++)
                if (Mathf.Abs(_shield.Rig.GetBonePoseRotation(_joints[i]).Dot(_written[i])) > 0.999999f)
                    _shield.Rig.SetBonePoseRotation(_joints[i], _source[i]);
            _applied = false;
        }

        internal void Cancel()
        {
            Restore();
            _selectSide = true;
            _weight = 0f;
            _impact = double.NegativeInfinity;
            BlockActive = false;
        }

        internal void Apply(Vector3 attackerWorld, float approach, double renderTime, double dt)
        {
            Restore();
            float age = (float)Math.Max(0.0, renderTime - _impact);
            if (BlockActive) { ApplyBlock(age); return; }
            if (double.IsFinite(_impact))
            {
                if (age >= 0.14f) { Cancel(); return; }
                _weight = 1f - Mathf.SmoothStep(0.05f, 0.14f, age);
            }
            else
            {
                float follow = 1f - MathF.Exp(-32f * (float)Math.Max(0.0, dt));
                _weight = Mathf.Lerp(_weight, Mathf.Clamp(approach, 0f, 1f), follow);
            }
            if (_weight < 0.001f) { _selectSide = true; return; }
            var shieldWorld = ShieldWorld;
            SelectSide(shieldWorld, attackerWorld);
            var direction = (attackerWorld - shieldWorld.Origin).Normalized();
            if (direction.IsZeroApprox()) return;
            // The stock hit already lowers the wrist 8 cm. Release the small reach ahead of it.
            var reach = 0.085f * _weight * (double.IsFinite(_impact) ? 1f - Mathf.SmoothStep(0f, 0.07f, age) : 1f);
            var elbowToHand = Origin(2) - Origin(1);
            Turn(1, GodotNpcShieldClash.Arc(elbowToHand, elbowToHand + direction * reach));
            Turn(0, FaceTurn(direction, 0.38f, 14f));
            Turn(2, FaceTurn(direction, 0.86f, 24f));
            _applied = true;
        }

        private void ApplyBlock(float age)
        {
            const float release = 0.23f;
            if (age >= release) { Cancel(); return; }
            // The counter begins on the next tick. Give only the shield arm a short independent recovery.
            float load = Mathf.SmoothStep(0f, 0.055f, age);
            float hold = 1f - Mathf.SmoothStep(0.065f, release, age);
            var wrist = _blockWrist - (_incoming * 0.043f + Vector3.Up * 0.008f) * load;
            var rotation = _blockRotation;
            if (!_tilt.IsZeroApprox()) rotation = new Quaternion(_tilt, -0.07f * load) * rotation;
            _arm.Place(_arm.Wrist.Origin.Lerp(wrist, hold), _arm.WorldRotation.Slerp(rotation, hold));
            _blockApplied = true;
        }

        private void SelectSide(Transform3D shield, Vector3 attacker)
        {
            if (!_selectSide) return;
            _side = (shield.AffineInverse() * attacker).X < 0f ? 0 : 1;
            _selectSide = false;
        }

        private Quaternion FaceTurn(Vector3 direction, float share, float limitDegrees)
        {
            var turn = GodotNpcShieldClash.Arc(FaceNormalWorld, direction);
            var angle = turn.GetAngle();
            float fraction = angle > 0.0001f ? Mathf.Min(share, Mathf.DegToRad(limitDegrees) / angle) : 0f;
            return Quaternion.Identity.Slerp(turn, _weight * fraction);
        }

        private Vector3 Origin(int slot) => _shield.Rig.ToGlobal(_shield.Rig.GetBoneGlobalPose(_joints[slot]).Origin);

        private void Turn(int slot, Quaternion turn)
        {
            var rig = _shield.Rig;
            var rotation = (rig.GlobalBasis * rig.GetBoneGlobalPose(_parents[slot]).Basis).Orthonormalized().GetRotationQuaternion();
            _source[slot] = rig.GetBonePoseRotation(_joints[slot]);
            _written[slot] = (rotation.Inverse() * turn * rotation * _source[slot]).Normalized();
            rig.SetBonePoseRotation(_joints[slot], _written[slot]);
        }
    }
}
