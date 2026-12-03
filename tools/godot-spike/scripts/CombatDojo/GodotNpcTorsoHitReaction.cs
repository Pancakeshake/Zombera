// Carries the interrupted stance into a directional torso hit, then releases it into the authored stagger.
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcTorsoHitReaction
    {
        private static readonly string[] JointNames = {
            "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
            "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
            "RightShoulder", "RightArm", "RightForeArm", "RightHand",
            "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase", "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase"
        };
        private const float LoadSeconds = 0.06f, ReleaseEndSeconds = 0.25f;
        private readonly Skeleton3D _rig;
        private readonly int[] _joints = new int[JointNames.Length];
        private readonly Transform3D[] _incomingPose = new Transform3D[JointNames.Length];
        private readonly Transform3D[] _authored = new Transform3D[JointNames.Length];
        private readonly int _back, _parent;
        private Vector3 _worldAxis;
        private double _startTime;
        private long _tick = -1;
        private bool _applied;

        internal GodotNpcTorsoHitReaction(Skeleton3D rig)
        {
            _rig = rig;
            for (int i = 0; i < _joints.Length; i++) _joints[i] = rig.FindBone(JointNames[i]);
            _back = rig.FindBone("LowerBack");
            _parent = _back >= 0 ? rig.GetBoneParent(_back) : -1;
        }

        internal void Capture(Vector3 incoming, double time, long tick)
        {
            if (_parent < 0) return;
            for (int i = 0; i < _joints.Length; i++)
                if (_joints[i] >= 0) _incomingPose[i] = _rig.GetBonePose(_joints[i]);
            _worldAxis = Vector3.Up.Cross(incoming).Normalized();
            _startTime = time;
            _tick = tick;
        }

        internal void Restore()
        {
            if (!_applied) return;
            for (int i = 0; i < _joints.Length; i++)
                if (_joints[i] >= 0) _rig.SetBonePose(_joints[i], _authored[i]);
            _applied = false;
        }

        internal void Apply(ArenaFighterState state, double time)
        {
            if (_tick < 0) return;
            float elapsed = (float)(time - _startTime);
            if (state?.Phase is not (MeleePhase.StaggerLight or MeleePhase.StaggerHeavy) ||
                state.LastReactionEnteredTick != _tick ||
                elapsed >= ReleaseEndSeconds)
            {
                _tick = -1;
                return;
            }
            var release = Mathf.SmoothStep(LoadSeconds, ReleaseEndSeconds, elapsed);
            for (int i = 0; i < _joints.Length; i++)
            {
                var joint = _joints[i];
                if (joint < 0) continue;
                _authored[i] = _rig.GetBonePose(joint);
                _rig.SetBonePose(joint, _incomingPose[i].InterpolateWith(_authored[i], release));
            }
            var parentBasis = (_rig.GlobalBasis * _rig.GetBoneGlobalPose(_parent).Basis).Orthonormalized();
            var axis = (parentBasis.Inverse() * _worldAxis).Normalized();
            var angle = Mathf.DegToRad(10f) * Mathf.SmoothStep(0f, LoadSeconds, elapsed) * (1f - release);
            var rotation = new Quaternion(axis, angle) * _rig.GetBonePoseRotation(_back);
            _rig.SetBonePoseRotation(_back, rotation.Normalized());
            _applied = true;
        }
    }
}
