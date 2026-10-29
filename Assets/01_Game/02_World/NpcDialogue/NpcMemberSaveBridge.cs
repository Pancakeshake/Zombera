// Scope: the two additive SquadMemberSaveData fields (npcKey / npcProfileJson) - capture on save, seed on load.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Social
{
    /// <summary>
    ///     Keeps PlayerSaveProvider.Save/Load hunks to one line each. The loader spawns generic prefab clones
    ///     rather than rebuilding from population, so a recruit's identity must ride on the member entry.
    /// </summary>
    public static class NpcMemberSaveBridge
    {
        public static void Capture(Unit unit, SquadMemberSaveData data)
        {
            if (unit == null || data == null) return;

            var talkable = unit.GetComponent<NpcTalkable>();
            if (talkable == null) return;

            data.npcKey = talkable.Key.Format();

            var service = NpcDialogueService.Instance;
            var profile = service != null && service.Profiles != null
                ? service.Profiles.Get(talkable.Key, talkable.AuthoredProfile)
                : null;
            data.npcProfileJson = profile != null ? NpcProfileJson.Write(profile) : null;
        }

        /// <summary>Re-attaches the talkable and seeds the saved profile so the name and state survive a load.</summary>
        public static void Apply(Unit unit, SquadMemberSaveData data)
        {
            if (unit == null || data == null || string.IsNullOrEmpty(data.npcKey)) return;

            if (!NpcKey.TryParse(data.npcKey, out var key)) return;

            var talkable = unit.GetComponent<NpcTalkable>();
            if (talkable == null) talkable = unit.gameObject.AddComponent<NpcTalkable>();

            talkable.Configure(key.Prefix.ToString(), key.Value, "survivor", null);

            var service = NpcDialogueService.Instance;
            if (service == null || service.Profiles == null) return;

            if (NpcProfileJson.TryRead(data.npcProfileJson, out var profile, out _) && profile != null)
                service.Profiles.Seed(key, profile);
        }
    }
}
