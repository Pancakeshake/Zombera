// Salvage yield rules (PLAN.md §11): base range * condition * (0.6 + 0.4*Eased(level)),
// clamped per line to the source recipe's input requirement, plus prop-salvage tuning.
using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Crafting
{
    public struct SalvageYield
    {
        public string DefId;
        public int Qty;
    }

    public struct SalvageResult
    {
        public bool Found;
        public int LineCount;
        public int TotalQuantity;
    }

    public static class SalvageRules
    {
        public const float PropWorkMinutesMin = 20f;
        public const float PropWorkMinutesMax = 90f;
        public const float PropNoiseRadiusMin = 12f;
        public const float PropNoiseRadiusMax = 25f;
        public const string PropToolTagPrimary = "tool_hammer";
        public const string PropToolTagAlternative = "tool_break";

        /// <summary>Level multiplier applied to every rolled line: 0.6 at level 1, 1.0 at level 100.</summary>
        public static float YieldScale(float level)
        {
            return 0.6f + (0.4f * SkillProgressionCurve.Eased(level));
        }

        /// <summary>
        /// Rolls every line into <paramref name="buffer"/> (no allocation). <paramref name="capFor"/>
        /// returns the source recipe's input requirement for a defId; null or &lt;= 0 means uncapped.
        /// </summary>
        public static SalvageResult Roll(
            SalvageTable table,
            string defId,
            IReadOnlyList<string> tags,
            string propRole,
            float condition,
            float level,
            IRandomSource random,
            Func<string, int> capFor,
            SalvageYield[] buffer)
        {
            var result = new SalvageResult { Found = false, LineCount = 0, TotalQuantity = 0 };
            if (table == null || buffer == null || buffer.Length == 0)
            {
                return result;
            }

            SalvageSourceKind kind;
            List<SalvageLine> lines;
            if (!table.TryResolve(defId, tags, propRole, out kind, out lines) || lines == null)
            {
                return result;
            }

            result.Found = true;
            var conditionFactor = CraftRules.Clamp(condition, 0f, 1f);
            var scale = YieldScale(level) * conditionFactor;
            var written = 0;
            for (var i = 0; i < lines.Count && written < buffer.Length; i++)
            {
                var line = lines[i];
                var baseRoll = RollBase(line, random);
                var qty = (int)Math.Round(baseRoll * scale, MidpointRounding.AwayFromZero);
                var cap = capFor == null ? 0 : capFor(line.OutputDefId);
                if (cap > 0 && qty > cap)
                {
                    qty = cap;
                }

                if (qty < 0)
                {
                    qty = 0;
                }

                buffer[written] = new SalvageYield { DefId = line.OutputDefId, Qty = qty };
                written++;
                result.TotalQuantity += qty;
            }

            result.LineCount = written;
            return result;
        }

        /// <summary>50% of the equivalent craft XP.</summary>
        public static float SalvageXp(RecipeDef recipe, float level, float repeatMultiplier)
        {
            return 0.5f * CraftRules.XpForCraft(recipe, level, repeatMultiplier);
        }

        public static bool IsPropSalvageTool(string tag)
        {
            return string.Equals(tag, PropToolTagPrimary, StringComparison.Ordinal) ||
                   string.Equals(tag, PropToolTagAlternative, StringComparison.Ordinal);
        }

        public static float RollPropWorkMinutes(IRandomSource random)
        {
            return PropWorkMinutesMin + ((PropWorkMinutesMax - PropWorkMinutesMin) * Draw01(random));
        }

        public static float RollPropNoiseRadius(IRandomSource random)
        {
            return PropNoiseRadiusMin + ((PropNoiseRadiusMax - PropNoiseRadiusMin) * Draw01(random));
        }

        private static int RollBase(SalvageLine line, IRandomSource random)
        {
            var min = line.Min;
            var max = line.Max;
            if (min > max)
            {
                var swap = min;
                min = max;
                max = swap;
            }

            if (max <= 0)
            {
                return 0;
            }

            if (min < 0)
            {
                min = 0;
            }

            var span = (long)max - min + 1;
            var draw = (int)(Draw01(random) * span);
            var value = min + draw;
            return value > max ? max : value;
        }

        private static float Draw01(IRandomSource random)
        {
            if (random == null)
            {
                return 0f;
            }

            return CraftRules.Clamp(random.NextFloat01(), 0f, 0.9999999f);
        }
    }
}
