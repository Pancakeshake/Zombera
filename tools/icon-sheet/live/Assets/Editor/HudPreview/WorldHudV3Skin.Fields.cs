#if UNITY_EDITOR
// WorldHudV3Skin.Fields.cs
//
// Image, TMP, Button and SerializedObject field writes. The serialized-field helpers are used where the value
// lives on a runtime component (the squad strip and the HUD controller) rather than on a GameObject.

using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;
using Object = UnityEngine.Object;

namespace Zombera.Editor.HudPreview
{
    public static partial class WorldHudV3Skin
    {
        private static void SetImage(PatchContext context, string path, Sprite sprite, string expectedName,
            bool raycast)
        {
            var transform = context.Find(path);
            if (transform == null)
            {
                context.Error("missing node: " + path);
                return;
            }

            var image = transform.GetComponent<Image>();
            if (image == null)
            {
                context.Error("node has no Image: " + path);
                return;
            }

            if (sprite == null && expectedName != "(none)")
            {
                context.Error("sprite not resolved for " + path + ": " + expectedName);
                return;
            }

            if (image.sprite != sprite)
            {
                var before = SpriteText(image.sprite);
                image.sprite = sprite;
                image.type = Image.Type.Simple;
                image.preserveAspect = false;
                context.Change(path, "Image.sprite", before, SpriteText(sprite));
            }

            if (sprite != null && image.color != Color.white)
            {
                var before = ColorText(image.color);
                image.color = Color.white;
                context.Change(path, "Image.color", before, ColorText(Color.white));
            }

            if (image.raycastTarget != raycast)
            {
                var before = image.raycastTarget.ToString();
                image.raycastTarget = raycast;
                context.Change(path, "Image.raycastTarget", before, raycast.ToString());
            }
        }

        private static void SetActive(PatchContext context, string path, bool active)
        {
            var transform = context.Find(path);
            if (transform == null)
            {
                context.Error("missing node: " + path);
                return;
            }

            if (transform.gameObject.activeSelf == active) return;
            var before = transform.gameObject.activeSelf.ToString();
            transform.gameObject.SetActive(active);
            context.Change(path, "GameObject.activeSelf", before, active.ToString());
        }

        private static void EnsureLastChild(PatchContext context, string path)
        {
            var transform = context.Find(path);
            if (transform == null || transform.parent == null)
            {
                context.Error("missing node or parent: " + path);
                return;
            }

            if (transform.GetSiblingIndex() == transform.parent.childCount - 1) return;
            var before = transform.GetSiblingIndex().ToString();
            transform.SetAsLastSibling();
            context.Change(path, "siblingIndex", before, (transform.parent.childCount - 1).ToString());
        }

        private static void ClearImage(PatchContext context, string path)
        {
            var transform = context.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null)
            {
                context.Error("node has no Image: " + path);
                return;
            }

            if (image.sprite == null && image.color.a <= 0.001f) return;
            var before = SpriteText(image.sprite) + " " + ColorText(image.color);
            image.sprite = null;
            image.color = Color.clear;
            image.type = Image.Type.Simple;
            image.raycastTarget = false;
            context.Change(path, "Image", before, "(none) rgba(0.00,0.00,0.00,0.00)");
        }

        private static void SetRaycast(PatchContext context, string path, bool value)
        {
            var transform = context.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null)
            {
                context.Error("node has no Image: " + path);
                return;
            }

            if (image.raycastTarget == value) return;
            var before = image.raycastTarget.ToString();
            image.raycastTarget = value;
            context.Change(path, "Image.raycastTarget", before, value.ToString());
        }

        private static void SetImageColor(PatchContext context, string path, Color color)
        {
            var transform = context.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null)
            {
                context.Error("node has no Image: " + path);
                return;
            }

            if (image.color == color) return;
            var before = ColorText(image.color);
            image.color = color;
            context.Change(path, "Image.color", before, ColorText(color));
        }

        private static void SetButtonSpriteState(PatchContext context, string path, Sprite highlighted)
        {
            var transform = context.Find(path);
            var button = transform != null ? transform.GetComponent<Button>() : null;
            if (button == null)
            {
                context.Error("node has no Button: " + path);
                return;
            }

            if (button.transition != Selectable.Transition.SpriteSwap)
            {
                var before = button.transition.ToString();
                button.transition = Selectable.Transition.SpriteSwap;
                context.Change(path, "Button.transition", before, "SpriteSwap");
            }

            if (button.spriteState.highlightedSprite == highlighted) return;
            var state = button.spriteState;
            var beforeSprite = SpriteText(state.highlightedSprite);
            state.highlightedSprite = highlighted;
            button.spriteState = state;
            context.Change(path, "Button.spriteState.highlightedSprite", beforeSprite, SpriteText(highlighted));
        }

        /// <summary>
        ///     Swaps a bar's art WITHOUT touching its fill settings. <c>SetImage</c> would force
        ///     <c>Image.Type.Simple</c>; the bars are <c>Filled/Horizontal</c> and <c>TickBars</c> drives
        ///     <c>fillAmount</c>, so type, method, origin and amount are all left exactly as authored.
        /// </summary>
        private static void SetBarSprite(PatchContext context, string path, Sprite sprite, string expectedName)
        {
            var transform = context.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null)
            {
                context.Error("node has no Image: " + path);
                return;
            }

            if (sprite == null && expectedName != "(none)")
            {
                context.Error("sprite not resolved for " + path + ": " + expectedName);
                return;
            }

            if (image.sprite != sprite)
            {
                var before = SpriteText(image.sprite);
                image.sprite = sprite;
                context.Change(path, "Image.sprite", before, SpriteText(sprite));
            }

            if (image.color != Color.white)
            {
                var before = ColorText(image.color);
                image.color = Color.white;
                context.Change(path, "Image.color", before, ColorText(Color.white));
            }

            if (!image.raycastTarget) return;
            image.raycastTarget = false;
            context.Change(path, "Image.raycastTarget", "True", "False");
        }

        private static void SetInteractable(PatchContext context, string path, Button button, bool value)
        {
            if (button == null)
            {
                context.Error("node has no Button: " + path);
                return;
            }

            if (button.interactable == value) return;
            var before = button.interactable.ToString();
            button.interactable = value;
            context.Change(path, "Button.interactable", before, value.ToString());
        }

        private static void SetSpriteField(PatchContext context, Object component, string path, string field,
            Sprite sprite, string expectedName)
        {
            if (component == null)
            {
                context.Error("missing component for " + path + "." + field);
                return;
            }

            if (sprite == null && expectedName != "(none)")
            {
                context.Error("sprite not resolved for " + path + "." + field + ": " + expectedName);
                return;
            }

            var serialized = new SerializedObject(component);
            var property = serialized.FindProperty(field);
            if (property == null)
            {
                context.Error("missing serialized field " + field + " on " + component.GetType().Name);
                return;
            }

            var current = property.objectReferenceValue as Sprite;
            if (current == sprite) return;

            var before = SpriteText(current);
            property.objectReferenceValue = sprite;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            context.Change(path, field, before, SpriteText(sprite));
        }

        private static void SetFloatField(PatchContext context, Object component, string path, string field,
            float value, string note = null)
        {
            if (component == null)
            {
                context.Error("missing component for " + path + "." + field);
                return;
            }

            var serialized = new SerializedObject(component);
            var property = serialized.FindProperty(field);
            if (property == null)
            {
                context.Error("missing serialized field " + field + " on " + component.GetType().Name);
                return;
            }

            if (Mathf.Approximately(property.floatValue, value)) return;
            var before = property.floatValue.ToString("0.000");
            property.floatValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            context.Change(path, field, before, value.ToString("0.000") + (note ?? string.Empty));
        }

        private static void SetColorField(PatchContext context, Object component, string path, string field,
            Color value)
        {
            if (component == null)
            {
                context.Error("missing component for " + path + "." + field);
                return;
            }

            var serialized = new SerializedObject(component);
            var property = serialized.FindProperty(field);
            if (property == null)
            {
                context.Error("missing serialized field " + field + " on " + component.GetType().Name);
                return;
            }

            if (property.colorValue == value) return;
            var before = ColorText(property.colorValue);
            property.colorValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            context.Change(path, field, before, ColorText(value));
        }

        private static void SetIntField(PatchContext context, Object component, string path, string field, int value)
        {
            if (component == null)
            {
                context.Error("missing component for " + path + "." + field);
                return;
            }

            var serialized = new SerializedObject(component);
            var property = serialized.FindProperty(field);
            if (property == null)
            {
                context.Error("missing serialized field " + field + " on " + component.GetType().Name);
                return;
            }

            if (property.intValue == value) return;
            var before = property.intValue.ToString();
            property.intValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            context.Change(path, field, before, value.ToString());
        }

        private static void SetBindingSprite(PatchContext context, SquadPortraitStrip strip, string path,
            int index, string field, Sprite sprite)
        {
            if (strip == null)
            {
                context.Error("missing SquadPortraitStrip for " + path);
                return;
            }

            var serialized = new SerializedObject(strip);
            var bindings = serialized.FindProperty("quickFormationBindings");
            if (bindings == null || !bindings.isArray || index >= bindings.arraySize)
            {
                context.Error("quickFormationBindings is missing or shorter than " + (index + 1));
                return;
            }

            var property = bindings.GetArrayElementAtIndex(index).FindPropertyRelative(field);
            if (property == null)
            {
                context.Error("quickFormationBindings[" + index + "] has no '" + field + "'");
                return;
            }

            var current = property.objectReferenceValue as Sprite;
            if (current == sprite) return;
            var before = SpriteText(current);
            property.objectReferenceValue = sprite;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            context.Change(path, "quickFormationBindings[" + index + "]." + field, before, SpriteText(sprite));
        }

        private static void SetTmp(PatchContext context, string path, string text, float size, Color color,
            TextAlignmentOptions alignment, FontStyles style)
        {
            var transform = context.Find(path);
            var label = transform != null ? transform.GetComponent<TextMeshProUGUI>() : null;
            if (label == null)
            {
                context.Error("node has no TMP label: " + path);
                return;
            }

            if (label.text == text && Mathf.Approximately(label.fontSize, size) && label.color == color
                && label.alignment == alignment && label.fontStyle == style) return;

            var before = TmpText(label);
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.fontStyle = style;
            context.Change(path, "TMP", before, TmpText(label));
        }

        internal static string TmpText(TextMeshProUGUI label)
        {
            return "text='" + label.text + "' size=" + label.fontSize.ToString("0.0") + " color="
                   + ColorText(label.color) + " align=" + label.alignment + " style=" + label.fontStyle;
        }

        internal static string SpriteText(Sprite sprite)
        {
            if (sprite == null) return "(none)";
            return sprite.name + " (" + AssetDatabase.GetAssetPath(sprite) + ")";
        }

        internal static string ColorText(Color color)
        {
            return "rgba(" + color.r.ToString("0.00") + "," + color.g.ToString("0.00") + ","
                   + color.b.ToString("0.00") + "," + color.a.ToString("0.00") + ")";
        }

        internal static Color ParseColor(string hex)
        {
            return !string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var color)
                ? color
                : Color.white;
        }
    }
}
#endif
