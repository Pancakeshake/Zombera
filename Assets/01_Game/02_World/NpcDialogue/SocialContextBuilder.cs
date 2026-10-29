// Scope: fills SocialCheckContext from live Unity systems (PLAN 7 "Context sources"); ints/bools only in the core.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Environment;
using Zombera.Factions;
using Zombera.Interiors;
using Zombera.Systems;

namespace Zombera.Social
{
    public static class SocialContextBuilder
    {
        /// <summary>Reused across calls: FindNearbyEnemies returns this list, never a fresh one per tick.</summary>
        private static readonly List<Unit> EnemyBuffer = new List<Unit>(32);

        public static SocialCheckContext Build(Unit talker, NpcProfile profile, NpcSocialState state)
        {
            var context = SocialCheckContext.Create(profile, state, DaysSinceOutbreak());
            if (talker == null) return context;

            var stats = talker.Stats;
            if (stats != null)
            {
                // TODO(skills-patch): Charm/Intimidation do not exist in UnitStatKey yet. Negotiation stands in
                // for Charm and the Strength attribute for Intimidation until the skill patch lands.
                context = context.WithTalkerSkills(
                    stats.GetStatValue(UnitStatKey.Leadership),
                    stats.GetStatValue(UnitStatKey.Negotiation),
                    stats.GetStatValue(UnitStatKey.Negotiation),
                    stats.GetStatValue(UnitStatKey.Strength));
            }

            if (talker.TryGetComponent(out WeaponSystem weapons))
            {
                var drawn = weapons.EquippedWeapon != null && !weapons.IsSheathed;
                context.Armed = drawn;
                context.Drawn = drawn;
            }

            // TODO(weapons-p2): aiming and witnessed-theft need weapons-guns' query and stealth's WitnessLedger.
            context.Aiming = false;
            context.WitnessedTheft = false;

            context.FactionStanding = StandingFor(profile);
            context.ZombiesNear30 = CountEnemies(talker, 30f);
            context.ZombiesNear12 = CountEnemies(talker, 12f);
            context.PlayerOwnsHome = HouseRegistry.TryGetPlayerHome(out _);
            context.Day = DayNumber();
            context.DaysSinceOutbreak = DaysSinceOutbreak();
            context.WantedStars = 0;     // TODO(wanted): wanted-police supplies the star count.
            context.HasCurrency = HasCurrency(talker);
            context.SquadHasRoom = SquadManager.Instance == null || SquadManager.Instance.HasRoomForRecruit;
            return context;
        }

        private static bool HasCurrency(Unit talker)
        {
            var service = NpcDialogueService.Instance;
            if (service == null || talker == null) return false;

            return service.CashService.HasCurrency(talker);
        }

        /// <summary>Adds the per-option repeat pressure (PLAN 7: -15 chance per repeat on the same day).</summary>
        public static SocialCheckContext ForOption(SocialCheckContext context, NpcSocialState state, SocialOptionDefinition option,
            NpcTalkable npc)
        {
            var copy = context;
            var lastDay = state.LastAskDay(option.Id);
            copy.RepeatCountToday = lastDay >= 0 && lastDay == context.Day ? 1 : 0;
            copy.AlreadyFollowing = npc != null && npc.GetComponent<NpcFollower>() != null;
            return copy;
        }

        public static int DaysSinceOutbreak()
        {
            var days = OutbreakGate.CurrentDay - OutbreakGate.OutbreakStartDay + 1;
            return days < 0 ? 0 : days;
        }

        public static int DayNumber()
        {
            var clock = DayNightController.Instance;
            return clock != null ? clock.DayNumber : 1;
        }

        /// <summary>PLAN 7 fail flavour: scared first, then angry, else refuse.</summary>
        public static FailFlavour ResolveFlavour(NpcProfile profile, NpcSocialState state, in SocialCheckContext context)
        {
            if (context.Fear >= SocialTuning.FearScaredThreshold || context.Aiming) return FailFlavour.Scared;

            var angry = (profile != null && profile.HasTrait("hot-headed"))
                       || state.Annoyance >= SocialTuning.AnnoyanceAngryThreshold
                       || state.Trust <= SocialTuning.TrustAngryThreshold;
            return angry ? FailFlavour.Angry : FailFlavour.Refuse;
        }

        /// <summary>Profile faction label -> real faction id (PLAN 5a). Militia has no faction asset yet.</summary>
        public static string FactionIdFor(NpcProfile profile)
        {
            var label = profile == null ? null : profile.Faction;
            if (string.Equals(label, "raiders", System.StringComparison.OrdinalIgnoreCase))
                return FactionIds.BanditRaiders;
            if (string.Equals(label, "militia", System.StringComparison.OrdinalIgnoreCase))
                return string.Empty;

            return FactionIds.SurvivorNeutral;
        }

        private static int StandingFor(NpcProfile profile)
        {
            var factionId = FactionIdFor(profile);
            if (string.IsNullOrEmpty(factionId)) return 0;

            var manager = FactionManager.Instance;
            return manager != null && manager.TryGetStanding(factionId, out var standing)
                ? standing.standingValue
                : 0;
        }

        private static int CountEnemies(Unit talker, float radius)
        {
            var manager = UnitManager.Instance;
            if (manager == null || talker == null) return 0;

            EnemyBuffer.Clear();
            manager.FindNearbyEnemies(talker, radius, EnemyBuffer);
            return EnemyBuffer.Count;
        }
    }
}
