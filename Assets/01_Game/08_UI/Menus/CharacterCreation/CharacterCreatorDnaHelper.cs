using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Helper for handling DNA value conversions and entry lookups in the character creator.
    /// </summary>
    public static class CharacterCreatorDnaHelper
    {
        public const string HeightDnaName = "height";

        /// <summary>
        ///     How much wider every control's DNA output range is than the value authored in the catalog.
        /// </summary>
        /// <remarks>
        ///     2 means a slider pushed all the way to either end produces roughly twice the shape change it used to -
        ///     a noticeably larger head, a longer arm, and so on. The widening is applied about each range's OWN CENTRE,
        ///     so a control's neutral (mid-slider) position is unchanged and existing saved characters still read back
        ///     at the same slider position.
        ///
        ///     EVERY range goes through <see cref="ScaleOutputRange" /> - both the slider-to-DNA and DNA-to-slider
        ///     directions, and both the catalog default and a per-control override. Scaling only one side would make
        ///     the slider and the value it represents disagree, and the control would jump on the next refresh.
        /// </remarks>
        public const float OutputRangeScale = 2f;

        /// <summary>
        ///     Widens a DNA output range about its centre, so a control travels further without its midpoint moving.
        /// </summary>
        public static Vector2 ScaleOutputRange(Vector2 range)
        {
            var centre = (range.x + range.y) * 0.5f;
            var halfSpan = (range.y - range.x) * 0.5f * OutputRangeScale;
            return new Vector2(Mathf.Clamp01(centre - halfSpan), Mathf.Clamp01(centre + halfSpan));
        }

        /// <summary>
        ///     The DNA range the height slider spans, in DNA units.
        /// </summary>
        /// <remarks>
        ///     HEIGHT IS MAPPED THROUGH THIS DIRECTLY, not through <c>heightDnaOutputRangeNormalized</c> and
        ///     <c>bodySliderOutputMax</c>. Those two multiply together and then had the body scale applied on top, which
        ///     left the value the character actually receives three indirections away from anything tunable in one
        ///     place - and pinned the whole slider to a +-7% band of the character's height.
        ///
        ///     Measured on the preview avatar, height DNA maps to the renderer bounds almost linearly at roughly 2.2
        ///     units of height per unit of DNA:
        ///         0.20 -> 1.3675 (-20%)   0.35 -> 1.7095 (NEUTRAL - where the slider's centre sits)
        ///         0.50 -> 2.0563 (+20%)   0.76 -> 2.5176 (+47%)   0.95 -> 3.0140 (+76%)
        ///     The range below is deliberately centred on 0.35, so the slider's midpoint stays at the character's
        ///     neutral height and its two ends reach about +-20%.
        ///
        ///     0 .. 0.78 was tried first and read as far too extreme at +51%; do not widen it back without checking
        ///     against the table above.
        /// </remarks>
        public static readonly Vector2 HeightDnaOutputRange = new(0.20f, 0.50f);

        public static float ConvertBodySliderToDnaValue(
            string dnaName, 
            float sliderValue, 
            CharacterDnaControlDefinition definition,
            Vector2 bodyDnaOutputRange,
            Vector2 heightDnaOutputRangeNormalized,
            float bodySliderOutputMax)
        {
            var t = Mathf.Clamp01(sliderValue);

            if (!string.Equals(dnaName, HeightDnaName, StringComparison.OrdinalIgnoreCase))
            {
                var range = definition?.outputRange ?? bodyDnaOutputRange;
                if (definition is { isLocked: true }) range = definition.lockedOutputRange;

                range = ScaleOutputRange(range);
                return Mathf.Clamp01(Mathf.Lerp(range.x, range.y, t));
            }

            return Mathf.Clamp01(Mathf.Lerp(HeightDnaOutputRange.x, HeightDnaOutputRange.y, t));
        }

        public static float ConvertBodyDnaToSliderValue(
            string dnaName, 
            float dnaValue, 
            CharacterDnaControlDefinition definition,
            Vector2 bodyDnaOutputRange,
            Vector2 heightDnaOutputRangeNormalized,
            float bodySliderOutputMax)
        {
            var v = Mathf.Clamp01(dnaValue);

            if (!string.Equals(dnaName, HeightDnaName, StringComparison.OrdinalIgnoreCase))
            {
                var range = definition?.outputRange ?? bodyDnaOutputRange;
                if (definition is { isLocked: true }) range = definition.lockedOutputRange;

                range = ScaleOutputRange(range);
                var denom = Mathf.Max(0.0001f, range.y - range.x);
                return Mathf.Clamp01((v - range.x) / denom);
            }

            var heightDenom = Mathf.Max(0.0001f, HeightDnaOutputRange.y - HeightDnaOutputRange.x);
            return Mathf.Clamp01((v - HeightDnaOutputRange.x) / heightDenom);
        }

        public static CharacterDnaControlDefinition FindDnaControlDefinition(
            string dnaName, 
            CharacterAppearanceCatalog optionCatalog)
        {
            return optionCatalog?.dnaControls.Find(d =>
                string.Equals(d.dnaName, dnaName, StringComparison.OrdinalIgnoreCase));
        }

        public static float GetDnaValue(string dnaName, float fallback, CharacterAppearanceProfile currentProfile)
        {
            var entry = FindDnaEntry(dnaName, currentProfile);
            if (entry == null) return fallback;

            return Mathf.Clamp01(entry.dnaValue);
        }

        public static void SetDnaValue(string dnaName, float value, CharacterAppearanceProfile currentProfile)
        {
            var entry = FindDnaEntry(dnaName, currentProfile);
            if (entry == null)
            {
                entry = new CharacterDnaEntry(dnaName, value);
                currentProfile.bodyValues.Add(entry);
                return;
            }

            entry.dnaValue = Mathf.Clamp01(value);
        }

        public static CharacterDnaEntry FindDnaEntry(string dnaName, CharacterAppearanceProfile currentProfile)
        {
            if (currentProfile == null) return null;
            currentProfile.bodyValues ??= new List<CharacterDnaEntry>();

            return currentProfile.bodyValues.FirstOrDefault(entry =>
                entry != null && string.Equals(entry.dnaName, dnaName, StringComparison.OrdinalIgnoreCase));
        }
    }
}
