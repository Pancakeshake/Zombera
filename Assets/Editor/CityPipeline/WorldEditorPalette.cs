#if UNITY_EDITOR
// WorldEditorPalette.cs
// The inspector text colours the world tooling shares.
//
// WHY IT EXISTS: these were inline literals in the city/road builder editor, and the annotated profile editors
// need the same description colour. A second copy of a colour literal drifts the moment one of them is tweaked,
// and "why is this note a different blue" is a silly thing to have to debug. One definition, referenced from
// both.

using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Shared colours for world-tooling inspectors.</summary>
    public static class WorldEditorPalette
    {
        /// <summary>
        ///     Body text under a heading or field. The blue-grey the city/road builder editor established for its
        ///     descriptions, so explanatory text looks the same wherever it appears.
        /// </summary>
        public static readonly Color Description = new(0.50f, 0.60f, 0.75f);

        /// <summary>Section heading text. Amber, as used by the city/road builder editor.</summary>
        public static readonly Color Heading = new(0.90f, 0.49f, 0.13f);

        /// <summary>An INFERRED note: written from the field's name and context, not verified against its reader.</summary>
        public static readonly Color Guess = new(0.93f, 0.70f, 0.28f);

        /// <summary>
        ///     The tail of a note whose field has been checked and found correct. Green because it is the one
        ///     colour in this palette that means "nothing to do here", which is the whole point of the marker.
        /// </summary>
        public static readonly Color Confirmed = new(0.42f, 0.85f, 0.47f);

        /// <summary>
        ///     A colour as a rich-text tag value, for text that has to carry more than one colour in one label.
        ///     Serialized at runtime rather than cached in a static, because a static readonly string here would
        ///     be initialised before Unity's colour utilities are guaranteed usable on some editor paths.
        /// </summary>
        public static string ToRichTextColor(Color color)
        {
            return "#" + ColorUtility.ToHtmlStringRGB(color);
        }
    }
}
#endif
