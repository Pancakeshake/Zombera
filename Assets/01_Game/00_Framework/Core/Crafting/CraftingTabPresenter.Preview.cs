// C5 presenter, preview half: the quality distribution and the station picker (PLAN.md §5, §8, §14).
using System.Collections.Generic;
using System.Numerics;

namespace Zombera.Crafting
{
    public sealed partial class CraftingTabPresenter
    {
        /// <summary>
        ///     Expected tier distribution for the selected unit: the §5 score is linear in the
        ///     U(-0.12,+0.12) jitter, so each tier's probability is its score-window overlap divided by 0.24.
        /// </summary>
        public CraftingQualityPreviewState BuildQualityPreview(
            string recipeId,
            int stationTier,
            int toolTier,
            float avgInputTier = 1f)
        {
            RecipeDef recipe;
            if (!TryGetRecipe(recipeId, out recipe))
            {
                return EmptyPreview();
            }

            return BuildQualityPreviewAtLevel(
                recipe, LevelOf(recipe.SkillKey), stationTier, toolTier, avgInputTier);
        }

        public CraftingQualityPreviewState BuildQualityPreviewAtLevel(
            string recipeId,
            float level,
            int stationTier,
            int toolTier,
            float avgInputTier = 1f)
        {
            RecipeDef recipe;
            if (!TryGetRecipe(recipeId, out recipe))
            {
                return EmptyPreview();
            }

            return BuildQualityPreviewAtLevel(recipe, level, stationTier, toolTier, avgInputTier);
        }

        private CraftingQualityPreviewState BuildQualityPreviewAtLevel(
            RecipeDef recipe,
            float level,
            int stationTier,
            int toolTier,
            float avgInputTier)
        {
            if (recipe.QualityMode == QualityMode.None)
            {
                return EmptyPreview();
            }

            var baseScore = CraftRules.QualityScore(
                level, avgInputTier, stationTier, toolTier, recipe.MinLevel, 0f);
            var low = baseScore - QualityJitter;
            var high = baseScore + QualityJitter;
            var probabilities = new float[QualityTierCount];
            probabilities[0] = Overlap(low, high, float.NegativeInfinity, 0.20f) / QualityJitterSpan;
            probabilities[1] = Overlap(low, high, 0.20f, 0.45f) / QualityJitterSpan;
            probabilities[2] = Overlap(low, high, 0.45f, 0.70f) / QualityJitterSpan;
            if (level >= CraftRules.MasterworkLevel)
            {
                probabilities[3] = Overlap(low, high, 0.70f, 0.88f) / QualityJitterSpan;
                probabilities[4] = Overlap(low, high, 0.88f, float.PositiveInfinity) / QualityJitterSpan;
            }
            else
            {
                // Masterwork needs level >= 50; otherwise the top band falls back to Excellent.
                probabilities[3] = Overlap(low, high, 0.70f, float.PositiveInfinity) / QualityJitterSpan;
            }

            return new CraftingQualityPreviewState { HasPreview = true, Probabilities = probabilities };
        }

        /// <summary>Options are in-radius, tier-qualifying stations, nearest first; the nearest is preselected.</summary>
        public CraftingStationPickerState BuildStationPicker(string recipeId, Vector3 position)
        {
            var picker = new CraftingStationPickerState
            {
                Options = new List<CraftingStationOptionState>(),
                SelectedIndex = -1
            };

            RecipeDef recipe;
            if (!TryGetRecipe(recipeId, out recipe))
            {
                return picker;
            }

            picker.RequiredTypeId = recipe.Station.TypeId;
            picker.RequiredMinTier = recipe.Station.MinTier;
            if (IsHandRecipe(recipe))
            {
                picker.HandCraft = true;
                return picker;
            }

            if (_stations == null)
            {
                picker.Hint = "needs " + picker.RequiredTypeId;
                return picker;
            }

            var count = _stations.FindStationsNear(
                position, DefaultSearchRadiusMeters, picker.RequiredTypeId, _stationBuffer);
            for (var i = 0; i < count; i++)
            {
                var station = _stationBuffer[i];
                if (station.Tier < picker.RequiredMinTier)
                {
                    continue;
                }

                picker.Options.Add(new CraftingStationOptionState
                {
                    StationId = station.StationId,
                    TypeId = station.TypeId,
                    Tier = station.Tier,
                    DistanceMeters = Vector3.Distance(position, station.Position),
                    IsDefault = picker.Options.Count == 0
                });
            }

            if (picker.Options.Count == 0)
            {
                picker.Hint = "needs " + picker.RequiredTypeId;
                return picker;
            }

            picker.SelectedIndex = 0;
            picker.SelectedStationId = picker.Options[0].StationId;
            return picker;
        }

        private static bool IsHandRecipe(RecipeDef recipe)
        {
            var typeId = recipe.Station.TypeId;
            return string.IsNullOrEmpty(typeId) ||
                   string.Equals(typeId, StationTypes.None, System.StringComparison.Ordinal);
        }

        private static CraftingQualityPreviewState EmptyPreview()
        {
            return new CraftingQualityPreviewState
            {
                HasPreview = false,
                Probabilities = System.Array.Empty<float>()
            };
        }

        private static float Overlap(float low, float high, float bandLow, float bandHigh)
        {
            var start = low > bandLow ? low : bandLow;
            var end = high < bandHigh ? high : bandHigh;
            return end > start ? end - start : 0f;
        }
    }
}
