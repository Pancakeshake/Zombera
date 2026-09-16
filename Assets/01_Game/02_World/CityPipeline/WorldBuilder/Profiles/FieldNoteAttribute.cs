// FieldNoteAttribute.cs
// An author-facing note for a profile field, shown under the field by the annotated inspectors.
//
// WHY NOT JUST [Tooltip]: a tooltip is a statement of fact, and half of what is worth writing down early is an
// INFERENCE - "this is probably how many branches are kept" - which is useful to a reader verifying behaviour but
// dangerous once it looks identical to a confirmed fact. The Guess flag keeps the two apart in the UI: a guess
// renders in amber with a GUESS marker, a fact renders in the normal description colour.
//
// A [FieldNote] takes precedence over a [Tooltip] on the same field, so a field can be marked as an unverified
// guess without deleting the tooltip a user sees on hover.

using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Note shown under a profile field in the annotated profile inspectors.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class FieldNoteAttribute : Attribute
    {
        /// <param name="text">The note itself.</param>
        /// <param name="guess">
        ///     True when the text is INFERRED from the field's name, its neighbours and its default rather than
        ///     verified against the code that reads it. Rendered in amber with a GUESS marker.
        /// </param>
        /// <param name="confirmed">
        ///     True once the field has been checked against the note in the editor. Appends a green
        ///     <c>confirmed working!</c> to the rendered note.
        ///     <para>
        ///     A FLAG rather than the phrase being typed into the text, because the note text is also what the
        ///     inspector shows - and if it were typed, it would be indistinguishable from an authored description
        ///     and could not be restyled or stripped later. Nothing is written to the note string, so the marker
        ///     cannot leak into the text a reader sees.
        ///     </para>
        /// </param>
        public FieldNoteAttribute(string text, bool guess = false, bool confirmed = false)
        {
            Text = text;
            Guess = guess;
            Confirmed = confirmed;
        }

        public string Text { get; }

        public bool Guess { get; }

        public bool Confirmed { get; }
    }
}
