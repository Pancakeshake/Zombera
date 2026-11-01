#region

using UnityEngine.InputSystem;
using Zombera.UI.SettingsV2;

#endregion

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        // The default map definition lives in GameplayInputBindings so the settings page reads the same
        // actions, paths and composites the controller builds. interactKey/crouchKey/crawlKey still feed in.
        private InputActionMap CreateDefaultGameplayActionMap(InputActionAsset asset, string mapName)
        {
            return GameplayInputBindings.CreateGameplayMap(asset, mapName, interactKey, crouchKey, crawlKey);
        }

        // ── Binding Override Serialization ────────────────────────────

        private string SaveBindingOverridesAsJson()
        {
            if (gameplayInputActionAsset != null) return gameplayInputActionAsset.SaveBindingOverridesAsJson();
            return _runtimeGameplayActionMap != null ? _runtimeGameplayActionMap.SaveBindingOverridesAsJson() : null;
        }

        private void LoadBindingOverridesFromJson(string overridesJson)
        {
            if (string.IsNullOrWhiteSpace(overridesJson)) return;

            if (gameplayInputActionAsset != null)
            {
                gameplayInputActionAsset.LoadBindingOverridesFromJson(overridesJson);
                return;
            }

            _runtimeGameplayActionMap?.LoadBindingOverridesFromJson(overridesJson);
        }

        private void RemoveAllBindingOverrides()
        {
            if (gameplayInputActionAsset != null)
            {
                gameplayInputActionAsset.RemoveAllBindingOverrides();
                return;
            }

            _runtimeGameplayActionMap?.RemoveAllBindingOverrides();
        }
    }
}
