// Scope: the one gate that turns a world survivor into a squad member (cap + conversion + faction + roll).
using UnityEngine;
using Zombera.Characters;
using Zombera.Factions;
using Zombera.Systems;
using Zombera.World;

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

        /// <summary>Converts + registers <paramref name="npc" /> without a profile roll.</summary>
        public static bool TryRecruit(Unit npc, out string reason)
        {
            return TryRecruit(npc, null, out reason);
        }

        /// <summary>
        ///     Converts + registers <paramref name="npc" /> and applies <paramref name="profile" />'s person roll.
        ///     False with a UI-ready reason when it cannot. A profile whose base sub-group and rank are above the
        ///     recruitable level is refused before any conversion.
        /// </summary>
        public static bool TryRecruit(Unit npc, NpcProfile profile, out string reason)
        {
            if (!TryResolveRecruit(npc, out var survivor, out var squad, out reason)) return false;
            if (RecruitRankGate.Refuses(profile))
            {
                reason = RecruitRankGate.RefusalReason;
                return false;
            }

            var member = RecruitmentSystem.PrepareSquadMember(survivor);
            if (member == null)
            {
                reason = "Not open to that";
                return false;
            }

            RecruitStats.ApplyRoll(npc.Stats, profile, ProceduralWorldSession.WorldSeed);

            var faction = npc.GetComponent<FactionMember>();
            if (faction != null) faction.SetFactionId(FactionIds.PlayerColony);
            else npc.gameObject.AddComponent<FactionMember>().SetFactionId(FactionIds.PlayerColony);

            squad.RegisterMember(member);
            return true;
        }

        private static bool TryResolveRecruit(
            Unit npc, out SurvivorController survivor, out SquadManager squad, out string reason)
        {
            reason = null;
            survivor = null;
            squad = null;
            if (npc == null)
            {
                reason = "Nobody to ask";
                return false;
            }

            survivor = npc.GetComponent<SurvivorController>();
            if (survivor == null)
            {
                reason = "Not open to that";
                return false;
            }

            squad = SquadManager.Instance;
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

            if (squad.HasRoomForRecruit) return true;

            reason = "Squad full";
            return false;
        }
    }
}
