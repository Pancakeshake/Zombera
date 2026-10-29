// Scope: the one gate that turns a world survivor into a squad member (cap + conversion + faction).
using UnityEngine;
using Zombera.Characters;
using Zombera.Factions;
using Zombera.Systems;

namespace Zombera.Social
{
    /// <summary>
    ///     Recruit entry point that works with no <see cref="RecruitmentSystem" /> instance in the scene.
    ///     The squad cap is enforced HERE only: <c>SquadManager.RegisterMember</c> must never refuse a member,
    ///     because startup and save-load spawns funnel through it.
    /// </summary>
    public static class RecruitService
    {
        private static bool _loggedMissingSquad;

        /// <summary>Converts + registers <paramref name="npc" />. False with a UI-ready reason when it cannot.</summary>
        public static bool TryRecruit(Unit npc, out string reason)
        {
            reason = null;
            if (npc == null)
            {
                reason = "Nobody to ask";
                return false;
            }

            var survivor = npc.GetComponent<SurvivorController>();
            if (survivor == null)
            {
                reason = "Not open to that";
                return false;
            }

            var squad = SquadManager.Instance;
            if (squad == null)
            {
                if (!_loggedMissingSquad)
                {
                    _loggedMissingSquad = true;
                    Debug.LogWarning("[RecruitService] No SquadManager in the scene; recruitment is unavailable.", npc);
                }

                reason = "No squad";
                return false;
            }

            if (!squad.HasRoomForRecruit)
            {
                reason = "Squad full";
                return false;
            }

            var member = RecruitmentSystem.PrepareSquadMember(survivor);
            if (member == null)
            {
                reason = "Not open to that";
                return false;
            }

            var faction = npc.GetComponent<FactionMember>();
            if (faction != null) faction.SetFactionId(FactionIds.PlayerColony);
            else npc.gameObject.AddComponent<FactionMember>().SetFactionId(FactionIds.PlayerColony);

            squad.RegisterMember(member);
            return true;
        }
    }
}
