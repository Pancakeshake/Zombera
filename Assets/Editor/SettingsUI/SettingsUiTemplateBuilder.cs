using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.SettingsUI
{
    /// <summary>
    ///     Rebuilds the four settings row control templates into real, working widgets.
    /// </summary>
    /// <remarks>
    ///     WHY A BUILDER RATHER THAN HAND-AUTHORED PREFAB CONTENT. The shipped templates were placeholder graphics:
    ///     the dropdown carried a <c>TMP_Dropdown</c> with no text object anywhere inside it (so <c>captionText</c>
    ///     was unassigned and the chosen value could never display) and a full-bleed gold <c>Border</c> child that
    ///     painted over the control; the toggle had a <c>Toggle</c> with no knob; the slider had no value readout.
    ///     Each needs a specific child hierarchy with exact anchors for the Unity component to drive - the slider
    ///     rewrites its fill and handle anchors every frame, for instance - which is far more reliable expressed as
    ///     construction code than as YAML edited by hand.
    ///     <para>
    ///         IDEMPOTENT. Every template is destroyed and rebuilt from scratch, so running it twice is safe.
    ///     </para>
    /// </remarks>
    public static class SettingsUiTemplateBuilder
    {
        private const string PrefabPath = "Assets/01_Game/08_UI/Prefabs/SettingsPage_StyleA.prefab";
        private const string SpriteDir = "Assets/02_Shared/Art/UI/Settings";
        private const string FontDir = "Assets/02_Shared/Art/UI/Settings/Fonts";

        // Reference palette, sampled from the supplied art.
        private static readonly Color Gold = new Color(0.839f, 0.655f, 0.318f, 1f);
        private static readonly Color FieldFill = new Color(0.067f, 0.071f, 0.082f, 1f);
        private static readonly Color FieldBorder = new Color(0.227f, 0.227f, 0.235f, 1f);
        private static readonly Color TrackFill = new Color(0.090f, 0.090f, 0.102f, 1f);
        private static readonly Color ValueText = new Color(0.824f, 0.847f, 0.855f, 1f);
        private static readonly Color HandleColor = new Color(0.910f, 0.910f, 0.910f, 1f);
        private static readonly Color ItemBg = new Color(0.055f, 0.059f, 0.067f, 1f);

        private static Sprite Sp(string n) => AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + "/" + n + ".png");
        private static TMP_FontAsset Ft(string n) => AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontDir + "/" + n + " SDF.asset");

        public static void Rebuild()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                Transform tpl = FindTemplates(root.transform);
                if (tpl == null) { Debug.LogError("[SettingsUiTemplateBuilder] Templates root not found."); return; }

                Replace(tpl, "SettingsRow", BuildRow);
                Replace(tpl, "DropdownTemplate", BuildDropdown);
                Replace(tpl, "ToggleTemplate", BuildToggle);
                Replace(tpl, "SliderTemplate", BuildSlider);
                Replace(tpl, "SegmentedTemplate", BuildSegmented);
                Replace(tpl, "SectionHeader", BuildSectionHeader);

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log("[SettingsUiTemplateBuilder] Templates rebuilt.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.Refresh();
        }

        private static Transform FindTemplates(Transform root)
        {
            foreach (var c in root.GetComponentsInChildren<Transform>(true))
                if (c.name == "Templates") return c;
            return null;
        }

        private static void Replace(Transform parent, string name, System.Action<Transform> build)
        {
            var old = parent.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            build(go.transform);
        }

        // ---------------------------------------------------------------- row + header

        /// <summary>The row shell: a label that absorbs slack and a fixed control column.</summary>
        private static void BuildRow(Transform t)
        {
            R(t).sizeDelta = new Vector2(0f, 46f);
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 46f;
            le.preferredHeight = 46f;

            var h = t.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 20f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleLeft;

            var row = t.gameObject.AddComponent<Zombera.UI.SettingsV2.SettingsRowUI>();

            var label = New("Label", t);
            var lrt = R(label);
            lrt.sizeDelta = new Vector2(240f, 46f);
            var lle = label.AddComponent<LayoutElement>();
            lle.preferredWidth = 240f;
            lle.flexibleWidth = 1f;
            Txt(label, "Setting", "Regular", 20f, new Color(0.863f, 0.871f, 0.882f, 1f),
                TextAlignmentOptions.Left);

            var cc = New("ControlContainer", t);
            R(cc).sizeDelta = new Vector2(400f, 46f);
            var cle = cc.AddComponent<LayoutElement>();
            cle.preferredWidth = 400f;
            cle.flexibleWidth = 0f;

            // NOTE: no divider child here. The row root carries a HorizontalLayoutGroup, so any extra child is
            // laid out as another COLUMN - a divider added here became a third cell that pushed the control out
            // of the row and made every row render blank.
            var so = new SerializedObject(row);
            so.FindProperty("_label").objectReferenceValue = label.GetComponent<TextMeshProUGUI>();
            so.FindProperty("_controlContainer").objectReferenceValue = R(cc);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildSectionHeader(Transform t)
        {
            R(t).sizeDelta = new Vector2(0f, 28f);
            var le = t.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 28f;
            le.preferredHeight = 28f;
            Txt(t.gameObject, "SECTION", "ExtraBold", 20f, Gold, TextAlignmentOptions.Left);

            var divider = New("Divider", t);
            var drt = R(divider);
            drt.anchorMin = new Vector2(0f, 0f);
            drt.anchorMax = new Vector2(1f, 0f);
            drt.pivot = new Vector2(0.5f, 0f);
            drt.anchoredPosition = Vector2.zero;
            drt.sizeDelta = new Vector2(0f, 1f);
            Img(divider, Sp("UI_Field"), new Color(1f, 1f, 1f, 0.10f), true);
        }

        // ---------------------------------------------------------------- dropdown

        /// <summary>
        ///     A real dropdown: dark field, caption, chevron, and the popup list TMP clones when it opens.
        /// </summary>
        private static void BuildDropdown(Transform t)
        {
            var rt = R(t);
            rt.sizeDelta = new Vector2(270f, 46f);
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = Vector2.zero;

            var bg = Img(t.gameObject, Sp("UI_Field"), FieldFill, true);
            var dropdown = t.gameObject.AddComponent<TMP_Dropdown>();
            dropdown.targetGraphic = bg;
            dropdown.transition = Selectable.Transition.ColorTint;

            var border = New("Border", t);
            Stretch(R(border), 0f, 0f, 0f, 0f);
            Img(border, Sp("UI_FieldOutline"), FieldBorder, true);
            border.GetComponent<Image>().raycastTarget = false;

            var label = New("Label", t);
            Stretch(R(label), 16f, 0f, 34f, 0f);
            var caption = Txt(label, "Option", "Regular", 20f, ValueText, TextAlignmentOptions.Left);
            caption.raycastTarget = false;

            var arrow = New("Arrow", t);
            var art = R(arrow);
            art.anchorMin = new Vector2(1f, 0.5f);
            art.anchorMax = new Vector2(1f, 0.5f);
            art.pivot = new Vector2(1f, 0.5f);
            art.anchoredPosition = new Vector2(-14f, 0f);
            art.sizeDelta = new Vector2(16f, 16f);
            var ai = Img(arrow, Sp("UI_Chevron"), new Color(0.69f, 0.68f, 0.67f, 1f), false);
            ai.raycastTarget = false;

            var template = BuildDropdownList(t);
            dropdown.template = R(template);
            dropdown.captionText = caption;
            dropdown.itemText = template.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        /// <summary>The popup list TMP_Dropdown clones on open. Left inactive; TMP activates its own copy.</summary>
        private static GameObject BuildDropdownList(Transform parent)
        {
            var template = New("Template", parent);
            var trt = R(template);
            trt.anchorMin = new Vector2(0f, 0f);
            trt.anchorMax = new Vector2(1f, 0f);
            trt.pivot = new Vector2(0.5f, 1f);
            trt.anchoredPosition = new Vector2(0f, -4f);
            trt.sizeDelta = new Vector2(0f, 220f);
            Img(template, Sp("UI_Panel"), new Color(0.043f, 0.047f, 0.055f, 0.98f), true);

            var scroll = template.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 20f;

            var viewport = New("Viewport", template.transform);
            Stretch(R(viewport), 0f, 0f, 0f, 0f);
            var vpImg = Img(viewport, Sp("UI_Field"), new Color(0f, 0f, 0f, 0.001f), true);
            vpImg.raycastTarget = true;
            viewport.AddComponent<RectMask2D>();

            var content = New("Content", viewport.transform);
            var crt = R(content);
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.anchoredPosition = Vector2.zero;
            crt.sizeDelta = new Vector2(0f, 32f);

            var item = New("Item", content.transform);
            var irt = R(item);
            irt.anchorMin = new Vector2(0f, 0.5f);
            irt.anchorMax = new Vector2(1f, 0.5f);
            irt.pivot = new Vector2(0.5f, 0.5f);
            irt.anchoredPosition = Vector2.zero;
            irt.sizeDelta = new Vector2(0f, 32f);

            var itemBg = Img(item, Sp("UI_Field"), ItemBg, true);
            var toggle = item.AddComponent<Toggle>();
            toggle.targetGraphic = itemBg;
            toggle.transition = Selectable.Transition.ColorTint;

            var check = New("Item Checkmark", item.transform);
            var chrt = R(check);
            chrt.anchorMin = new Vector2(0f, 0.5f);
            chrt.anchorMax = new Vector2(0f, 0.5f);
            chrt.pivot = new Vector2(0f, 0.5f);
            chrt.anchoredPosition = new Vector2(10f, 0f);
            chrt.sizeDelta = new Vector2(8f, 8f);
            var chi = Img(check, Sp("UI_Knob"), Gold, false);
            chi.raycastTarget = false;

            var itemLabel = New("Item Label", item.transform);
            Stretch(R(itemLabel), 26f, 0f, 12f, 0f);
            var il = Txt(itemLabel, "Option", "Regular", 19f, ValueText, TextAlignmentOptions.Left);
            il.raycastTarget = false;

            toggle.graphic = chi;
            template.SetActive(false);

            scroll.viewport = R(viewport);
            scroll.content = crt;
            return template;
        }

        // ---------------------------------------------------------------- toggle

        /// <summary>
        ///     The switch is a painted strip of frames, so this is one Image plus a frame player - not the composed
        ///     pill-plus-knob it started as, nor the two-sprite cut it briefly became.
        /// </summary>
        private static void BuildToggle(Transform t)
        {
            var rt = R(t);
            // Sized to the art's own 2.07:1 so the bezel stays circular; forcing it to the reference toggle's
            // much flatter ratio would turn the knob into an oval.
            rt.sizeDelta = new Vector2(76f, 37f);
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = Vector2.zero;

            const int frameCount = 8;
            var frames = new Sprite[frameCount];
            for (var i = 0; i < frameCount; i++) frames[i] = Sp("Toggle_" + i);

            var img = Img(t.gameObject, frames[0], Color.white, false);
            img.preserveAspect = false;

            var toggle = t.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = img;
            toggle.transition = Selectable.Transition.None;   // the art carries its own state colours
            toggle.graphic = null;

            var visual = t.gameObject.AddComponent<Zombera.UI.SettingsV2.SettingsToggleVisual>();
            var so = new SerializedObject(visual);
            so.FindProperty("_image").objectReferenceValue = img;
            so.FindProperty("_duration").floatValue = 0.18f;
            so.FindProperty("_enabledTint").colorValue = Color.white;
            so.FindProperty("_disabledTint").colorValue = new Color(1f, 1f, 1f, 0.45f);

            var arr = so.FindProperty("_frames");
            arr.arraySize = frameCount;
            for (var i = 0; i < frameCount; i++)
                arr.GetArrayElementAtIndex(i).objectReferenceValue = frames[i];

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- slider

        /// <summary>Track, gold fill, handle and a formatted value readout.</summary>
        private static void BuildSlider(Transform t)
        {
            var rt = R(t);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;

            var hit = Img(t.gameObject, Sp("UI_Field"), new Color(0f, 0f, 0f, 0f), true);
            var slider = t.gameObject.AddComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            slider.direction = Slider.Direction.LeftToRight;
            slider.wholeNumbers = false;   // snapping would leave 0..1 settings a choice of two values

            var track = New("Track", t);
            var trt = R(track);
            trt.anchorMin = new Vector2(0f, 0.5f);
            trt.anchorMax = new Vector2(0f, 0.5f);
            trt.pivot = new Vector2(0f, 0.5f);
            trt.anchoredPosition = Vector2.zero;
            trt.sizeDelta = new Vector2(300f, 6f);
            var ti = Img(track, Sp("UI_Track"), TrackFill, true);
            ti.raycastTarget = false;

            // The Slider rewrites the fill's anchors every frame; the parent defines the travel region.
            var fillArea = New("Fill Area", t);
            var fart = R(fillArea);
            fart.anchorMin = new Vector2(0f, 0.5f);
            fart.anchorMax = new Vector2(0f, 0.5f);
            fart.pivot = new Vector2(0f, 0.5f);
            fart.anchoredPosition = Vector2.zero;
            fart.sizeDelta = new Vector2(300f, 18f);

            var fill = New("Fill", fillArea.transform);
            Stretch(R(fill), 0f, 0f, 0f, 0f);
            R(fill).sizeDelta = new Vector2(0f, -12f);
            var fi = Img(fill, Sp("UI_Track"), Gold, true);
            fi.raycastTarget = false;

            var slideArea = New("Handle Slide Area", t);
            var sart = R(slideArea);
            sart.anchorMin = new Vector2(0f, 0.5f);
            sart.anchorMax = new Vector2(0f, 0.5f);
            sart.pivot = new Vector2(0f, 0.5f);
            sart.anchoredPosition = Vector2.zero;
            sart.sizeDelta = new Vector2(300f, 17f);

            var handle = New("Handle", slideArea.transform);
            var hrt = R(handle);
            hrt.anchorMin = new Vector2(0f, 0f);
            hrt.anchorMax = new Vector2(0f, 1f);
            hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.anchoredPosition = Vector2.zero;
            hrt.sizeDelta = new Vector2(13f, 0f);
            Img(handle, Sp("UI_Handle"), HandleColor, true);

            var valueGo = New("ValueLabel", t);
            var vrt = R(valueGo);
            vrt.anchorMin = new Vector2(0f, 0.5f);
            vrt.anchorMax = new Vector2(0f, 0.5f);
            vrt.pivot = new Vector2(0f, 0.5f);
            vrt.anchoredPosition = new Vector2(314f, 0f);
            vrt.sizeDelta = new Vector2(86f, 46f);
            var value = Txt(valueGo, "0", "Regular", 20f, ValueText, TextAlignmentOptions.Left);
            value.raycastTarget = false;

            slider.targetGraphic = hit;
            slider.fillRect = R(fill);
            slider.handleRect = hrt;

            var readout = t.gameObject.AddComponent<Zombera.UI.SettingsV2.SettingsSliderValueLabel>();
            var so = new SerializedObject(readout);
            so.FindProperty("_valueLabel").objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- segmented

        /// <summary>
        ///     A row of exclusive buttons. One authored segment is cloned per option by the control itself, so this
        ///     template serves a two-way Display Mode and a three-way Blood &amp; Gore alike.
        /// </summary>
        private static void BuildSegmented(Transform t)
        {
            var rt = R(t);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;

            var container = New("Container", t);
            Stretch(R(container), 0f, 0f, 0f, 0f);
            var h = container.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 6f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleCenter;

            var segment = New("Segment", container.transform);
            var srt = R(segment);
            srt.sizeDelta = Vector2.zero;
            var simg = Img(segment, Sp("UI_Field"), new Color(0.067f, 0.071f, 0.082f, 1f), true);
            var sbtn = segment.AddComponent<Button>();
            sbtn.targetGraphic = simg;
            sbtn.transition = Selectable.Transition.ColorTint;

            var labelGo = New("Label", segment.transform);
            Stretch(R(labelGo), 6f, 0f, 6f, 0f);
            var lbl = Txt(labelGo, "Option", "SemiBold", 17f, new Color(0.824f, 0.847f, 0.855f, 1f),
                TextAlignmentOptions.Center);
            lbl.raycastTarget = false;

            var control = t.gameObject.AddComponent<Zombera.UI.SettingsV2.SettingsSegmentedControl>();
            var so = new SerializedObject(control);
            so.FindProperty("_container").objectReferenceValue = R(container);
            so.FindProperty("_segmentTemplate").objectReferenceValue = sbtn;
            so.ApplyModifiedPropertiesWithoutUndo();

            // The authored segment exists only to be cloned, so it must not be visible or clickable itself.
            segment.SetActive(false);
        }

        // ---------------------------------------------------------------- helpers

        private static GameObject New(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static RectTransform R(Transform t) => (RectTransform)t;
        private static RectTransform R(GameObject go) => (RectTransform)go.transform;

        private static void Stretch(RectTransform rt, float l, float b, float r, float t)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(l, b);
            rt.offsetMax = new Vector2(-r, -t);
        }

        private static Image Img(GameObject go, Sprite sprite, Color color, bool sliced)
        {
            var img = go.GetComponent<Image>();
            if (img == null) img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            img.preserveAspect = false;
            return img;
        }

        private static TextMeshProUGUI Txt(GameObject go, string text, string fontName, float size, Color color,
                                           TextAlignmentOptions align)
        {
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (tmp == null) tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            var font = Ft(fontName);
            if (font != null) tmp.font = font;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = align;
            tmp.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            return tmp;
        }
    }
}
