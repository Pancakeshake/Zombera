using UnityEngine;
using UnityEngine.AI;
using Zombera.World.Crowd;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Owns the rider of one pooled traffic bike: the bike-local seat/bar/peg anchors, the rider body
    ///     instantiated once from the civilian catalog, and the cull toggle. The component lives on the
    ///     pooled bike instance, so the rider rides every pool Take/Return untouched and is destroyed with
    ///     the bike by <see cref="TrafficCarPool.DestroyAll" />.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrafficRiderAttachment : MonoBehaviour
    {
        private const string SeatAnchorName = "RiderSeat";
        private const string LeftBarAnchorName = "RiderBarLeft";
        private const string RightBarAnchorName = "RiderBarRight";
        private const string LeftPegAnchorName = "RiderPegLeft";
        private const string RightPegAnchorName = "RiderPegRight";
        private const string LeftKneeAnchorName = "RiderKneeLeft";
        private const string RightKneeAnchorName = "RiderKneeRight";

        private Transform _seat;
        private Transform _leftBar;
        private Transform _rightBar;
        private Transform _leftPeg;
        private Transform _rightPeg;
        private Transform _leftKnee;
        private Transform _rightKnee;
        private GameObject _rider;
        private AgentVisualView _view;
        private float _rootDropMeters;

        /// <summary>True once a rider body has been instantiated for this pooled bike.</summary>
        public bool HasRider => _rider != null;

        /// <summary>The rider body, or null until the catalog is loaded and the attachment has run.</summary>
        public GameObject Rider => _rider;

        /// <summary>Renderers/animator of the rider body, or null until a rider exists.</summary>
        public AgentVisualView View => _view;

        /// <summary>Seat anchor transform; the rider root is parented to it.</summary>
        public Transform Seat => _seat;

        /// <summary>Finds or creates the attachment on a pooled instance and refreshes its anchors.</summary>
        public static TrafficRiderAttachment Ensure(GameObject bike, TrafficRiderPolicy policy,
            in TrafficBikeBounds bounds)
        {
            if (bike == null || policy == null) return null;

            var attachment = bike.GetComponent<TrafficRiderAttachment>();
            if (attachment == null) attachment = bike.AddComponent<TrafficRiderAttachment>();
            attachment.Configure(policy, bounds);
            return attachment;
        }

        /// <summary>Creates (or moves) the anchors and records the rider root drop. Idempotent.</summary>
        public void Configure(TrafficRiderPolicy policy, in TrafficBikeBounds bounds)
        {
            if (policy == null) return;

            var anchors = policy.ResolveAnchors(bounds);
            _seat = EnsureAnchor(SeatAnchorName, anchors.Seat);
            _leftBar = EnsureAnchor(LeftBarAnchorName, anchors.LeftBar);
            _rightBar = EnsureAnchor(RightBarAnchorName, anchors.RightBar);
            _leftPeg = EnsureAnchor(LeftPegAnchorName, anchors.LeftPeg);
            _rightPeg = EnsureAnchor(RightPegAnchorName, anchors.RightPeg);
            _leftKnee = EnsureAnchor(LeftKneeAnchorName, anchors.LeftKneeHint);
            _rightKnee = EnsureAnchor(RightKneeAnchorName, anchors.RightKneeHint);
            _rootDropMeters = policy.RiderRootDropMeters;

            if (_rider != null) _rider.transform.localPosition = RootLocalPosition();
        }

        /// <summary>
        ///     Instantiates the rider body once under the seat anchor and makes it a rider rather than a
        ///     pedestrian: no agent, collider, rigidbody or civilian visual, root motion off and update-only
        ///     culling. Returns null when <paramref name="riderPrefab" /> is null or a rider already exists.
        /// </summary>
        public GameObject AttachRider(GameObject riderPrefab, RuntimeAnimatorController controller)
        {
            if (_rider != null || riderPrefab == null || _seat == null) return _rider;

            var rider = Instantiate(riderPrefab, _seat, false);
            rider.name = riderPrefab.name + "_Rider";
            rider.transform.localPosition = RootLocalPosition();
            rider.transform.localRotation = Quaternion.identity;

            StripPedestrianComponents(rider);
            var animator = ConfigureAnimator(rider, controller);
            if (animator != null)
            {
                // OnAnimatorIK is dispatched to the Animator's own GameObject, which UMA keeps on the root.
                var ikHost = animator.gameObject;
                var ik = ikHost.GetComponent<TrafficRiderIK>();
                if (ik == null) ik = ikHost.AddComponent<TrafficRiderIK>();
                ik.Bind(animator, _leftBar, _rightBar, _leftPeg, _rightPeg, _leftKnee, _rightKnee);
            }

            _rider = rider;
            // Cache the finished body (the UMA prefab builds its renderers during Instantiate) so the gate
            // path never searches the hierarchy per frame.
            _view = new AgentVisualView(rider);
            return rider;
        }

        /// <summary>Shows or hides the rider; the bike instance itself is never toggled here.</summary>
        public void SetRiderVisible(bool visible)
        {
            if (_rider == null || _rider.activeSelf == visible) return;
            _rider.SetActive(visible);
        }

        private Vector3 RootLocalPosition() => new(0f, -_rootDropMeters, 0f);

        private Transform EnsureAnchor(string anchorName, Vector3 localPosition)
        {
            var anchor = transform.Find(anchorName);
            if (anchor == null)
            {
                anchor = new GameObject(anchorName).transform;
                anchor.SetParent(transform, false);
            }

            anchor.localPosition = localPosition;
            anchor.localRotation = Quaternion.identity;
            return anchor;
        }

        private static void StripPedestrianComponents(GameObject rider)
        {
            Strip<NavMeshAgent>(rider, agent => agent.enabled = false);
            Strip<Collider>(rider, collider => collider.enabled = false);
            Strip<Rigidbody>(rider, body =>
            {
                body.isKinematic = true;
                body.detectCollisions = false;
            });
            Strip<CivilianVisual>(rider, visual => visual.enabled = false);
        }

        private static void Strip<T>(GameObject rider, System.Action<T> disable) where T : Component
        {
            var components = rider.GetComponentsInChildren<T>(true);
            for (var i = 0; i < components.Length; i++)
            {
                disable(components[i]);
                Destroy(components[i]);
            }
        }

        private static Animator ConfigureAnimator(GameObject rider, RuntimeAnimatorController controller)
        {
            var animator = rider.GetComponent<Animator>();
            if (animator == null) animator = rider.GetComponentInChildren<Animator>();
            if (animator == null) return null;

            if (controller != null) animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            return animator;
        }
    }
}
