// Rebindable BuildMenu/BuildRotate input plus the mouse-wheel step. Header: PlayerPlacementHost.cs.
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Zombera.Building;
using Zombera.Systems;

namespace Zombera.World.Placement
{
    public sealed partial class PlayerPlacementHost
    {
        /// <summary>
        /// Reads the two rebindable actions and the wheel. Runs from Update only while the host is enabled
        /// and the world state is allowed, so a disabled host never consumes B for the legacy bridge.
        /// </summary>
        private void HandleBuildInput()
        {
            EnsurePlayerInput();
            if (_playerInput == null)
            {
                return;
            }

            if (_playerInput.WasGameplayActionPressedThisFrame(PlayerInputController.InputActionNameBuildMenu))
            {
                ToggleBuildMode();
            }

            // Everything below is build-mode only: nothing is consumed while the mode is closed.
            if (!_buildModeActive)
            {
                return;
            }

            if (_playerInput.WasGameplayActionPressedThisFrame(PlayerInputController.InputActionNameBuildRotate))
            {
                RotateByStep(1);
            }

            HandleWheelRotation();

            if (CancelPressed())
            {
                ExitBuildMode();
                return;
            }

            HandleConfirmClick();
        }

        private void HandleWheelRotation()
        {
            if (Mouse.current == null)
            {
                return;
            }

            var scroll = Mouse.current.scroll.ReadValue().y;
            if (scroll > 0.01f)
            {
                RotateByStep(1);
            }
            else if (scroll < -0.01f)
            {
                RotateByStep(-1);
            }
        }

        private static bool CancelPressed()
        {
            if (Keyboard.current != null && Keyboard.current[Key.Escape].wasPressedThisFrame)
            {
                return true;
            }

            return Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
        }

        private void HandleConfirmClick()
        {
            if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame)
            {
                return;
            }

            if (IsPointerOverUi())
            {
                return;
            }

            TryConfirmPlacement();
        }

        private static bool IsPointerOverUi()
        {
            var eventSystem = EventSystem.current;
            return eventSystem != null && eventSystem.IsPointerOverGameObject();
        }

        /// <summary>Raises <see cref="PlacementConfirmed"/> for the current valid pose; never instantiates.</summary>
        public bool TryConfirmPlacement()
        {
            if (!_buildModeActive || !_hasPose || _firstFailure != PlacementReason.None || _selectedDef == null)
            {
                return false;
            }

            PlacementConfirmed?.Invoke(new PlacementConfirmed(_selectedDef.Id, _selectedTier, _currentPose));
            return true;
        }
    }
}
