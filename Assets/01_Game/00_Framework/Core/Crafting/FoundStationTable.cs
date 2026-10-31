// Found-station recognition (PLAN.md section 8): maps a real prop/workbench prefab name to a station
// type id + tier. Pure C# 9 with no engine references. Case-insensitive substring rules, first rule
// wins; per-rule exclusion substrings stop near-name false hits (e.g. MicrowaveOven is not a stove).
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    /// <summary>One recognition rule; arrays are lower-case substrings.</summary>
    public sealed class FoundStationRule
    {
        public string RuleId;
        public string StationTypeId;
        public int Tier;
        public string[] Includes;
        public string[] Excludes;
    }

    /// <summary>Diagnostic outcome: matched rule/term, or the first rule an exclusion rejected.</summary>
    public struct FoundStationMatchInfo
    {
        public bool Matched;
        public string StationTypeId;
        public int Tier;
        public string RuleId;
        public string MatchedTerm;
        public bool Rejected;
        public string RejectedBy;
        public string RejectedRuleId;
    }

    public static class FoundStationTable
    {
        private static readonly FoundStationRule[] RuleTable =
        {
            new FoundStationRule
            {
                RuleId = "cooking_stove",
                StationTypeId = StationTypes.CookingStove,
                Tier = 1,
                Includes = new[] { "stove", "oven", "cooker", "cooktop", "cook top", "range" },
                // A microwave oven is not a stove/range for cooking a meal; exhaust hoods and
                // cabinets share kitchen vocabulary but are not stations.
                Excludes = new[]
                {
                    "microwave", "exhaust", "hood", "cabinet", "fridge", "refrigerator",
                    "orange", "arrange", "strange"
                }
            },
            new FoundStationRule
            {
                RuleId = "workbench",
                StationTypeId = StationTypes.Workbench,
                Tier = 1,
                Includes = new[] { "workbench", "work bench" },
                // Signs/posters/shelf dressing are not a usable bench.
                Excludes = new[] { "sign", "poster", "wallmount", "shelf", "decor" }
            },
            new FoundStationRule
            {
                RuleId = "sewing_table",
                StationTypeId = StationTypes.SewingTable,
                Tier = 1,
                Includes = new[] { "sewing", "sew table", "sewing machine" },
                // A portable sewing kit/box is an item, not a station.
                Excludes = new[] { "kit", "box", "basket", "supplies" }
            }
        };

        public static IReadOnlyList<FoundStationRule> Rules
        {
            get { return RuleTable; }
        }

        /// <summary>Case-insensitive substring match; first non-excluded rule wins.</summary>
        public static bool TryMatch(string prefabName, out string stationTypeId, out int tier)
        {
            var info = Explain(prefabName);
            if (info.Matched)
            {
                stationTypeId = info.StationTypeId;
                tier = info.Tier;
                return true;
            }

            stationTypeId = null;
            tier = 0;
            return false;
        }

        /// <summary>Match plus why: the winning rule, or the first rule an exclusion blocked.</summary>
        public static FoundStationMatchInfo Explain(string prefabName)
        {
            var result = new FoundStationMatchInfo { StationTypeId = null, RuleId = null, MatchedTerm = null };
            if (string.IsNullOrEmpty(prefabName))
            {
                return result;
            }

            var lower = prefabName.ToLowerInvariant();
            for (var i = 0; i < RuleTable.Length; i++)
            {
                var rule = RuleTable[i];
                var term = FindFirst(lower, rule.Includes);
                if (term == null)
                {
                    continue;
                }

                var excluded = FindFirst(lower, rule.Excludes);
                if (excluded != null)
                {
                    if (!result.Rejected)
                    {
                        result.Rejected = true;
                        result.RejectedBy = excluded;
                        result.RejectedRuleId = rule.RuleId;
                    }

                    continue;
                }

                result.Matched = true;
                result.StationTypeId = rule.StationTypeId;
                result.Tier = rule.Tier;
                result.RuleId = rule.RuleId;
                result.MatchedTerm = term;
                return result;
            }

            return result;
        }

        private static string FindFirst(string haystack, string[] needles)
        {
            if (needles == null)
            {
                return null;
            }

            for (var i = 0; i < needles.Length; i++)
            {
                var needle = needles[i];
                if (!string.IsNullOrEmpty(needle) && haystack.IndexOf(needle, StringComparison.Ordinal) >= 0)
                {
                    return needle;
                }
            }

            return null;
        }
    }
}
