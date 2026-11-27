// Scope: rank stat bands per faction tier (PLAN §11d); a PersonRoll cell keeps the §9 background roll.
using System;
using Zombera.Core.Population;

namespace Zombera.Factions
{
    /// <summary>How a (tier, rank) cell gets its stat band.</summary>
    public enum RankBandKind
    {
        None = 0,
        PersonRoll = 1,
        Banded = 2
    }

    /// <summary>
    ///     The rank stat-band table (PLAN §11d): one row per (tier, rank); a missing row is
    ///     <see cref="RankBandKind.None" /> and a <see cref="RankBandKind.PersonRoll" /> cell keeps the §9 roll.
    /// </summary>
    public static class RankTierBands
    {
        /// <summary>Highest band max that can still be recruited; above it the rank is out of reach.</summary>
        public const int RecruitableMaxLevel = PersonSkills.MaxSpecialtyLevel;

        private readonly struct Row
        {
            public readonly string TierId;
            public readonly FactionRank Rank;
            public readonly RankBandKind Kind;
            public readonly int Min;
            public readonly int Max;

            public Row(string tierId, FactionRank rank, RankBandKind kind, int min, int max)
            {
                TierId = tierId;
                Rank = rank;
                Kind = kind;
                Min = min;
                Max = max;
            }
        }

        private static readonly Row[] Rows =
        {
            new Row(FactionTierIds.BanditAmateur, FactionRank.RankAndFile, RankBandKind.Banded, 1, 20),
            new Row(FactionTierIds.BanditAmateur, FactionRank.Lieutenant, RankBandKind.Banded, 20, 30),
            new Row(FactionTierIds.BanditThug, FactionRank.RankAndFile, RankBandKind.Banded, 15, 35),
            new Row(FactionTierIds.BanditThug, FactionRank.Lieutenant, RankBandKind.Banded, 35, 45),
            new Row(FactionTierIds.BanditRaider, FactionRank.RankAndFile, RankBandKind.Banded, 30, 50),
            new Row(FactionTierIds.BanditRaider, FactionRank.Lieutenant, RankBandKind.Banded, 50, 65),
            new Row(FactionTierIds.BanditWarband, FactionRank.RankAndFile, RankBandKind.Banded, 45, 65),
            new Row(FactionTierIds.BanditWarband, FactionRank.Lieutenant, RankBandKind.Banded, 60, 75),
            new Row(FactionTierIds.BanditWarband, FactionRank.Leader, RankBandKind.Banded, 90, 100),
            new Row(FactionTierIds.PoliceOfficer, FactionRank.RankAndFile, RankBandKind.Banded, 30, 50),
            new Row(FactionTierIds.PoliceOfficer, FactionRank.Lieutenant, RankBandKind.Banded, 45, 55),
            new Row(FactionTierIds.PoliceOfficer, FactionRank.Vice, RankBandKind.Banded, 50, 60),
            new Row(FactionTierIds.PoliceOfficer, FactionRank.Leader, RankBandKind.Banded, 60, 70),
            new Row(FactionTierIds.GovernmentArmy, FactionRank.RankAndFile, RankBandKind.Banded, 50, 60),
            new Row(FactionTierIds.GovernmentArmy, FactionRank.Lieutenant, RankBandKind.Banded, 60, 70),
            new Row(FactionTierIds.GovernmentArmy, FactionRank.Vice, RankBandKind.Banded, 75, 85),
            new Row(FactionTierIds.GovernmentArmy, FactionRank.Leader, RankBandKind.Banded, 95, 100),
            new Row(FactionTierIds.GovernmentSpecOps, FactionRank.RankAndFile, RankBandKind.Banded, 80, 90),
            new Row(FactionTierIds.GovernmentSpecOps, FactionRank.Lieutenant, RankBandKind.Banded, 90, 95),
            new Row(FactionTierIds.GovernmentSpecOps, FactionRank.Vice, RankBandKind.Banded, 100, 100),
            new Row(FactionTierIds.SurvivorDeserter, FactionRank.RankAndFile, RankBandKind.Banded, 40, 50),
            new Row(FactionTierIds.IronhavenResident, FactionRank.RankAndFile, RankBandKind.PersonRoll, 0, 0),
            new Row(FactionTierIds.IronhavenGuard, FactionRank.RankAndFile, RankBandKind.Banded, 20, 40),
            new Row(FactionTierIds.IronhavenGuard, FactionRank.Lieutenant, RankBandKind.Banded, 45, 59),
            new Row(FactionTierIds.IronhavenGuard, FactionRank.Leader, RankBandKind.Banded, 60, 80),
            new Row(FactionTierIds.SurvivorGroup, FactionRank.RankAndFile, RankBandKind.PersonRoll, 0, 0),
            new Row(FactionTierIds.SurvivorGroup, FactionRank.Lieutenant, RankBandKind.Banded, 20, 35)
        };

        /// <summary>Kind of the cell; unknown tier or a rank the tier does not have is None.</summary>
        public static RankBandKind GetKind(string tierId, FactionRank rank)
        {
            var index = FindIndex(tierId, rank);
            return index < 0 ? RankBandKind.None : Rows[index].Kind;
        }

        /// <summary>True only for a Banded cell; every other cell gives min = max = 0.</summary>
        public static bool TryGet(string tierId, FactionRank rank, out int min, out int max)
        {
            min = 0;
            max = 0;

            var index = FindIndex(tierId, rank);
            if (index < 0) return false;

            var row = Rows[index];
            if (row.Kind != RankBandKind.Banded) return false;

            min = row.Min;
            max = row.Max;
            return true;
        }

        /// <summary>
        ///     True for a PersonRoll cell, or a Banded cell whose max is at most
        ///     <see cref="RecruitableMaxLevel" />. None is refused on purpose (unknown tier, or a rank the tier
        ///     does not have), so bad data can never recruit a leader.
        /// </summary>
        public static bool IsRecruitable(string tierId, FactionRank rank)
        {
            var index = FindIndex(tierId, rank);
            if (index < 0) return false;

            var row = Rows[index];
            if (row.Kind == RankBandKind.PersonRoll) return true;
            if (row.Kind != RankBandKind.Banded) return false;

            return row.Max <= RecruitableMaxLevel;
        }

        private static int FindIndex(string tierId, FactionRank rank)
        {
            if (string.IsNullOrEmpty(tierId)) return -1;

            for (var i = 0; i < Rows.Length; i++)
            {
                if (Rows[i].Rank != rank) continue;
                if (string.Equals(Rows[i].TierId, tierId, StringComparison.Ordinal)) return i;
            }

            return -1;
        }
    }
}
