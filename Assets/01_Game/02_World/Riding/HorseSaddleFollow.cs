// Scope: keeps the saddle object on the horse's chest bone and aimed along the back, as the pack's SaddleBind did.
using UnityEngine;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Late-frame saddle follow: the saddle sits on <see cref="_anchor" /> and looks at
    ///     <see cref="_aimAt" />, using the horse root's up as the roll reference, as the pack's LookAt
    ///     used world up (rolling by the chest bone's up seated the rider upside down in R3). Both are horse bones
    ///     (<c>Chest_Pull</c> and <c>Saddle_MCH_Back_end</c> in the LP horse). The tack transforms
    ///     RideableHorse uses are children of the followed saddle, so they move with it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HorseSaddleFollow : MonoBehaviour
    {
        private const float MinimumForwardSqrMagnitude = 1e-8f;

        [SerializeField] private Transform _anchor;
        [SerializeField] private Transform _aimAt;

        private void LateUpdate()
        {
            if (_anchor == null || _aimAt == null) return;

            var forward = _aimAt.position - _anchor.position;
            if (forward.sqrMagnitude < MinimumForwardSqrMagnitude) return;

            transform.position = _anchor.position;
            var parent = transform.parent;
            transform.rotation = Quaternion.LookRotation(forward, parent != null ? parent.up : Vector3.up);
        }
    }
}
