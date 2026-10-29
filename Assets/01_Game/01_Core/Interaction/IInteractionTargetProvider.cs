// Scope: the registration contract every E-interact target implements (doors, NPCs, loot/KO bodies, containers, pickups).
using UnityEngine;

namespace Zombera.Interaction
{
    /// <summary>
    ///     One target family asked by <see cref="InteractionResolver" />. Implementations must be allocation-free
    ///     per call and must not cache a resolved Unity object across frames (pooled targets re-resolve).
    /// </summary>
    public interface IInteractionTargetProvider
    {
        /// <summary>Door 400, NPC 300, loot/KO body 250, container 200, pickup 100.</summary>
        int Priority { get; }

        /// <summary>"door", "npc", "loot_body", "ko_body", "container", "pickup".</summary>
        string Kind { get; }

        /// <summary>Hover: does this collider belong to the provider? Higher priority is asked first per hit.</summary>
        bool TryClaimHit(in RaycastHit hit, in InteractionQuery query, out InteractionCandidate candidate);

        /// <summary>Proximity: the provider's best target within <see cref="InteractionQuery.Reach" />.</summary>
        bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate);

        /// <summary>Act on a resolved candidate. Returning false leaves the legacy interact chain untouched.</summary>
        bool Execute(in InteractionCandidate candidate, in InteractionQuery query);
    }
}
