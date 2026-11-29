// Crafting gate, XP and quality rules (PLAN.md §5). Pure maths; callers supply the random sample.
using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Crafting
{
    /// <summary>Station candidate handed to the gate: registry entry, or <see cref="Hand"/>.</summary>
    public struct StationContext
    {
        public string TypeId;
        public int Tier;
        public bool Present;

        public static StationContext Hand
        {
            get { return new StationContext { TypeId = StationTypes.None, Tier = 1, Present = true }; }
        }

        public static StationContext At(string typeId, int tier)
        {
            return new StationContext { TypeId = typeId, Tier = tier, Present = true };
        }

        public static StationContext Missing
        {
            get { return new StationContext { TypeId = "", Tier = 0, Present = false }; }
        }
    }

    /// <summary>Tool lookup seam. Return -1 when the tag is not held; tier 0 is a real improvised tool.</summary>
    public interface IToolProvider
    {
        int HighestToolTier(string tag);
    }

    public enum CraftBlockReason
    {
        None,
        UnknownRecipe,
        LevelTooLow,
        StationRequired,
        WrongStation,
        StationTierTooLow,
        MissingTool,
        ToolTierTooLow,
        MissingInputs,
        BillComplete,
        /// <summary>C6 repair: the chosen target instance is gone, moved out of reach, or absent.</summary>
        TargetMissing,
        /// <summary>Repair refused: the target is already at its condition ceiling (Director default, S2).</summary>
        TargetUndamaged
    }

    public static class CraftRules
    {
        public const float MinTrivialFalloff = 0.1f;
        public const float MaxTrivialFalloff = 1f;
        public const int MasterworkLevel = 50;

        /// <summary>Recipe gate only (level, station, tools) — inventory availability is not this method's job.</summary>
        public static bool CanCraft(
            RecipeDef recipe,
            float crafterLevel,
            StationContext station,
            IToolProvider tools,
            out CraftBlockReason reason)
        {
            reason = CraftBlockReason.None;
            if (recipe == null)
            {
                reason = CraftBlockReason.UnknownRecipe;
                return false;
            }

            if (crafterLevel < recipe.MinLevel)
            {
                reason = CraftBlockReason.LevelTooLow;
                return false;
            }

            if (!StationSatisfied(recipe.Station, station, out reason))
            {
                return false;
            }

            return ToolsSatisfied(recipe.Tools, tools, out reason);
        }

        private static bool StationSatisfied(StationReq requirement, StationContext station, out CraftBlockReason reason)
        {
            reason = CraftBlockReason.None;
            if (string.IsNullOrEmpty(requirement.TypeId) ||
                string.Equals(requirement.TypeId, StationTypes.None, StringComparison.Ordinal))
            {
                return true;
            }

            if (!station.Present)
            {
                reason = CraftBlockReason.StationRequired;
                return false;
            }

            if (!string.Equals(station.TypeId, requirement.TypeId, StringComparison.Ordinal))
            {
                reason = CraftBlockReason.WrongStation;
                return false;
            }

            if (station.Tier < requirement.MinTier)
            {
                reason = CraftBlockReason.StationTierTooLow;
                return false;
            }

            return true;
        }

        private static bool ToolsSatisfied(List<ToolLine> lines, IToolProvider tools, out CraftBlockReason reason)
        {
            reason = CraftBlockReason.None;
            if (lines == null || lines.Count == 0)
            {
                return true;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var held = tools == null ? -1 : tools.HighestToolTier(line.Tag);
                if (held < 0)
                {
                    reason = CraftBlockReason.MissingTool;
                    return false;
                }

                if (held < line.MinTier)
                {
                    reason = CraftBlockReason.ToolTierTooLow;
                    return false;
                }
            }

            return true;
        }

        /// <summary>Authored xpBase wins; otherwise clamp(2 + workMinutes/15, 1, 15).</summary>
        public static float XpBaseFor(RecipeDef recipe)
        {
            if (recipe == null)
            {
                return 1f;
            }

            if (recipe.XpBase > 0f)
            {
                return recipe.XpBase;
            }

            return Clamp(2f + (recipe.WorkMinutes / 15f), 1f, 15f);
        }

        /// <summary>clamp(1 - (level - minLevel - 20)/40, 0.1, 1).</summary>
        public static float TrivialFalloff(float level, int minLevel)
        {
            var raw = 1f - ((level - minLevel - 20f) / 40f);
            return Clamp(raw, MinTrivialFalloff, MaxTrivialFalloff);
        }

        public static float XpForCraft(RecipeDef recipe, float level, float repeatMultiplier)
        {
            if (recipe == null)
            {
                return 0f;
            }

            var repeat = repeatMultiplier < 0f ? 0f : repeatMultiplier;
            var trivial = recipe.TrivialFalloffEnabled
                ? TrivialFalloff(level, recipe.MinLevel)
                : 1f;
            return XpBaseFor(recipe) * trivial * repeat * PacingFor(recipe);
        }

        /// <summary>Catalog pacing multiplier; direct RecipeDef construction keeps the legacy 1x.</summary>
        private static float PacingFor(RecipeDef recipe)
        {
            var pacing = recipe.XpPacing;
            return pacing > 0f && !float.IsNaN(pacing) && !float.IsInfinity(pacing) ? pacing : 1f;
        }

        /// <summary>PLAN.md §5 score; <paramref name="noise"/> is the sampled U(-0.12,+0.12) term.</summary>
        public static float QualityScore(
            float level,
            float avgInputTier,
            int stationTier,
            int toolTier,
            int minLevel,
            float noise)
        {
            var eased = SkillProgressionCurve.Eased(level);
            var input = Clamp(avgInputTier, 0f, 4f) / 4f;
            var station = (Clamp(stationTier, 1, 3) - 1f) / 2f;
            var tool = Clamp(toolTier, 0, 2) / 2f;
            var difficulty = Clamp(minLevel, 0, 100) / 100f;
            var jitter = Clamp(noise, -0.12f, 0.12f);

            return (0.55f * eased)
                   + (0.20f * input)
                   + (0.10f * station)
                   + (0.15f * tool)
                   + jitter
                   - (0.25f * difficulty);
        }

        /// <summary>Maps a final score to tier 0..4. Masterwork additionally requires level >= 50.</summary>
        public static int TierForScore(float score, float level)
        {
            if (score < 0.20f)
            {
                return 0;
            }

            if (score < 0.45f)
            {
                return 1;
            }

            if (score < 0.70f)
            {
                return 2;
            }

            if (score < 0.88f)
            {
                return 3;
            }

            return level >= MasterworkLevel ? 4 : 3;
        }

        public static int RollQuality(
            QualityMode mode,
            float level,
            float avgInputTier,
            int stationTier,
            int toolTier,
            int minLevel,
            IRandomSource random)
        {
            if (mode == QualityMode.None)
            {
                return 1;
            }

            var draw = random == null ? 0.5f : random.NextFloat01();
            draw = Clamp(draw, 0f, 0.9999999f);
            var score = QualityScore(level, avgInputTier, stationTier, toolTier, minLevel, (draw * 0.24f) - 0.12f);
            return TierForScore(score, level);
        }

        public static int RollQuality(
            RecipeDef recipe,
            float level,
            float avgInputTier,
            int stationTier,
            int toolTier,
            IRandomSource random)
        {
            if (recipe == null)
            {
                return 1;
            }

            return RollQuality(
                recipe.QualityMode,
                level,
                avgInputTier,
                stationTier,
                toolTier,
                recipe.MinLevel,
                random);
        }

        /// <summary>Hand-craft preview only (1 + Eased); the board applies the real labour speed.</summary>
        public static float HandCraftSpeed(float level)
        {
            return 1f + SkillProgressionCurve.Eased(level);
        }

        public static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
