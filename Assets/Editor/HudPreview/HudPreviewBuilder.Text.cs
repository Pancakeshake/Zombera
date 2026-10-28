using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Creates and configures the TextMeshProUGUI face used by TEXT elements and by gap labels.
    /// </summary>
    /// <remarks>
    ///     THE FACE IS ASSIGNED THROUGH <c>m_fontAsset</c>, NOT THE <c>font</c> ACCESSOR. <c>TMP_FontAsset</c> has two
    ///     identities inside an editor assembly, so a typed load or an <c>is</c> test can silently see null for an
    ///     asset that exists. Writing the serialized reference takes the ambiguous type out of the path entirely;
    ///     the asset itself is found by matching its runtime type NAME, exactly as <c>CcUiFactory.Font</c> does.
    /// </remarks>
    public static partial class HudPreviewBuilder
    {
        /// <summary>Creates the TMP face for a TEXT element; the rect and rotation are already placed.</summary>
        private static void AddText(GameObject go, HudElement element, List<string> errors)
        {
            var text = go.AddComponent<TMPro.TextMeshProUGUI>();
            ConfigureText(text, element.text, TextSize(element, errors), TextColour(element, errors),
                AlignmentFor(element, errors), element.bold, errors);
        }

        /// <summary>Writes every text property in one place so a gap label and a TEXT element cannot drift apart.</summary>
        private static void ConfigureText(TMPro.TextMeshProUGUI text, string content, float size, Color colour,
                                          TMPro.TextAlignmentOptions alignment, bool bold, List<string> errors)
        {
            text.text = content;
            text.fontSize = size;
            text.color = colour;
            text.alignment = alignment;
            text.fontStyle = bold ? TMPro.FontStyles.Bold : TMPro.FontStyles.Normal;
            text.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            text.overflowMode = TMPro.TextOverflowModes.Overflow;
            text.raycastTarget = false;
            ApplyFont(text, errors);
        }

        private static float TextSize(HudElement element, List<string> errors)
        {
            if (element.fontSize > 0) return element.fontSize;

            errors.Add("'" + element.name + "' is a text element with no fontSize");
            return element.fontSize;
        }

        private static Color TextColour(HudElement element, List<string> errors)
        {
            if (TryParseColour(element.color, out var colour)) return colour;

            errors.Add("'" + element.name + "' has an invalid or missing text colour '" + element.color + "'");
            return MissingColour;
        }

        /// <summary>Horizontal alignment from the spec, always with the vertical Middle the schema specifies.</summary>
        private static TMPro.TextAlignmentOptions AlignmentFor(HudElement element, List<string> errors)
        {
            if (string.IsNullOrEmpty(element.align)
                || string.Equals(element.align, "center", System.StringComparison.OrdinalIgnoreCase))
                return TMPro.TextAlignmentOptions.Midline;

            if (string.Equals(element.align, "left", System.StringComparison.OrdinalIgnoreCase))
                return TMPro.TextAlignmentOptions.MidlineLeft;

            if (string.Equals(element.align, "right", System.StringComparison.OrdinalIgnoreCase))
                return TMPro.TextAlignmentOptions.MidlineRight;

            errors.Add("'" + element.name + "' has unknown align '" + element.align + "' - using center");
            return TMPro.TextAlignmentOptions.Midline;
        }

        /// <summary>Assigns the face through <c>m_fontAsset</c>, the way <c>CcUiFactory</c> does.</summary>
        private static void ApplyFont(TMPro.TextMeshProUGUI text, List<string> errors)
        {
            var font = LoadFontAsset();
            if (font == null)
            {
                errors.Add("could not load the text font at " + HudPreviewPaths.FontAsset);
                return;
            }

            var so = new SerializedObject(text);
            var prop = so.FindProperty("m_fontAsset");
            if (prop == null)
            {
                errors.Add("TextMeshProUGUI has no m_fontAsset property");
                return;
            }

            prop.objectReferenceValue = font;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Object LoadFontAsset()
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(HudPreviewPaths.FontAsset))
                if (asset != null && asset.GetType().Name == "TMP_FontAsset") return asset;

            return null;
        }
    }
}
