// Scope: GameSaveData.npcSocialState - additive string beside populationState, absent in old saves.
using UnityEngine;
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
        public int Priority => 50;

        /// <summary>
        ///     Always writes the live store. BuildSaveSnapshot starts from a fresh GameSaveData on every save, so
        ///     skipping the write when "nothing changed" lost every NPC on the second save and on any save after
        ///     a load. An absent service means this session never talked to an NPC: the payload is empty.
        /// </summary>
        public static void CaptureState(GameSaveData saveData, NpcSocialStateStore states)
        {
            if (saveData == null) return;

            saveData.npcSocialState = states != null ? states.Capture() : string.Empty;
        }

        /// <summary>
        ///     Replaces the live store with the payload, so NPCs from the slot that was open before do not
        ///     survive. A blank/old payload leaves the store empty; an unreadable one leaves it empty and warns.
        ///     The caller closes any open conversation, whose state object the replace discards.
        /// </summary>
        public static void RestoreState(GameSaveData saveData, NpcSocialStateStore states)
        {
            if (saveData == null || states == null) return;

            states.Clear();
            if (states.Restore(saveData.npcSocialState, out var error)) return;

            states.Clear();
            Debug.LogWarning("[NpcSocialSaveProvider] Ignoring unreadable npcSocialState: " + error);
        }

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;

            var service = NpcDialogueService.Instance;
            CaptureState(saveData, service != null ? service.States : null);
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null) return;

            var service = NpcDialogueService.EnsureInstalled();
            if (service == null || service.States == null) return;

            // The open conversation holds the state object the replace is about to discard.
            service.Close();
            RestoreState(saveData, service.States);
        }
    }
}
