#if UNITY_EDITOR
// WorldHudV3Skin.Nodes.cs
//
// Find-or-create for the few v3 nodes that have no prefab counterpart. A node is created ACTIVE and is found
// by name on the next run, so the patch is idempotent. No click behaviour is invented: a Button added here
// keeps an empty onClick and is reported as an open item.

using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.HudPreview
{
    public static partial class WorldHudV3Skin
    {
        private static RectTransform EnsureImage(PatchContext context, string parentPath, string name)
        {
            var parent = context.Find(parentPath);
            if (parent == null)
            {
                context.Error("missing parent node: " + parentPath);
                return null;
            }

            if (parent.Find(name) is RectTransform existing) return existing;

            var created = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)created.transform;
            rect.SetParent(parent, false);
            created.GetComponent<Image>().raycastTarget = false;
            context.Create(parentPath + "/" + name, "Image", "created active, raycastTarget=false");
            return rect;
        }

        /// <summary>
        ///     Adds a Button with no listener. The caller has already established that this node is new; on a
        ///     second run the existing Button is returned untouched.
        /// </summary>
        private static Button EnsureButton(PatchContext context, RectTransform rect, string parentPath, string name)
        {
            var button = rect.GetComponent<Button>();
            if (button != null) return button;

            button = rect.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = rect.GetComponent<Image>();
            context.Create(parentPath + "/" + name, "Button", "created with an EMPTY onClick (open item)");
            return button;
        }
    }
}
#endif
