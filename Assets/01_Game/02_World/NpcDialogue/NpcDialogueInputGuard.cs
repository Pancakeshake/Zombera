// Scope: drives the dialogue overlay from the service, and owns Esc for it (execution order -100).
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Characters.DirectControl;
using Zombera.UI;

namespace Zombera.Social
{
    /// <summary>
    ///     The panel must consume Esc BEFORE <c>WorldHUDController.HandleEscapeHotkey</c> reads
    ///     <see cref="DirectControlRegistry.EscConsumedFrame" />, or the same press also opens the pause menu
    ///     (HUDManager acts in the same frame). Execution order -100 guarantees the stamp; stamp first, then
    ///     close/Resume in the same frame - the agreed direct-control contract.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class NpcDialogueInputGuard : MonoBehaviour
    {
        private WorldHUDController _hud;
        private bool _panelActive;

        private void Update()
        {
            var service = NpcDialogueService.Instance;
            if (service == null) return;

            if (service.IsOpen)
            {
                TickEsc(service);
                DrivePanel();
                return;
            }

            if (_panelActive)
            {
                _panelActive = false;
                if (_hud != null) _hud.TickNpcDialoguePanel();
            }
        }

        private void TickEsc(NpcDialogueService service)
        {
            if (!service.IsOpen) return;
            if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;

            DirectControlRegistry.EscConsumedFrame = Time.frameCount;
            service.Close();
        }

        private void DrivePanel()
        {
            if (_hud == null) _hud = FindFirstObjectByType<WorldHUDController>(FindObjectsInactive.Include);
            if (_hud == null) return;

            _hud.TickNpcDialoguePanel();
            _panelActive = true;
        }
    }
}
