// Scope: GameSaveData.npcSocialState - additive string beside populationState, absent in old saves.
using UnityEngine;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Social
{
    /// <summary>
    ///     Priority 110: restore BEFORE PlayerSaveProvider (100). OnLoad clears the profile registry, and
    ///     PlayerSaveProvider's load then seeds each recruited NPC's saved profile through NpcMemberSaveBridge.Apply.
    ///     At the old priority 50 the recruit seed was dropped on a cold launch: PlayerSaveProvider ran first
    ///     while NpcDialogueService.Instance was still null. Save order does not matter here; only the load does.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NpcSocialSaveProvider : MonoBehaviour, ISaveProvider
    {
        /// <summary>Must stay above PlayerSaveProvider (100): clear the registry before it seeds recruits.</summary>
        public const int LoadPriority = 110;

        public int Priority => LoadPriority;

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
        ///     The registry is cleared FIRST: PlayerSaveProvider re-seeds the saved recruit profiles after this,
        ///     so clearing later would wipe them. <see cref="NpcProfileRegistry.ClearForLoad" /> keeps the
        ///     cash-seeded markers, so a wallet restored with the slot is not seeded over.
        /// </summary>
        public static void RestoreState(GameSaveData saveData, NpcSocialStateStore states, NpcProfileRegistry profiles)
        {
            if (saveData == null || states == null) return;

            if (profiles != null) profiles.ClearForLoad();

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
            RestoreState(saveData, service.States, service.Profiles);
        }
    }
}
