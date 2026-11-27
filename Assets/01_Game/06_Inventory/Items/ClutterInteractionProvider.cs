using UnityEngine;
using Zombera.Interaction;

namespace Zombera.Inventory
{
    /// <summary>Lets the shared interaction resolver target a visible authored pickup under the pointer.</summary>
    internal sealed class ClutterInteractionProvider : IInteractionTargetProvider
    {
        internal static readonly ClutterInteractionProvider Instance = new();

        public int Priority => 100;
        public string Kind => "pickup";

        public bool TryClaimHit(in RaycastHit hit, in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            if (query.Actor == null || hit.collider == null)
                return false;

            var pickup = hit.collider.GetComponent<ItemPickup>();
            if (pickup == null || !pickup.IsGeneratedClutter || !pickup.CanPickup)
                return false;

            var position = pickup.transform.position;
            var distance = (position - query.ActorPosition).magnitude;
            if (distance > query.Reach)
                return false;

            candidate = new InteractionCandidate { Target = pickup, Position = position, Distance = distance };
            return true;
        }

        public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            return false;
        }

        public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
        {
            if (query.Actor == null || candidate.Target is not ItemPickup pickup)
                return false;

            pickup.TryPickup(query.Actor.Inventory);
            return true;
        }
    }
}
