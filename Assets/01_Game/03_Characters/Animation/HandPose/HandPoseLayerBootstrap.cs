using UnityEngine;
using Zombera.Characters.Riding;
using Zombera.Combat;

namespace Zombera.Characters.Animation.HandPose
{
    /// <summary>
    ///     Sits on the top HandPose R layer. Adds the driver only where it can resolve gameplay state:
    ///     a Unit with a WeaponSystem or a rider. Crowd civilians keep the layer's default pose.
    /// </summary>
    public sealed class HandPoseLayerBootstrap : StateMachineBehaviour
    {
        private static bool _loggedAdd;

        public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            if (animator == null || animator.GetComponent<HandPoseDriver>() != null)
            {
                return;
            }

            var unit = animator.GetComponentInParent<Unit>();
            if (unit == null)
            {
                return;
            }

            var hasWeapon = unit.GetComponentInChildren<WeaponSystem>(true) != null;
            if (!hasWeapon && !MountOccupancy.IsRiding(unit))
            {
                return;
            }

            animator.gameObject.AddComponent<HandPoseDriver>();
            if (_loggedAdd)
            {
                return;
            }

            _loggedAdd = true;
            Debug.Log("[HandPose] Added HandPoseDriver to a Unit with weapon or mount state.", animator);
        }
    }
}
