#if UNITY_EDITOR
// AnnotatedProfileEditor.cs
// Draws a profile's own inspector with each field's [Tooltip] shown as a note UNDERNEATH the field.
//
// WHY: these profiles have 14-40 knobs each and the explanations already exist as [Tooltip] attributes - they
// were just hover-only, which means reading them requires knowing which knob to hover. Showing the same text
// inline makes the inspector self-documenting.
//
// WHY IT READS THE TOOLTIP RATHER THAN A SECOND TABLE OF NOTES: a parallel set of descriptions drifts. The
// tooltip is already attached to the field it describes, so it cannot go stale or point at the wrong knob, and
// improving a tooltip improves the inline note for free. Where a field has no tooltip the note is simply absent
// rather than invented.
//
// LAYOUT SAFETY: the field loop mirrors Unity's own DrawDefaultInspector - GetIterator + NextVisible with
// enterChildren false and PropertyField(property, true), which is what draws nested types. Coverage is therefore
// identical to the default inspector; the only addition is a label after each field. With notes switched off the
// inspector calls DrawDefaultInspector directly, so the previous behaviour is exactly preserved.
//
// AUTHORING RULE - TOGGLES GO FIRST: fields are drawn in declaration order, so the profile .cs files are the
// layout. Within a [Header] section every toggle is declared ahead of the numeric knobs, so a section opens on
// its on/off decisions and the values underneath only matter once the switch is on. This is NOT enforced here -
// it is a convention on the profiles, worth keeping because these profiles are read through this inspector, in
// the live editor window, where hunting for the one switch that gates a dozen numbers is the common failure.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    /// <summary>Default inspector plus inline field notes taken from each field's <see cref="TooltipAttribute"/>.</summary>
    public abstract class AnnotatedProfileEditor : UnityEditor.Editor
    {
        private const string NotesKey = "Zombera.Inspector.ShowFieldNotes";

        /// <summary>Unity's serialized name for the Script row, which is where the usage note is anchored.</summary>
        private const string ScriptPropertyName = "m_Script";

        /// <summary>
        ///     Marker for an INFERRED note. Carried in the note text rather than in a parallel flag so the note
        ///     cache stays a plain string map; the reader sees the word, which matters more than the tidiness of
        ///     the storage - a guess must never be mistakable for a verified fact.
        /// </summary>
        private const string GuessPrefix = "GUESS — ";

        /// <summary>The suffix appended to a note whose field has been verified. Rendered green.</summary>
        private const string ConfirmedSuffix = "confirmed working!";

        /// <summary>
        ///     One field's note. The confirmed marker is a FLAG rather than text baked into <see cref="Text"/>,
        ///     because the same string is the field's tooltip: typing the marker in would put it in the hover text
        ///     too, where it cannot be coloured and only looks like a typo.
        /// </summary>
        private struct Note
        {
            public string Text;
            public bool Confirmed;
        }

        private static readonly Dictionary<Type, Dictionary<string, Note>> _noteCache = new();
        private static bool _showNotes;
        private static bool _loaded;
        private static GUIStyle _noteStyle;
        private static GUIStyle _metaStyle;
        private static GUIStyle _guessStyle;
        private static GUIStyle _confirmedNoteStyle;
        private static GUIStyle _confirmedGuessStyle;

        public override void OnInspectorGUI()
        {
            EnsureLoaded();

            // Drawn on every pass and always the same control, so the layout cannot desynchronise.
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Field notes", GUILayout.Width(72f));
                EditorGUI.BeginChangeCheck();
                var show = EditorGUILayout.ToggleLeft("show under each field", _showNotes);
                if (EditorGUI.EndChangeCheck())
                {
                    _showNotes = show;
                    EditorPrefs.SetBool(NotesKey, show);
                }
            }

            DrawFieldsWithNotes(serializedObject, target != null ? target.GetType() : null, _showNotes);
        }

        /// <summary>
        ///     Draws every visible field exactly as the default inspector would, inserting the profile's pipeline
        ///     usage under the Script row and optionally each field's note after the field.
        /// </summary>
        public static void DrawFieldsWithNotes(
            SerializedObject serializedObject,
            Type targetType,
            bool showFieldNotes)
        {
            if (serializedObject == null)
                return;

            serializedObject.Update();
            var notes = showFieldNotes ? NotesFor(targetType) : null;

            var iterator = serializedObject.GetIterator();
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                var isScriptRow = iterator.name == ScriptPropertyName;
                EditorGUILayout.PropertyField(iterator, true);

                // Directly under the Script row, because that is where the reader looks to find out what kind of
                // asset this is - and the next question is usually what it affects.
                if (isScriptRow)
                    DrawUsageNote(targetType);

                if (showFieldNotes)
                    DrawNote(notes, iterator);
            }

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        ///     The stages that read this profile. Always shown, and deliberately NOT behind the notes toggle: it is
        ///     one line and it answers a question the field notes cannot.
        /// </summary>
        private static void DrawUsageNote(Type targetType)
        {
            var usage = ProfilePipelineUsage.Describe(targetType);
            if (string.IsNullOrEmpty(usage))
                return;

            var style = MetaStyle();
            var content = new GUIContent(usage);
            var width = Mathf.Max(80f, EditorGUIUtility.currentViewWidth - 48f);
            EditorGUILayout.LabelField(content, style, GUILayout.Height(style.CalcHeight(content, width)));
            EditorGUILayout.Space(2f);
        }

        /// <summary>True when notes are switched on, for editors that need to branch.</summary>
        public static bool ShowNotes
        {
            get
            {
                EnsureLoaded();
                return _showNotes;
            }
        }

        private static void DrawNote(Dictionary<string, Note> notes, SerializedProperty property)
        {
            if (notes == null || !notes.TryGetValue(property.name, out var note) || string.IsNullOrEmpty(note.Text))
                return;

            var isGuess = note.Text.StartsWith(GuessPrefix, StringComparison.Ordinal);
            var style = StyleFor(isGuess, note.Confirmed);
            var content = new GUIContent(ComposeNoteText(note));
            // Explicit height: a word-wrapped style does not size itself inside a vertical group, and guessing
            // wrong clips the text. The same width is used on every pass within a frame, so this is stable.
            var width = Mathf.Max(80f, EditorGUIUtility.currentViewWidth - 48f);
            var height = style.CalcHeight(content, width);

            using (new EditorGUI.IndentLevelScope(1))
                EditorGUILayout.LabelField(content, style, GUILayout.Height(height));
        }

        /// <summary>
        ///     The note as one label. A confirmed note gets its marker appended as a green rich-text tag, which
        ///     is the only way to colour part of a label - so those notes are the only ones drawn with a
        ///     rich-text style, and the authored half is escaped first. Notes that are not confirmed keep the
        ///     plain style, so a stray angle bracket in a tooltip can never be swallowed as markup.
        /// </summary>
        private static string ComposeNoteText(Note note)
        {
            if (!note.Confirmed)
                return note.Text;

            return EscapeRichText(note.Text) + " <color=" + WorldEditorPalette.ToRichTextColor(WorldEditorPalette.Confirmed) + ">" +
                   ConfirmedSuffix + "</color>";
        }

        /// <summary>Neutralises the three characters a rich-text label would otherwise interpret.</summary>
        private static string EscapeRichText(string text)
        {
            if (text.IndexOf('<') < 0 && text.IndexOf('>') < 0 && text.IndexOf('&') < 0)
                return text;

            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private static GUIStyle StyleFor(bool isGuess, bool confirmed)
        {
            if (!confirmed)
                return isGuess ? GuessStyle() : NoteStyle();
            return isGuess ? ConfirmedGuessStyle() : ConfirmedNoteStyle();
        }

        private static GUIStyle NoteStyle()
        {
            if (_noteStyle != null)
                return _noteStyle;

            _noteStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                wordWrap = true,
                richText = false,
                fontStyle = FontStyle.Italic
            };
            // The same blue-grey the city/road builder editor uses for descriptive text under its headings, so
            // explanatory text reads the same wherever it appears. Used unconditionally rather than branched on
            // skin, because that is what the source style does - matching it exactly is the point.
            _noteStyle.normal.textColor = WorldEditorPalette.Description;
            return _noteStyle;
        }

        /// <summary>A fact note that carries a colour tag, so the body stays blue and only the marker is green.</summary>
        private static GUIStyle ConfirmedNoteStyle()
        {
            _confirmedNoteStyle ??= RichVariant(NoteStyle());
            return _confirmedNoteStyle;
        }

        private static GUIStyle ConfirmedGuessStyle()
        {
            _confirmedGuessStyle ??= RichVariant(GuessStyle());
            return _confirmedGuessStyle;
        }

        /// <summary>
        ///     A rich-text twin of a plain note style. A separate instance rather than flipping richText on the
        ///     shared style, because IMGUI caches the style on the label and a mid-frame flip would let the same
        ///     label render differently on Layout and Repaint.
        /// </summary>
        private static GUIStyle RichVariant(GUIStyle source)
        {
            return new GUIStyle(source) { richText = true };
        }

        /// <summary>
        ///     Style for an INFERRED note: same size and italic as a fact, amber instead of blue, so a guess is
        ///     distinguishable at a glance and not only by reading the GUESS prefix.
        /// </summary>
        private static GUIStyle GuessStyle()
        {
            if (_guessStyle != null)
                return _guessStyle;

            _guessStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                wordWrap = true,
                richText = false,
                fontStyle = FontStyle.Italic
            };
            _guessStyle.normal.textColor = WorldEditorPalette.Guess;
            return _guessStyle;
        }

        private static GUIStyle MetaStyle()
        {
            if (_metaStyle != null)
                return _metaStyle;

            _metaStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, richText = false };
            _metaStyle.normal.textColor = WorldEditorPalette.Description;
            return _metaStyle;
        }

        private static void EnsureLoaded()
        {
            if (_loaded)
                return;
            _loaded = true;
            // Defaults ON: the notes are the reason this editor exists, and the toggle is one click away.
            _showNotes = EditorPrefs.GetBool(NotesKey, true);
        }

        /// <summary>
        ///     Field name to tooltip for a type, walked once and cached. Nested serializable types are included so
        ///     a struct's fields get notes too; names are keyed flat, so two nested types that both declare the
        ///     same field name resolve to whichever was found first - a limitation of matching by name, and the
        ///     reason the walk prefers the outermost declaration.
        /// </summary>
        private static Dictionary<string, Note> NotesFor(Type type)
        {
            if (type == null)
                return null;
            if (_noteCache.TryGetValue(type, out var cached))
                return cached;

            var notes = new Dictionary<string, Note>();
            Collect(type, notes, 0);
            _noteCache[type] = notes;
            return notes;
        }

        private static void Collect(Type type, Dictionary<string, Note> notes, int depth)
        {
            // Bounded so a self-referencing serializable type cannot spin.
            if (type == null || depth > 3)
                return;

            var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public |
                                       BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (notes.ContainsKey(field.Name))
                    continue;

                // A [FieldNote] WINS over a [Tooltip] on the same field, so a field can carry an unverified guess
                // in the inspector while keeping its factual hover text.
                var fieldNote = field.GetCustomAttribute<FieldNoteAttribute>();
                if (fieldNote != null && !string.IsNullOrEmpty(fieldNote.Text))
                {
                    notes[field.Name] = new Note
                    {
                        Text = fieldNote.Guess ? GuessPrefix + fieldNote.Text : fieldNote.Text,
                        Confirmed = fieldNote.Confirmed
                    };
                    continue;
                }

                var tooltip = field.GetCustomAttribute<TooltipAttribute>();
                if (tooltip != null && !string.IsNullOrEmpty(tooltip.tooltip))
                    notes[field.Name] = new Note { Text = tooltip.tooltip };
            }

            Collect(type.BaseType, notes, depth + 1);

            for (var i = 0; i < fields.Length; i++)
            {
                var fieldType = fields[i].FieldType;
                if (fieldType.IsPrimitive || fieldType == typeof(string) || fieldType.IsEnum)
                    continue;
                if (typeof(UnityEngine.Object).IsAssignableFrom(fieldType))
                    continue;
                Collect(fieldType, notes, depth + 1);
            }
        }
    }

    // One thin editor per terrain profile. [CustomEditor] takes a single type, so the shared behaviour in
    // AnnotatedProfileEditor needs a concrete class per profile rather than a single generic registration.
    [CustomEditor(typeof(HydrologyProfile))]
    public sealed class HydrologyProfileEditor : AnnotatedProfileEditor
    {
    }

    [CustomEditor(typeof(LandformProfile))]
    public sealed class LandformProfileEditor : AnnotatedProfileEditor
    {
    }

    [CustomEditor(typeof(WorldWaterProfile))]
    public sealed class WorldWaterProfileEditor : AnnotatedProfileEditor
    {
    }

    [CustomEditor(typeof(WorldNatureProfile))]
    public sealed class WorldNatureProfileEditor : AnnotatedProfileEditor
    {
    }

    [CustomEditor(typeof(WorldEnvironmentProfile))]
    public sealed class WorldEnvironmentProfileEditor : AnnotatedProfileEditor
    {
    }

    [CustomEditor(typeof(TerrainGridProfile))]
    public sealed class TerrainGridProfileEditor : AnnotatedProfileEditor
    {
    }

    [CustomEditor(typeof(WorldPoiProfile))]
    public sealed class WorldPoiProfileEditor : AnnotatedProfileEditor
    {
    }
}
#endif
