// Scope: the faction a generated civilian or survivor belongs to, and the faction id any profile resolves to. Unity-free so the offline Social lab links it.
using Zombera.Factions;

namespace Zombera.Social
{
    public static class NpcFactionIdentity
    {
        /// <summary>Generated civilians and survivors are survivor.neutral at the survivor.group tier (Cody, 2026-11-29),
        /// so the recruit gate can read a tier instead of seeing a faction without one.</summary>
        public static void StampGeneratedSurvivor(NpcProfile profile)
        {
            profile.FactionId = FactionIds.SurvivorNeutral;
            profile.BaseTierId = FactionTierIds.SurvivorGroup;
            profile.BaseRank = FactionRank.RankAndFile;
        }

        /// <summary>Crowd police are government at the police.officer tier (Cody, 2026-11-29).</summary>
        public static void StampPoliceOfficer(NpcProfile profile)
        {
            profile.FactionId = FactionIds.Government;
            profile.BaseTierId = FactionTierIds.PoliceOfficer;
            profile.BaseRank = FactionRank.RankAndFile;
        }

        /// <summary>Profile faction id (canonical) when set, else the legacy label -> real faction id (PLAN 5a). Militia has no faction asset yet.</summary>
        public static string FactionIdFor(NpcProfile profile)
        {
            if (profile != null && profile.HasFaction)
                return FactionIds.Canonical(profile.FactionId);

            var label = profile == null ? null : profile.Faction;
            if (string.Equals(label, "raiders", System.StringComparison.OrdinalIgnoreCase))
                return FactionIds.BanditRaiders;
            if (string.Equals(label, "militia", System.StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return FactionIds.SurvivorNeutral;
        }
    }
}
