// Scope: builds the shared E-interact query for the resolver from the live actor, pointer and reach.
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Interaction;

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        private const float InteractionReachMeters = 2.5f;

        private InteractionQuery BuildInteractionQuery()
        {
            var query = new InteractionQuery
            {
                Actor = ResolveInteractionActor(),
                DirectMode = DirectControlRegistry.HasActive,
                Reach = InteractionReachMeters
            };

            if (query.Actor != null)
            {
                var actorTransform = query.Actor.transform;
                query.ActorPosition = actorTransform.position;
                query.ActorForward = actorTransform.forward;
            }

            var camera = worldCamera != null ? worldCamera : Camera.main;
            if (camera == null || Mouse.current == null || IsPointerOverUi()) return query;

            query.PointerRay = camera.ScreenPointToRay(Mouse.current.position.ReadValue());
            query.PointerValid = true;
            return query;
        }

        private Unit ResolveInteractionActor()
        {
            if (DirectControlRegistry.HasActive && DirectControlRegistry.Current != null)
            {
                return DirectControlRegistry.Current;
            }

            var squad = squadManager != null ? squadManager : SquadManager.Instance;
            if (squad != null && squad.SelectedMembers.Count > 0)
            {
                var member = squad.SelectedMembers[0];
                if (member != null && member.Unit != null) return member.Unit;
            }

            return playerUnit;
        }
    }
}
