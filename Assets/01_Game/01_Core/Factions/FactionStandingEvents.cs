// FactionStandingEvents.cs
// Scope: the gameplay entry point that turns standing events into FactionManager standing changes.
// Quest and zombie-clear events have their own methods because they are clamped/capped differently.
// Summaries are static so a Report call allocates nothing.

using System;
using Zombera.Characters;
using Zombera.Core.Environment;

namespace Zombera.Factions
{
    /// <summary>Applies the design's weighted standing events to the player's per-faction standing.</summary>
    public static class FactionStandingEvents
    {
        private const string UnknownSummary = "standing: event";

        private static readonly string[] _summaries =
        {
            "standing: quest completed",
            "standing: quest failed",
            "standing: zombies cleared",
            "standing: member healed",
            "standing: bounty paid",
            "standing: intimidated",
            "standing: attacked",
            "standing: killed",
            "standing: assassination failed",
            "standing: theft from member",
            "standing: site theft or trespass"
        };

        private static FactionStandingTuning _tuning = FactionStandingTuning.CreateDefault();
        private static FactionStandingDailyCaps _caps = new();

        /// <summary>Replaces the tuning; null restores a fresh default instance.</summary>
        public static void SetTuning(FactionStandingTuning tuning)
        {
            _tuning = tuning == null ? FactionStandingTuning.CreateDefault() : tuning;
        }

        /// <summary>
        /// Reports one discrete event against <paramref name="factionId"/> and returns the delta; quest and
        /// zombie-clear kinds return 0 here (see <see cref="ReportQuest"/> and <see cref="ReportZombiesCleared"/>).
        /// </summary>
        public static int Report(
            StandingEventKind kind,
            string factionId,
            string victimTierId,
            FactionRank victimRank)
        {
            factionId = FactionIds.Canonical(factionId);
            if (string.IsNullOrWhiteSpace(factionId)) return 0;
            if (string.Equals(factionId, FactionIds.PlayerColony, StringComparison.Ordinal)) return 0;
            if (kind == StandingEventKind.QuestCompleted
                || kind == StandingEventKind.QuestFailed
                || kind == StandingEventKind.ZombiesCleared)
                return 0;

            int delta;
            if (kind == StandingEventKind.MemberHealed)
            {
                delta = _caps.AddHeal(factionId, GameEnvironment.DayNumber, _tuning);
            }
            else
            {
                delta = FactionStandingMath.Delta(_tuning, kind, victimTierId, victimRank);
            }

            Apply(factionId, delta, SummaryFor(kind));
            return delta;
        }

        /// <summary>Resolves the victim's faction, tier and rank, then reports the event.</summary>
        public static int ReportFor(StandingEventKind kind, Unit victim)
        {
            if (victim == null) return 0;

            var factionId = FactionManager.HasInstance
                ? FactionManager.Instance.ResolveFactionId(victim)
                : null;

            if (!FactionRankSources.TryGet(victim, out var baseTierId, out var rank))
            {
                baseTierId = null;
                rank = FactionRank.RankAndFile;
            }

            return Report(kind, factionId, baseTierId, rank);
        }

        /// <summary>Reports a completed or failed quest; the magnitude is clamped by the tuning.</summary>
        public static int ReportQuest(string factionId, bool completed, int amount)
        {
            factionId = FactionIds.Canonical(factionId);
            if (string.IsNullOrWhiteSpace(factionId)) return 0;
            if (string.Equals(factionId, FactionIds.PlayerColony, StringComparison.Ordinal)) return 0;

            var kind = completed ? StandingEventKind.QuestCompleted : StandingEventKind.QuestFailed;
            var delta = FactionStandingMath.QuestDelta(_tuning, completed, amount);
            Apply(factionId, delta, SummaryFor(kind));
            return delta;
        }

        /// <summary>Reports zombie clears, limited by the tuning's zombie daily cap.</summary>
        public static int ReportZombiesCleared(string factionId, int kills)
        {
            factionId = FactionIds.Canonical(factionId);
            if (string.IsNullOrWhiteSpace(factionId)) return 0;
            if (string.Equals(factionId, FactionIds.PlayerColony, StringComparison.Ordinal)) return 0;

            var delta = _caps.AddZombieKills(factionId, kills, GameEnvironment.DayNumber, _tuning);
            Apply(factionId, delta, SummaryFor(StandingEventKind.ZombiesCleared));
            return delta;
        }

        /// <summary>Test/teardown only: fresh tuning and fresh daily caps.</summary>
        public static void ResetForTests()
        {
            _tuning = FactionStandingTuning.CreateDefault();
            _caps = new FactionStandingDailyCaps();
        }

        private static void Apply(string factionId, int delta, string summary)
        {
            if (delta == 0) return;
            if (!FactionManager.HasInstance) return;

            FactionManager.Instance.AdjustStanding(factionId, delta, summary);
        }

        private static string SummaryFor(StandingEventKind kind)
        {
            var index = (int)kind;
            if (index < 0 || index >= _summaries.Length) return UnknownSummary;
            return _summaries[index];
        }
    }
}
