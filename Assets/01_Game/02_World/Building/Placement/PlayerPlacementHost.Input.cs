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
        ///     The six B3 MVP rows, in hotkey order. The ids are the catalogue ids (BuildCatalog) - the brief's
        ///     short names 'barricade'/'crate' are `barricade_planks`/`storage_crate` here.
        /// </summary>
        private static readonly string[] MvpPieceIds =
        {
            "claim_flag", "wall", "gate_small", "barricade_planks", "workbench", "storage_crate"
        };

        private static readonly Key[] MvpPieceKeys =
        {
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6
        };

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

            HandlePieceHotkeys();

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

        /// <summary>1-6 pick the six MVP pieces, so B + number + click places a piece in three inputs.</summary>
        private void HandlePieceHotkeys()
        {
            if (Keyboard.current == null)
            {
                return;
            }

            for (var i = 0; i < MvpPieceKeys.Length; i++)
            {
                if (!Keyboard.current[MvpPieceKeys[i]].wasPressedThisFrame)
                {
                    continue;
                }

                TrySelectPiece(MvpPieceIds[i]);
                return;
            }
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

        /// <summary>
        /// Raises <see cref="PlacementConfirmed"/> for the current valid pose and commits the site. A failed
        /// commit leaves the ghost open so the player can retry.
        /// </summary>
        public bool TryConfirmPlacement()
        {
            if (!_buildModeActive || !_hasPose || _firstFailure != PlacementReason.None || _selectedDef == null)
            {
                return false;
            }

            var confirmed = new PlacementConfirmed(_selectedDef.Id, _selectedTier, _currentPose);
            PlacementConfirmed?.Invoke(confirmed);
            if (!CommitPlacement(confirmed))
            {
                return false;
            }

            // The site is real now; drop the ghost pose until the pointer moves so one click cannot place twice.
            ClearPose();
            return true;
        }
    }
}
