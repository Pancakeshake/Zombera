// Scope: one uGUI Button click -> one UI.Click, without touching a prefab or scene. Ticked only on left press and
// release frames; idle frames do no raycast and allocate nothing. The pure decision is in SfxUiClickRules.

#region

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Press/release detector for in-game uGUI Buttons. It records the Button under the pointer on left press and
    ///     reports a click on left release only when the release lands on that same Button and it is still active
    ///     and interactable. The hit is resolved with <c>GetComponentInParent&lt;Button&gt;()</c> on the top raycast
    ///     hit only, so a click on a Button's label counts and a graphic above the Button blocks it.
    /// </summary>
    internal sealed class SfxUiClickDetector
    {
        private readonly List<RaycastResult> _raycastResults = new(16);
        private PointerEventData _pointer;
        private EventSystem _pointerSystem;
        private int _pressedButtonId;
        private bool _hasPress;

        /// <summary>
        ///     Returns true once for a completed click. Call from a per-frame tick; the input checks are cheap and
        ///     the raycast runs only on the press and release frames.
        /// </summary>
        public bool Tick(bool gameplayActive)
        {
            var mouse = Mouse.current;
            if (mouse == null) return false;

            var pressed = mouse.leftButton.wasPressedThisFrame;
            var released = mouse.leftButton.wasReleasedThisFrame;
            if (!pressed && !released) return false;

            var button = FindButtonUnderPointer(mouse);
            if (pressed) RecordPress(button, gameplayActive);

            if (!released) return false;

            var releasedId = button != null ? button.GetInstanceID() : 0;
            var play = SfxUiClickRules.ShouldPlayOnRelease(
                _hasPress, _pressedButtonId, releasedId,
                button != null && button.isActiveAndEnabled,
                button != null && button.IsInteractable(), gameplayActive);

            _hasPress = false;
            _pressedButtonId = 0;
            return play;
        }

        private void RecordPress(Button button, bool gameplayActive)
        {
            _hasPress = button != null && SfxUiClickRules.ShouldRecordPress(
                gameplayActive, button.isActiveAndEnabled, button.IsInteractable());
            _pressedButtonId = _hasPress ? button.GetInstanceID() : 0;
        }

        private Button FindButtonUnderPointer(Mouse mouse)
        {
            var system = EventSystem.current;
            if (system == null) return null;

            if (_pointer == null || _pointerSystem != system)
            {
                _pointer = new PointerEventData(system);
                _pointerSystem = system;
            }

            _pointer.position = mouse.position.ReadValue();
            _raycastResults.Clear();
            system.RaycastAll(_pointer, _raycastResults);
            if (_raycastResults.Count == 0) return null;

            var top = _raycastResults[0].gameObject;
            return top != null ? top.GetComponentInParent<Button>() : null;
        }
    }
}
