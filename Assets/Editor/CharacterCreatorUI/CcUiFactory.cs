using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Shared construction primitives for the character-creator layout builder.
    /// </summary>
    /// <remarks>
    ///     FIND-OR-CREATE, EVERY TIME. The builder must be safe to run repeatedly, so nothing here ever assumes an
    ///     object is absent. <see cref="Node" /> reuses an existing child and resets the components it owns, which
    ///     is what makes a second run a no-op rather than a duplication.
    /// </remarks>
    public static class CcUiFactory
    {
        public const string SpriteDir = "Assets/02_Shared/Art/UI/Settings";
        public const string IconDir = "Assets/02_Shared/Art/UI/CharacterCreator/Icons";
        public const string PanelDir = "Assets/02_Shared/Art/UI/CharacterCreator/Panels";
        public const string FontDir = "Assets/02_Shared/Art/UI/Settings/Fonts";

        /// <summary>
        ///     Loads a sprite by name from one folder, and says so when there is nothing there.
        /// </summary>
        /// <remarks>
        ///     A MISS IS REPORTED RATHER THAN RETURNED. A null sprite handed to an <c>Image</c> does not draw nothing -
        ///     it draws a plain quad in the Image's colour, so a mistyped or never-extracted name appears as a solid
        ///     rectangle and looks deliberate. That is how a pale square sat at the end of the RANDOM button for
        ///     several runs: the lookup asked for <c>Icon_Dice</c>, and the extracted tiles are called
        ///     <c>Dice_Default</c> and friends. Naming the miss costs one log line and saves the hunt entirely.
        /// </remarks>
        private static Sprite Sp(string dir, string n)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(dir + "/" + n + ".png");
            if (sprite != null) return sprite;

            Debug.LogWarning("[CcUiFactory] No sprite named '" + n + "' in " + dir
                             + " - the Image that asked for it will draw as a plain quad.");
            return null;
        }

        public static Sprite Sprite(string n)
        {
            return Sp(SpriteDir, n);
        }

        public static Sprite Icon(string n)
        {
            return Sp(IconDir, n);
        }

        /// <summary>
        ///     Loads an extracted panel tile - a wide plate rather than a glyph - by file name.
        /// </summary>
        /// <remarks>
        ///     A THIRD FOLDER, AND IT MATTERS WHICH ONE IS ASKED. The extractor sorts tiles by their name prefix:
        ///     glyphs to Icons, and the wide plates - buttons, cards, slider tracks, name plates, box backgrounds,
        ///     the scrollbar - to Panels. Asking the wrong folder returns null, and a null sprite draws as a plain
        ///     quad rather than as nothing, so the mistake looks like a design choice.
        /// </remarks>
        public static Sprite Panel(string n)
        {
            return Sp(PanelDir, n);
        }

        /// <summary>
        ///     Loads one of the Montserrat faces by TYPE NAME rather than by type.
        /// </summary>
        /// <remarks>
        ///     COPIED FROM SettingsUiLayoutBuilder ON PURPOSE. From inside an editor assembly
        ///     <c>LoadAssetAtPath&lt;TMP_FontAsset&gt;</c> can return null for an asset that loads perfectly by the
        ///     same path from a runtime-compiled script, and an <c>is TMP_FontAsset</c> test fails too - the
        ///     signature of the type having two identities (duplicate TextMeshPro assemblies). That failure is
        ///     SILENT: every ApplyFont call keeps the old face and the whole typography pass reports success. It
        ///     shipped an entire settings page in LiberationSans before anyone noticed. Matching the type name
        ///     sidesteps the identity question completely.
        /// </remarks>
        public static Object Font(string n)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(FontDir + "/" + n + " SDF.asset");
            foreach (var a in assets)
                if (a != null && a.GetType().Name == "TMP_FontAsset")
                    return a;

            return null;
        }

        // ---------------------------------------------------------------- hierarchy

        public static RectTransform Node(Transform parent, string name)
        {
            var existing = parent.Find(name);
            if (existing != null) return (RectTransform)existing;

            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static RectTransform Box(Transform parent, string name, Rect designRect)
        {
            var rt = Node(parent, name);
            Place(rt, designRect);
            return rt;
        }

        /// <summary>
        ///     Places a rectangle expressed in the art's top-left coordinate space.
        /// </summary>
        /// <remarks>
        ///     THE PIVOT IS (0,1) AND THE Y OFFSET IS NEGATED, AND BOTH HALVES MATTER. Every figure in
        ///     <see cref="CharacterCreatorUiMetrics" /> is measured DOWN from the top-left of the 1920x1080 design
        ///     space, but a RectTransform's <c>anchoredPosition</c> is measured UP from the anchor with the pivot as
        ///     its origin. The first version of this passed the design Y straight through, which placed every
        ///     element one design-height too high - the name field landed at y +981 instead of -45, and the whole
        ///     composition vanished off the top of the screen while the prefab still read back "correct".
        /// </remarks>
        public static void Place(RectTransform rt, Rect designRect)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(designRect.x, -designRect.y);
            rt.sizeDelta = designRect.size;
        }

        /// <summary>
        ///     Places a control by its CENTRE, with the same top-left convention as <see cref="Place" />.
        /// </summary>
        /// <remarks>
        ///     The centre is expressed as a design point measured down from the top-left of the parent, matching
        ///     how the art is measured. Useful for controls that are visually centred on a point rather than hung
        ///     from a corner.
        /// </remarks>
        public static void PlaceCentred(RectTransform rt, Vector2 centreFromTopLeft, Vector2 size)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(centreFromTopLeft.x, -centreFromTopLeft.y);
            rt.sizeDelta = size;
        }

        /// <summary>Centres a child on a rectangle expressed in the PARENT's own top-left space.</summary>
        public static void PlaceCentred(RectTransform rt, Rect within)
        {
            PlaceCentred(rt, new Vector2(within.x + within.width * 0.5f, within.y + within.height * 0.5f),
                within.size);
        }

        /// <summary>
        ///     Places an element against a container that is anchored by proportion, using a fixed size and a fixed
        ///     inset in DESIGN UNITS.
        /// </summary>
        /// <remarks>
        ///     WHY PROPORTION PLUS A FIXED INSET, AND NOT ABSOLUTE DESIGN COORDINATES. The design space is NOT a
        ///     constant 1920x1080. <c>CanvasScaler</c> runs in ScaleWithScreenSize at match 0.5, so the reference
        ///     resolution is only the design size when the screen is exactly 16:9 - measured on this machine it is
        ///     2024.85 x 1024.08, and it changes with the window. Anything positioned at "design x 1053" therefore
        ///     lands somewhere different on every aspect ratio, which is exactly the failure the settings page hit
        ///     when it anchored both horizontal edges and only looked right at 1920 wide.
        ///     <para>
        ///         So containers that should keep a constant GUTTER from a screen edge are anchored by proportion
        ///         (a fraction of the parent), while their own SIZE and their distance from that edge stay in design
        ///         units, so the controls do not stretch or shrink with the window.
        ///     </para>
        /// </remarks>
        public static void PlaceAnchored(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 inset,
                                         Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = new Vector2(OffsetFor(anchor.x, inset.x), OffsetFor(anchor.y, inset.y));
            rt.sizeDelta = size;
        }

        /// <summary>
        ///     Converts an inset (a positive distance inward from the parent's edge) into an anchored offset for one
        ///     axis.
        /// </summary>
        /// <remarks>
        ///     AN ANCHOR AT THE FAR EDGE NEEDS THE INSET NEGATED, and getting this wrong is silent: the rect keeps
        ///     its size and its anchors, and simply sits flush against the edge. The first version of this multiplied
        ///     the inset by <c>(pivot - anchor) * 2</c> as a "sign" - which is exactly zero whenever the pivot equals
        ///     the anchor, the case every one of these helpers uses, so EVERY inset evaluated to zero and the whole
        ///     composition piled into the top-left corner while still reporting the right sizes.
        /// </remarks>
        private static float OffsetFor(float anchor, float inset)
        {
            if (anchor >= 0.99f) return -inset;    // pinned to the right / top edge
            if (anchor <= 0.01f) return inset;     // pinned to the left / bottom edge
            return 0f;                             // centred: the inset is symmetric and needs no offset
        }

        /// <summary>Shorthand: pinned to the top-left with a fixed inset, fixed size.</summary>
        public static void PlaceTopLeft(RectTransform rt, Vector2 inset, Vector2 size)
        {
            PlaceAnchored(rt, new Vector2(0f, 1f), new Vector2(0f, 1f), inset, size);
        }

        /// <summary>Shorthand: pinned to the top-right with a fixed inset, fixed size.</summary>
        public static void PlaceTopRight(RectTransform rt, Vector2 inset, Vector2 size)
        {
            PlaceAnchored(rt, new Vector2(1f, 1f), new Vector2(1f, 1f), inset, size);
        }

        /// <summary>Shorthand: pinned to the bottom-left with a fixed inset, fixed size.</summary>
        public static void PlaceBottomLeft(RectTransform rt, Vector2 inset, Vector2 size)
        {
            PlaceAnchored(rt, new Vector2(0f, 0f), new Vector2(0f, 0f), inset, size);
        }

        /// <summary>Anchors to the canvas edges, keeping a fixed inset from whichever edges are named.</summary>
        public static void Stretch(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>
        ///     Stretches a child across its parent AND clears the pivot/offset state a previous author left behind.
        /// </summary>
        /// <remarks>
        ///     <see cref="Stretch" /> alone is not enough on this panel. Several containers were authored with a
        ///     top-anchored pivot and a large anchoredPosition, and RectTransform keeps the anchored position when
        ///     the anchors change - so a container that is technically stretched to its parent still renders
        ///     hundreds of units away from it. That is what put the nine body rows a full viewport ABOVE the panel
        ///     they belong to, where a RectMask2D then clipped every one of them.
        /// </remarks>
        public static void StretchAndReset(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public static void Clear(Transform t)
        {
            for (var i = t.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(t.GetChild(i).gameObject);
        }

        // ---------------------------------------------------------------- components

        public static UnityEngine.UI.Image Image(RectTransform rt, Sprite sprite, Color color,
                                                  UnityEngine.UI.Image.Type type = UnityEngine.UI.Image.Type.Sliced)
        {
            var img = rt.GetComponent<UnityEngine.UI.Image>();
            if (img == null) img = rt.gameObject.AddComponent<UnityEngine.UI.Image>();
            img.sprite = sprite;
            img.color = color;
            img.type = type;
            img.preserveAspect = false;
            img.raycastTarget = false;
            return img;
        }

        public static TMPro.TextMeshProUGUI Text(RectTransform rt, string text, string fontName, float size,
                                                 Color color, TMPro.TextAlignmentOptions align)
        {
            var tmp = rt.GetComponent<TMPro.TextMeshProUGUI>();
            if (tmp == null) tmp = rt.gameObject.AddComponent<TMPro.TextMeshProUGUI>();
            ApplyFont(tmp, fontName, size, color);
            tmp.text = text;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            tmp.overflowMode = TMPro.TextOverflowModes.Overflow;
            return tmp;
        }

        /// <summary>
        ///     Sets a face through the serialized property rather than the <c>font</c> accessor.
        /// </summary>
        /// <remarks>
        ///     The accessor takes a <c>TMP_FontAsset</c>, which is exactly the type that has two identities inside
        ///     an editor assembly here. Writing <c>m_fontAsset</c> directly avoids a compile-time dependency on the
        ///     ambiguous type entirely. See <see cref="Font" /> for the full story.
        /// </remarks>
        public static void ApplyFont(TMPro.TextMeshProUGUI tmp, string fontName, float size, Color color)
        {
            if (tmp == null) return;

            var font = Font(fontName);
            if (font != null)
            {
                var so = new SerializedObject(tmp);
                var prop = so.FindProperty("m_fontAsset");
                if (prop != null)
                {
                    prop.objectReferenceValue = font;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            tmp.fontSize = size;
            tmp.color = color;
        }

        /// <summary>Lays a grunge tile over a surface so it matches the settings page's wear.</summary>
        public static void Wear(RectTransform target, string sprite, Color color, UnityEngine.UI.Image.Type type)
        {
            var name = "__Wear_" + sprite;
            var old = target.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var rt = Node(target, name);
            Stretch(rt, 0f, 0f, 0f, 0f);

            var img = Image(rt, Sprite(sprite), color, type);
            img.raycastTarget = false;
            rt.SetAsLastSibling();
        }

        /// <summary>Removes a child if it exists, so a builder step can retire an object it no longer needs.</summary>
        public static void Remove(Transform parent, string name)
        {
            if (parent == null) return;

            var t = parent.Find(name);
            if (t != null) Object.DestroyImmediate(t.gameObject);
        }
    }
}
