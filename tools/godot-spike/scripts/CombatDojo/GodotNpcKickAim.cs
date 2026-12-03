// Adapts the polearm fighter's authored high kick to the shield fighter's crouching pose.
using Godot;
using Joint = Zombera.GodotSpike.GodotNpcSpearReach.Joint;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcKickAim
    {
        // Actor-space direction and reach of the extended boot on UAL_Kick, measured against the shipped rig.
        private readonly Vector3 _strikeDirection;
        private readonly Joint _hip;
        private readonly float _shin, _reach;
        private Quaternion _turn = Quaternion.Identity;
        private bool _confirmed, _applied;
        internal int Swing { get; private set; } = -1;
        internal int Target { get; private set; } = -1;
        internal float RangeWeight { get; private set; }

        internal GodotNpcKickAim(Skeleton3D rig, bool female)
        {
            _hip = new Joint(rig, "RightUpLeg");
            var knee = rig.FindBone("RightLeg");
            var ankle = rig.FindBone("RightFoot");
            if (!_hip.Valid || knee < 0 || ankle < 0) return;
            var axis = rig.GetBoneGlobalRest(ankle).Origin - rig.GetBoneGlobalRest(knee).Origin;
            _shin = (rig.GlobalBasis * axis).Length();
            _reach = _shin * (female ? 2.372f : 2.448f);
            _strikeDirection = female ? new(0.0670f, 0.5836f, 0.8093f) : new(0.0954f, 0.5754f, 0.8123f);
        }

        internal void Begin(int swing, int target, float range)
        {
            Swing = swing;
            Target = target;
            _confirmed = false;
            _turn = Quaternion.Identity;
            // Inside the authored reach, advancing the sweep would bury the boot before the hit.
            RangeWeight = _shin > 0f ? Mathf.SmoothStep(_reach, _reach + 0.16f * _shin, range) : 0f;
        }

        internal void Confirm(Basis facing, Vector3 head)
        {
            _confirmed = true;
            _turn = RequiredTurn(facing, head);
        }

        internal void Apply(float phase, Basis facing, Vector3 head)
        {
            float weight = RangeWeight * Mathf.SmoothStep(0.22f, 0.38f, phase) * (1f - Mathf.SmoothStep(0.46f, 0.66f, phase));
            if (weight <= 0f || _shin <= 0f) return;
            if (!_confirmed && phase <= 0.46f) _turn = RequiredTurn(facing, head);
            if (_turn.IsEqualApprox(Quaternion.Identity)) return;
            _hip.Turn(Quaternion.Identity.Slerp(_turn, weight));
            _applied = true;
        }

        internal void Restore()
        {
            if (_applied) _hip.Restore();
            _applied = false;
        }

        private Quaternion RequiredTurn(Basis facing, Vector3 head)
        {
            if (_shin <= 0f) return Quaternion.Identity;
            var target = head + Vector3.Up * (0.24f * _shin) - _hip.Origin;
            var distance = target.Length();
            var radius = 0.38f * _shin;
            if (distance < 0.001f || target.Dot(facing.Z) <= 0f) return Quaternion.Identity;
            // Leave the arc alone when the edge of the boot already catches the head.
            var cosine = (_reach * _reach + distance * distance - radius * radius) / (2f * _reach * distance);
            var allowance = Mathf.Acos(Mathf.Clamp(cosine, -1f, 1f));
            var direction = facing * _strikeDirection;
            var angle = direction.AngleTo(target);
            var excess = Mathf.Clamp(angle - allowance, 0f, Mathf.DegToRad(18f));
            if (excess <= Mathf.DegToRad(1f)) return Quaternion.Identity;
            return Quaternion.Identity.Slerp(GodotNpcShieldClash.Arc(direction, target), excess / angle);
        }
    }
}
