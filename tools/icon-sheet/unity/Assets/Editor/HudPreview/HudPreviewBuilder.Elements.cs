using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Creates one element's GameObject and fills it according to the spec: an Image, a TMP text or a gap marker.
    /// </summary>
    /// <remarks>
    ///     THE ELEMENT KIND IS DECIDED IN ONE PLACE. A non-empty <c>gap</c> wins over <c>text</c> and a sprite,
    ///     because the gap marker must not be silently replaced by art that does not exist; a non-empty <c>text</c>
    ///     is a TEXT element; everything else is an Image. The rect is placed before any graphic is added, so the
    ///     text and gap branches inherit the same anchored geometry as an Image.
    /// </remarks>
    public static partial class HudPreviewBuilder
    {
        private static void AddElement(Transform parent, HudElement element, Vector2 frame, List<string> errors)
        {
            var name = string.IsNullOrEmpty(element.name) ? "Element" : element.name;
            var isGap = !string.IsNullOrEmpty(element.gap);
            var isText = !isGap && !string.IsNullOrEmpty(element.text);

            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            Place(rect, element, frame, errors);

            if (isGap)
            {
                AddGap(go, element, errors);
                return;
            }

            if (isText)
            {
                AddText(go, element, errors);
                return;
            }

            AddImage(go, element, errors);
        }

        private static void AddImage(GameObject go, HudElement element, List<string> errors)
        {
            var image = go.AddComponent<Image>();
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.raycastTarget = element.button;

            ApplySource(image, element, errors);
            if (element.button) AddButton(go, image);
        }

        private static void ApplySource(Image image, HudElement element, List<string> errors)
        {
            var hasSprite = !string.IsNullOrEmpty(element.sprite);
            var hasColour = !string.IsNullOrEmpty(element.color);

            if (hasSprite && hasColour)
                errors.Add("'" + element.name + "' has both a sprite and a colour - using the sprite");

            if (hasSprite)
            {
                ApplySprite(image, element, errors);
                return;
            }

            if (!hasColour)
            {
                errors.Add("'" + element.name + "' has neither a sprite nor a colour");
                image.color = MissingColour;
                return;
            }

            if (TryParseColour(element.color, out var colour)) image.color = colour;
            else
            {
                errors.Add("'" + element.name + "' has an invalid colour '" + element.color + "'");
                image.color = MissingColour;
            }
        }

        private static void ApplySprite(Image image, HudElement element, List<string> errors)
        {
            var path = HudPreviewPaths.SpriteFolder + "/" + element.sprite + ".png";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                errors.Add("'" + element.name + "' is missing sprite " + element.sprite + ".png");
                image.color = MissingColour;
                return;
            }

            image.sprite = sprite;
            image.color = Color.white;
        }

        private static void AddButton(GameObject go, Image image)
        {
            var button = go.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = image;
        }

        private static bool TryParseColour(string hex, out Color colour)
        {
            colour = Color.white;
            if (string.IsNullOrEmpty(hex) || hex.Length != 7) return false;
            if (!hex.StartsWith("#", System.StringComparison.Ordinal)) return false;

            return ColorUtility.TryParseHtmlString(hex, out colour);
        }

        private static void SetLayerRecursive(GameObject root, int layer)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        /// <summary>Buckets the spec's elements by group and orders each bucket by <c>order</c>.</summary>
        private static Dictionary<string, List<HudElement>> Distribute(HudElement[] elements, List<string> errors)
        {
            var buckets = new Dictionary<string, List<HudElement>>();
            foreach (var groupName in GroupNames) buckets[groupName] = new List<HudElement>();
            if (elements == null) return buckets;

            foreach (var element in elements)
            {
                if (element == null) continue;

                buckets[GroupFor(element, errors)].Add(element);
            }

            foreach (var groupName in GroupNames)
                buckets[groupName] = buckets[groupName].OrderBy(e => e.order).ToList();

            return buckets;
        }

        /// <summary>Maps an element to one of the five groups, reporting anything the spec does not define.</summary>
        private static string GroupFor(HudElement element, List<string> errors)
        {
            foreach (var groupName in GroupNames)
            {
                if (string.Equals(element.group, groupName, System.StringComparison.Ordinal)) return groupName;
            }

            errors.Add("'" + element.name + "' has unknown group '" + element.group + "' - placed in Cards");
            return "Cards";
        }
    }
}
