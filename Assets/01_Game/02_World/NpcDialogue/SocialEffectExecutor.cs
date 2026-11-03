// Scope: turns a resolved SocialConsequence into world effects, XP, faction standing and the outcome event.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Economy;
using Zombera.Economy.Host;
using Zombera.Factions;
using Zombera.Systems;
using Zombera.World.Regions;

namespace Zombera.Social
{
    /// <summary>Published after consequences apply (PLAN 5e "Outcome event"), one per resolved option.</summary>
    public readonly struct SocialOutcomeEvent : IGameEvent
    {
        public readonly SocialOutcomeEventData Data;
        public readonly GameObject Talker;
        public readonly GameObject Npc;

        public SocialOutcomeEvent(SocialOutcomeEventData data, GameObject talker, GameObject npc)
        {
            Data = data;
            Talker = talker;
            Npc = npc;
        }

        public string NpcKey => Data.NpcKey;
        public int PersonId => Data.PersonId;
        public string OptionId => Data.OptionId;
        public SocialOutcome Outcome => Data.Outcome;
        public bool Success => Data.Success;
    }

    public static class SocialEffectExecutor
    {
        private static RegionManager _regions;

        /// <summary>Applies XP, standing and the effect. Returns a short label for the probe, never null.</summary>
        public static string Execute(SocialEffect effect, NpcConversation conversation, in SocialConsequenceResult result)
        {
            if (conversation == null) return "None";

            var talker = conversation.Talker;
            var npc = conversation.Npc;

            AwardXp(talker, result.Xp, result.XpCount);
            ApplyStanding(conversation.Profile, result.StandingDelta);

            var label = ExecuteEffect(effect, conversation, in result);
            Publish(conversation, in result);
            return label;
        }

        private static string ExecuteEffect(SocialEffect effect, NpcConversation conversation, in SocialConsequenceResult result)
        {
            var npcUnit = conversation.Npc != null ? conversation.Npc.Unit : null;
            switch (effect)
            {
                case SocialEffect.Follow:
                    NpcFollower.Attach(npcUnit, conversation.Talker, SocialTuning.FollowDurationGameMinutes / 60f);
                    return "Follow";

                case SocialEffect.Recruit:
                    return Recruit(npcUnit, conversation);

                case SocialEffect.GiveCash:
                    var service = NpcDialogueService.Instance;
                    var paid = false;
                    var given = 0;
                    if (service != null)
                    {
                        paid = service.CashService.TryGiveFromNpc(conversation.KeyText, result.BegAmount,
                            conversation.Talker, out given);
                    }

                    return "GiveCash:" + given + (paid ? ":paid" : ":pending");

                case SocialEffect.Flee:
                    if (npcUnit != null && npcUnit.TryGetComponent(out NpcFollower follower)) Object.Destroy(follower);
                    conversation.ReleaseCrowdHold(CrowdTalkReleaseMode.Flee);
                    conversation.RequestClose();
                    return "Flee";

                case SocialEffect.EndTalk:
                    conversation.RequestClose();
                    return "EndTalk";

                case SocialEffect.Trade:
                    return Trade(npcUnit, conversation);

                default:
                    return "None";
            }
        }

        /// <summary>
        ///     P5a: opens money-trade's window, then closes the conversation. Open first so the window installs its
        ///     own direct-control suspension while the conversation still holds its own entry; closing the
        ///     conversation then removes only that entry (the window balances its own suspension when the trade
        ///     session closes). A null host is a refusal, so the click is never silent.
        /// </summary>
        private static string Trade(Unit npcUnit, NpcConversation conversation)
        {
            var economy = EconomyService.Instance;
            System.Func<LineOutcome> open = null;
            if (economy != null)
            {
                open = () => OpenTradeSession(economy, npcUnit, conversation);
            }

            var click = TradeClick.Run(open, conversation.SayTradeLine, conversation.RequestClose);
            return click.Opened ? "Trade:ok" : "Trade:refused:" + click.Line;
        }

        private static LineOutcome OpenTradeSession(EconomyService economy, Unit npcUnit, NpcConversation conversation)
        {
            var session = economy.Open(conversation.Talker, conversation.KeyText, npcUnit);
            if (session != null)
            {
                // The window now stays open after the conversation closes, so a crowd hold passes to it:
                // Resume when this session closes. A null session seam would release at once (see CrowdTalkHold).
                conversation.HandOffCrowdHold(new NpcConversation.EconomyTradeSessionSeam(economy, session));
                return LineOutcome.Open;
            }

            var refusal = economy.LastRefusal;
            if (refusal == TradeRefusal.None) refusal = TradeRefusal.InvalidOffer;
            return TradeRefusalLines.LineFor(refusal);
        }

        private static string Recruit(Unit npcUnit, NpcConversation conversation)
        {
            if (npcUnit == null) return "Recruit:refused:no npc";

            DetachFromRegion(npcUnit);
            if (!RecruitService.TryRecruit(npcUnit, conversation.Profile, out var reason))
                return "Recruit:refused:" + (reason ?? "unknown");

            conversation.RequestClose();
            return "Recruit:ok";
        }

        /// <summary>
        ///     Removes a recruited survivor from its region's runtime list so the next region transition does
        ///     not pool him. Lives here, not in RecruitService, because Zombera.Gameplay cannot see Region.
        /// </summary>
        private static void DetachFromRegion(Unit npcUnit)
        {
            if (npcUnit == null) return;

            var survivor = npcUnit.GetComponent<SurvivorController>();
            if (survivor == null) return;

            if (_regions == null) _regions = Object.FindFirstObjectByType<RegionManager>(FindObjectsInactive.Include);
            if (_regions == null) return;

            var regions = _regions.Regions;
            for (var i = 0; i < regions.Count; i++)
            {
                var runtime = regions[i]?.RuntimeSurvivors;
                if (runtime == null) continue;

                for (var j = runtime.Count - 1; j >= 0; j--)
                {
                    if (runtime[j] == survivor) runtime.RemoveAt(j);
                }
            }
        }

        private static void AwardXp(Unit talker, SocialXpAward[] awards, int count)
        {
            var stats = talker != null ? talker.Stats : null;
            if (stats == null || awards == null) return;

            for (var i = 0; i < count && i < awards.Length; i++)
            {
                stats.RecordStatExperience(StatKeyFor(awards[i].Skill), awards[i].Amount);
            }
        }

        private static void ApplyStanding(NpcProfile profile, int delta)
        {
            if (delta == 0) return;

            var factionId = SocialContextBuilder.FactionIdFor(profile);
            if (string.IsNullOrEmpty(factionId)) return;

            var manager = FactionManager.Instance;
            if (manager != null) manager.AdjustStanding(factionId, delta, "Conversation");
        }

        private static void Publish(NpcConversation conversation, in SocialConsequenceResult result)
        {
            if (conversation.LastCheck == null) return;

            var data = SocialOutcomeEventData.FromCheck(
                conversation.Key.Format(),
                conversation.Profile != null ? conversation.Profile.PersonId : -1,
                conversation.LastOptionId,
                conversation.LastCheck.Value);
            data.Outcome = conversation.LastOutcome;
            data.Success = result.Success;

            CoreEventBus.PublishGlobal(new SocialOutcomeEvent(
                data,
                conversation.Talker != null ? conversation.Talker.gameObject : null,
                conversation.Npc != null ? conversation.Npc.gameObject : null));
        }

        /// <summary>Social skill -> persisted stat key. TODO(skills-patch) maps Charm/Intimidation to their own keys.</summary>
        public static UnitStatKey StatKeyFor(SocialSkillId skill)
        {
            switch (skill)
            {
                case SocialSkillId.Negotiation:
                case SocialSkillId.Charm:
                    return UnitStatKey.Negotiation;
                case SocialSkillId.Intimidation:
                    return UnitStatKey.Strength;
                default:
                    return UnitStatKey.Leadership;
            }
        }
    }
}
