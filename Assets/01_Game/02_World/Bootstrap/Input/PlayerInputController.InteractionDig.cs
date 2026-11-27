#region

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Economy.Host;
using Zombera.Inventory;
using Zombera.Systems.Digging;
using Zombera.UI;

#endregion

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {

        private void CancelDigIfMoving()
        {
            if (diggingSystem != null && diggingSystem.IsDigging && unitController != null && unitController.IsMoving)
                diggingSystem.CancelDig();
        }


        private void HandleInteractInput()
        {
            if (Zombera.Interaction.InteractionResolver.HasPending) Zombera.Interaction.InteractionResolver.TickPending();

            if (!WasActionPressedThisFrame(interactAction, interactKey)) return;

            // A seat (vehicle) or other claimant takes E first, e.g. to exit the car.
            if (DirectControlInteractRouter.TryRoute(ResolveInteractRouteActor())) return;
            var actor = ResolveInteractionActor();
            if (TryInteractRegionalFerry(actor)) return;

            // A hovered door consumes E: toggle in reach, otherwise walk to its approach point and toggle on arrival.
            if (HandleHoveredDoorInteract()) return;

            // Shared resolver (P2): hover first, then proximity; providers are asked by priority.
            if (Zombera.Interaction.InteractionResolver.TryHandlePress(BuildInteractionQuery())) return;

            // Door takes priority when nearby; fall through to container if no door found.
            if (doorInteractor != null && doorInteractor.Interact()) return;
            if (TryInteractNearestItemPickup()) return;
            if (containerInteractor?.Interact() == true) return;
            EconomyService.Instance?.OpenNearbyRegionalTrade(actor);
        }


        private Unit ResolveInteractRouteActor()
        {
            return DirectControlRegistry.Current != null ? DirectControlRegistry.Current : playerUnit;
        }


        private bool TryInteractNearestItemPickup()
        {
            return EnsureItemPickupInteractorBound() && _typedItemPickupInteractor.Interact();
        }


        private bool EnsureItemPickupInteractorBound()
        {
            if (_typedItemPickupInteractor != null) return true;

            // Honor an inspector-assigned interactor first, then fall back to a local lookup.
            _typedItemPickupInteractor = itemPickupInteractor as ItemPickupInteractor;
            if (_typedItemPickupInteractor == null)
                _typedItemPickupInteractor = GetComponent<ItemPickupInteractor>();

            return _typedItemPickupInteractor != null;
        }


        private bool HandleDigInput(bool hasNearbyEnemies = false, bool pointerOverUi = false)
        {
            if (!rightClickDigEnabled || diggingSystem == null) return false;

            if (!TryReadSecondaryMouseButtonState(out var rightPressed, out var rightReleased, out _)) return false;

            var consumedRightClick = false;

            if (pointerOverUi)
            {
                if (rightReleased) diggingSystem.CancelDig();

                return false;
            }

            if (rightPressed)
            {
                // Combat takes priority over digging when enemies are nearby.
                var hasCombatTarget = hasNearbyEnemies || (requireNoCombatTarget && TryGetUnitHealthUnderCursor(out _));

                if (!hasCombatTarget)
                {
                    consumedRightClick = true;
                    ClearBowRangedCombatState(true);
                    if (TryGetGroundPoint(out var digPoint)) _ = diggingSystem.StartDig(digPoint);
                }
            }

            if (rightReleased) diggingSystem.CancelDig();

            return consumedRightClick;
        }
    }
}
