// Scope: GameSaveData.npcSocialState - additive string beside populationState, absent in old saves.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Social
{
    /// <summary>
    ///     Priority 50 keeps it BELOW PlayerSaveProvider (100): the player's squad entries are captured first,
    ///     so a recruited NPC's npcKey is already on the member entry when the social payload is written.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NpcSocialSaveProvider : MonoBehaviour, ISaveProvider
    {
        private static bool _hasUnsavedChanges;

        public int Priority => 50;

        /// <summary>Told by the dialogue service whenever trust/fear/mood/cooldown state actually changed.</summary>
        public static void NotifyChanged()
        {
            _hasUnsavedChanges = true;
        }

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null || !_hasUnsavedChanges) return;

            var service = NpcDialogueService.Instance;
            saveData.npcSocialState = service != null && service.States != null ? service.States.Capture() : string.Empty;
            _hasUnsavedChanges = false;
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null) return;

            var service = NpcDialogueService.EnsureInstalled();
            if (service == null || service.States == null) return;

            if (!service.States.Restore(saveData.npcSocialState, out var error))
            {
                Debug.LogWarning("[NpcSocialSaveProvider] Ignoring unreadable npcSocialState: " + error, this);
            }

            _hasUnsavedChanges = false;
        }

        /// <summary>Test seam: a fresh provider must report clean so a capture is not skipped.</summary>
        public static void ResetDirtyForTests()
        {
            _hasUnsavedChanges = false;
        }
    }
}
