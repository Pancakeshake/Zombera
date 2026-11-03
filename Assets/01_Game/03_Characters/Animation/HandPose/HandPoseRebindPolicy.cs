// Pure re-bind decision for HandPoseDriver. Kept free of UnityEngine so the offline suite can link it:
// UMA rebuilds (DynamicCharacterAvatar.SetAnimatorController destroys and re-adds the Animator) leave the
// driver's cached Animator destroyed, so the driver must look the Animator and layers up again.
namespace Zombera.Characters.Animation.HandPose
{
    public static class HandPoseRebindPolicy
    {
        /// <summary>
        ///     True when the driver must resolve its Animator and layer indices again.
        ///     A missing (destroyed) Animator always re-resolves; a controller swap always re-resolves;
        ///     unresolved layers retry only when the Animator's layer count changed, so a controller that
        ///     genuinely has no hand layers does not pay for a lookup every frame.
        /// </summary>
        public static bool ShouldResolve(
            bool animatorAlive,
            bool controllerChanged,
            bool layersResolved,
            int layerCount,
            int resolvedLayerCount)
        {
            if (!animatorAlive)
            {
                return true;
            }

            if (controllerChanged)
            {
                return true;
            }

            return !layersResolved && layerCount != resolvedLayerCount;
        }
    }
}
