using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Overlays the reference art on the canvas at low opacity, to measure against instead of eyeballing.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS WORTH THE TROUBLE. Reading a position off a picture and typing it in as a number is an
    ///     error-prone loop: the figure is only as good as the eye that read it, and a wrong one is invisible until
    ///     someone compares two screenshots side by side. With the art ghosted over the live layout, a control that
    ///     is 40 units out is obvious at a glance, and the fix is a single number in
    ///     <see cref="CharacterCreatorUiMetrics" />.
    ///     <para>
    ///         IT IS A CALIBRATION AID, NOT PART OF THE UI. The overlay is created on demand, is named
    ///         <c>__ReferenceOverlay</c>, and is removed again by <see cref="Hide" />. It must never be left in the
    ///         scene - and it is deliberately NOT created by <c>Apply()</c>, so a layout rebuild cannot leave one
    ///         behind.
    ///     </para>
    ///     <para>
    ///         THE SCALE FACTOR IS NOT THE ASPECT RATIO. The art is 1672x941 and the design space is around
    ///         2025x1024 - close to, but not exactly, 16:9. The overlay is scaled by height and centred
    ///         horizontally, so the art's own vertical rhythm is preserved exactly and only the horizontal margins
    ///         shift. Stretching it to fill would hide precisely the horizontal errors this tool exists to find.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorReferenceOverlay
    {
        private const string OverlayName = "__ReferenceOverlay";

        private const string ReferencePath = CharacterCreatorAtlas.ReferenceImagePath;

        private static readonly Vector2 ReferenceSize = new Vector2(1672f, 941f);

        [MenuItem("Tools/Character Creator/Show Reference Overlay")]
        public static void Show()
        {
            Hide();

            var canvasGo = GameObject.Find("MainMenuCanvas");
            if (canvasGo == null)
            {
                Debug.LogWarning("[CharacterCreatorReferenceOverlay] MainMenuCanvas not found.");
                return;
            }

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ReferencePath);
            if (sprite == null)
            {
                Debug.LogWarning("[CharacterCreatorReferenceOverlay] Reference art not found at " + ReferencePath);
                return;
            }

            var go = new GameObject(OverlayName, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvasGo.transform, false);

            var canvasRt = (RectTransform)canvasGo.transform;

            // The overlay is STRETCHED TO THE CANVAS, per axis - which matches how the layout builder converts art
            // pixels (see CharacterCreatorUiMetrics.Scale). Scaling it uniformly by height instead would preserve
            // the art's proportions but not its framing, and would show the layout ~10% adrift on a display that is
            // not 16:9 when it is in fact exactly where the art puts it.

            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = false;
            img.raycastTarget = false;
            img.color = new Color(1f, 1f, 1f, 0.35f);

            go.transform.SetAsLastSibling();
            Debug.Log("[CharacterCreatorReferenceOverlay] Overlay shown over " + canvasRt.rect.size
                      + ". Call Hide() before capturing the layout.");
        }

        [MenuItem("Tools/Character Creator/Hide Reference Overlay")]
        public static void Hide()
        {
            // Searched by name across the whole active scene rather than by parent, so an overlay left behind by a
            // reload or a different canvas is still cleaned up.
            var existing = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var removed = 0;
            foreach (var t in existing)
            {
                if (t.name != OverlayName) continue;

                Object.DestroyImmediate(t.gameObject);
                removed++;
            }

            if (removed > 0) Debug.Log("[CharacterCreatorReferenceOverlay] Removed " + removed + " overlay(s).");
        }
    }
}
