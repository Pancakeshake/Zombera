// Fits the face of the equipped shield to a posed torso as the authored shove reaches it.
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcShieldBash
    {
        private readonly GodotNpcShieldClash.Mount _shield;
        private readonly GodotNpcSpearReach.Arm _arm;
        private readonly Skeleton3D _rig;
        private readonly int _hips;
        private readonly Vector3 _boss;
        private GodotNpcDuelFighter _target;
        private Vector3 _localContact, _before, _after;
        private bool _confirmed, _placed, _shifted, _fitFace;
        private float _weight, _clearance;

        private GodotNpcShieldBash(GodotNpcShieldClash.Mount shield, GodotNpcSpearReach.Arm arm, int hips, Vector3 boss)
        {
            _shield = shield;
            _arm = arm;
            _rig = shield.Rig;
            _hips = hips;
            _boss = boss;
        }

        internal static GodotNpcShieldBash Bind(Skeleton3D rig)
        {
            var mount = GodotNpcShieldClash.Mount.Bind(rig, true);
            if (mount == null || !mount.Surface.TryLimitTip(new Vector3(0f, 0f, -1f), 1f, out var boss)) return null;
            var arm = new GodotNpcSpearReach.Arm(rig, "Left");
            int hips = rig.FindBone("Hips");
            return arm.Valid && hips >= 0 ? new GodotNpcShieldBash(mount, arm, hips, boss) : null;
        }

        internal void Begin(GodotNpcDuelFighter opponent)
        {
            _target = null;
            _confirmed = false;
            _weight = 0f;
            if (opponent != null)
                BindSurface(opponent, opponent.HipPosition.Lerp(opponent.ChestFrame.Origin, 0.65f));
        }

        internal void Confirm(GodotNpcDuelFighter opponent, Vector3 simPoint)
        {
            if (_target != opponent) BindSurface(opponent, simPoint);
            _confirmed = _target == opponent;
            _fitFace = _confirmed;
        }

        private void BindSurface(GodotNpcDuelFighter target, Vector3 point)
        {
            if (!target.TryResolveTorsoContact(_shield.World * _boss, point, out var surface)) return;
            _target = target;
            _localContact = target.ChestFrame.AffineInverse() * surface;
            _fitFace = true;
        }

        internal void SetWeight(float weight) => _weight = weight;

        internal void OfferDeflection()
        {
            if (_weight < 0.2f || _target == null) return;
            _target.OfferShieldPressure(this, _shield.World.Origin.DistanceSquaredTo(_target.ChestFrame.Origin));
        }

        internal void Deflect(GodotNpcBashDeflection arms, double dt)
        {
            var plate = _shield.World;
            var scale = plate.Basis.Scale.Abs();
            var size = _shield.Surface.HalfSize * new Vector2(scale.X, scale.Y);
            var centre = plate * _boss;
            var outward = plate.Basis.Z.Normalized();
            // Defend the front of the shield while it is approaching; its back passes the
            // bearer's own body as the wrist turns out of the preceding pose.
            if (outward.Dot(_target.ChestFrame.Origin - centre) < -0.08f) { arms.Release(dt); return; }
            arms.Apply(centre, outward, plate.Basis.X, plate.Basis.Y, size, _weight, dt, _shield.Surface, plate);
        }

        internal void Apply()
        {
            if (_target == null || _weight <= 0f) return;
            var surface = _target.ChestFrame * _localContact;
            var forward = (_target.Root.GlobalPosition - _rig.GlobalPosition).Slide(Vector3.Up).Normalized();
            if (forward.IsZeroApprox()) return;
            var shield = _shield.World;
            var authored = _arm.Wrist.Origin;
            var basis = Basis.LookingAt(-forward, Vector3.Up);
            var desired = basis.GetRotationQuaternion();
            if (_fitFace || _weight > 0.40f)
            {
                var plateBasis = basis * Basis.FromScale(shield.Basis.Scale.Abs());
                var plate = new Transform3D(plateBasis, surface - plateBasis * _boss);
                _clearance = _target.ShieldClearance(plate, _shield.Surface);
                _fitFace = false;
            }
            var turn = desired * shield.Basis.Orthonormalized().GetRotationQuaternion().Inverse();
            var wrist = surface - turn * (shield * _boss - authored);
            wrist -= forward * (_clearance + (_confirmed ? -0.002f : 0.025f));
            var target = authored.Lerp(wrist, _weight);
            var rotation = Quaternion.Identity.Slerp(turn, _weight) * _arm.WorldRotation;
            ShiftWeight(target, forward);
            _arm.Place(target, rotation.Normalized());
            _placed = true;
        }

        private void ShiftWeight(Vector3 wrist, Vector3 forward)
        {
            var arm = wrist - _arm.Upper.Origin;
            var along = arm.Dot(forward);
            var reach = _arm.MaxReach();
            var lateral = arm - forward * along;
            var available = Mathf.Sqrt(Mathf.Max(0f, reach * reach - lateral.LengthSquared()));
            var shift = Mathf.Clamp(along - available, 0f, 0.38f);
            if (shift < 0.001f) return;
            var parent = _rig.GetBoneParent(_hips);
            var basis = parent >= 0 ? _rig.GlobalBasis * _rig.GetBoneGlobalPose(parent).Basis : _rig.GlobalBasis;
            _before = _rig.GetBonePosePosition(_hips);
            _after = _before + basis.Inverse() * (forward * shift);
            _rig.SetBonePosePosition(_hips, _after);
            _shifted = true;
        }

        internal void Restore()
        {
            if (_placed) _arm.Restore();
            if (_shifted && _rig.GetBonePosePosition(_hips).IsEqualApprox(_after))
                _rig.SetBonePosePosition(_hips, _before);
            _placed = _shifted = false;
        }
    }
}
