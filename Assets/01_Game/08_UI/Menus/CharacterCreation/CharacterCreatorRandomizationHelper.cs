using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Random = UnityEngine.Random;

namespace Zombera.UI.Menus.CharacterCreation
{
    public static class CharacterCreatorRandomizationHelper
    {
        public static void RandomizeAppearance(
            CharacterAppearanceProfile profile,
            CharacterAppearanceCatalog catalog,
            List<string> raceOptions,
            ref int raceOptionIndex,
            Vector2 randomBodySliderRange,
            Vector2 randomHeightSliderRange,
            Vector2 randomLockedProportionSliderRange,
            Vector2 randomSkinToneRange,
            Vector2 randomHairToneRange,
            Vector2 randomEyeToneRange,
            Func<string, float, float> convertBodySliderToDnaValue,
            Action<string, float> setDnaValue)
        {
            if (raceOptions.Count > 0)
            {
                raceOptionIndex = Random.Range(0, raceOptions.Count);
                profile.raceName = raceOptions[raceOptionIndex];
            }

            // A RANGE NARROWER THAN MinimumRandomSpan IS TREATED AS UNSET, AND THAT GUARD IS THE ACTUAL FIX HERE.
            //
            // The panel shipped with the body sliders configured across 0.48-0.52, height across 0.49-0.51 and the
            // locked proportions across 0.50-0.51 - spans of two to four per cent of a slider's travel. RANDOM
            // therefore re-rolled every body field and moved none of them, while the skin, hair and eye tones (whose
            // ranges were sensible) visibly changed, which is exactly what "random does not randomise the fields"
            // looks like from the outside.
            //
            // Guarding here rather than only correcting the defaults is deliberate: those live in serialized fields,
            // and a serialized value wins over the initialiser, so a stale scene keeps the narrow numbers no matter
            // what the code says. A range this narrow is a mistake rather than a preference, so it is replaced.
            var bodyRange = Visible(CharacterCreatorUtility.NormalizeRange(randomBodySliderRange, 0.48f, 0.52f),
                new Vector2(0.05f, 0.95f));
            var heightRange = Visible(CharacterCreatorUtility.NormalizeRange(randomHeightSliderRange, 0.49f, 0.51f),
                new Vector2(0.05f, 0.95f));
            var lockedRange = Visible(
                CharacterCreatorUtility.NormalizeRange(randomLockedProportionSliderRange, 0.495f, 0.505f),
                new Vector2(0.25f, 0.75f));
            var skinToneRange = CharacterCreatorUtility.NormalizeRange(randomSkinToneRange, 0.40f, 0.65f);
            var hairToneRange = CharacterCreatorUtility.NormalizeRange(randomHairToneRange, 0.25f, 0.75f);
            var eyeToneRange = CharacterCreatorUtility.NormalizeRange(randomEyeToneRange, 0.35f, 0.75f);

            if (catalog != null)
                foreach (var definition in catalog.dnaControls)
                {
                    Vector2 sliderRange;
                    if (string.Equals(definition.dnaName, "height", StringComparison.OrdinalIgnoreCase))
                        sliderRange = heightRange;
                    else if (definition.isLocked)
                        sliderRange = lockedRange;
                    else
                        sliderRange = bodyRange;

                    var randomizedSliderValue = Random.Range(sliderRange.x, sliderRange.y);
                    var randomizedDnaValue = convertBodySliderToDnaValue?.Invoke(definition.dnaName, randomizedSliderValue) ?? 0.5f;
                    setDnaValue?.Invoke(definition.dnaName, randomizedDnaValue);
                }

            profile.skinColor = CharacterCreatorUtility.PickRandomPresetSkinTone();
            profile.hairColor = CharacterCreatorUtility.EvaluateTone(Random.Range(hairToneRange.x, hairToneRange.y),
                CharacterCreatorStyle.HairToneDark, CharacterCreatorStyle.HairToneLight);
            profile.eyeColor = CharacterCreatorUtility.EvaluateTone(Random.Range(eyeToneRange.x, eyeToneRange.y),
                CharacterCreatorStyle.EyeToneDark, CharacterCreatorStyle.EyeToneLight);
            profile.wardrobeSelection.SetRecipe("Hair", string.Empty);
            profile.wardrobeSelection.SetRecipe("Beard", string.Empty);
        }

        /// <summary>
        ///     The narrowest range that can still produce a visible change on a slider.
        /// </summary>
        /// <remarks>
        ///     Two per cent of travel is invisible; twenty is not. Anything below this is read as "unset" rather than as
        ///     a deliberate setting, because a deliberate subtlety and a broken range are indistinguishable from the
        ///     outside - and this project has already shipped the second one once.
        /// </remarks>
        private const float MinimumRandomSpan = 0.2f;

        /// <summary>
        ///     Returns <paramref name="configured" /> unless it is too narrow to see, in which case the fallback.
        /// </summary>
        private static Vector2 Visible(Vector2 configured, Vector2 fallback)
        {
            return configured.y - configured.x >= MinimumRandomSpan ? configured : fallback;
        }
    }
}
