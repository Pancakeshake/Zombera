using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     The rider's IK pass: both hands on the handlebar grips, both feet on the footpegs, and the knee
    ///     hints pulled outward so the chair-sit clip opens into a riding pose. Targets are the bike-local
    ///     anchor transforms owned by <see cref="TrafficRiderAttachment" />; nothing is allocated per frame.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrafficRiderIK : MonoBehaviour
    {
        private Animator _animator;
        private Transform _leftHand;
        private Transform _rightHand;
        private Transform _leftFoot;
        private Transform _rightFoot;
        private Transform _leftKnee;
        private Transform _rightKnee;

        /// <summary>Binds the animator and the six bike-space targets; safe to call again on a pooled body.</summary>
        public void Bind(Animator animator, Transform leftHand, Transform rightHand, Transform leftFoot,
            Transform rightFoot, Transform leftKnee, Transform rightKnee)
        {
            _animator = animator;
            _leftHand = leftHand;
            _rightHand = rightHand;
            _leftFoot = leftFoot;
            _rightFoot = rightFoot;
            _leftKnee = leftKnee;
            _rightKnee = rightKnee;
        }

        private void OnAnimatorIK(int layerIndex)
        {
            var animator = _animator;
            if (animator == null || _leftHand == null || _rightHand == null) return;
            if (_leftFoot == null || _rightFoot == null) return;

            ApplyHand(animator, AvatarIKGoal.LeftHand, _leftHand);
            ApplyHand(animator, AvatarIKGoal.RightHand, _rightHand);
            ApplyFoot(animator, AvatarIKGoal.LeftFoot, _leftFoot);
            ApplyFoot(animator, AvatarIKGoal.RightFoot, _rightFoot);

            ApplyKneeHint(animator, AvatarIKHint.LeftKnee, _leftKnee);
            ApplyKneeHint(animator, AvatarIKHint.RightKnee, _rightKnee);
        }

        private static void ApplyHand(Animator animator, AvatarIKGoal goal, Transform target)
        {
            animator.SetIKPositionWeight(goal, 1f);
            animator.SetIKPosition(goal, target.position);
        }

        private static void ApplyFoot(Animator animator, AvatarIKGoal goal, Transform target)
        {
            animator.SetIKPositionWeight(goal, 1f);
            animator.SetIKPosition(goal, target.position);
        }

        private static void ApplyKneeHint(Animator animator, AvatarIKHint hint, Transform target)
        {
            if (target == null) return;
            animator.SetIKHintPositionWeight(hint, 0.6f);
            animator.SetIKHintPosition(hint, target.position);
        }
    }
}
