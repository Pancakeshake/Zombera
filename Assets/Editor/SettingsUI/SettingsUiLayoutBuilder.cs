using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Zombera.Editor.SettingsUI
{
    /// <summary>
    ///     Applies the reference art's measured geometry and palette to the main-menu settings page.
    /// </summary>
    /// <remarks>
    ///     THE NUMBERS COME FROM THE ART, NOT FROM TASTE. The reference was sampled at native resolution and every
    ///     figure below is a measurement converted to the 1920x1080 design canvas (the art is 1672x941, so a factor
    ///     of 1.148): nav rail 252 wide, content column 671 wide starting at x 339, rows on a 42px pitch, action
    ///     buttons 39 tall with APPLY 201x39 at the right edge. Colours are averages sampled from the art itself -
    ///     gold #D6A651, panel #0A0D10, rail #060709.
    ///     <para>
    ///         WHY THE CONTENT COLUMN IS NARROW. The reference is not a full-width panel: the art stays visible to
    ///         the right of the settings column, and BACK/APPLY float over it at the far right. Rows spanning the
    ///         whole width - which is what the page did before - is the single biggest departure from the art.
    ///     </para>
    /// </remarks>
    public static class SettingsUiLayoutBuilder
    {
        private const string PanelPath = "Assets/01_Game/08_UI/Prefabs/SettingsPanel_Modern.prefab";
        private const string TemplatePath = "Assets/01_Game/08_UI/Prefabs/SettingsPage_StyleA.prefab";
        private const string SpriteDir = "Assets/02_Shared/Art/UI/Settings";
        private const string FontDir = "Assets/02_Shared/Art/UI/Settings/Fonts";

        private static readonly Color Gold = new Color(0.839f, 0.655f, 0.318f, 1f);
        private static readonly Color GoldText = new Color(0.878f, 0.706f, 0.361f, 1f);
        private static readonly Color TitleColor = new Color(0.925f, 0.867f, 0.816f, 1f);
        private static readonly Color LabelColor = new Color(0.863f, 0.871f, 0.882f, 1f);
        private static readonly Color MutedColor = new Color(0.678f, 0.671f, 0.663f, 1f);
        private static readonly Color RailFill = new Color(0.024f, 0.027f, 0.035f, 0.96f);
        private static readonly Color ColumnFill = new Color(0.039f, 0.051f, 0.063f, 0.94f);
        private static readonly Color BackFill = new Color(0.047f, 0.055f, 0.067f, 1f);
        private static readonly Color DarkText = new Color(0.039f, 0.063f, 0.094f, 1f);

        private static Sprite Sp(string n) => AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + "/" + n + ".png");

        /// <summary>
        ///     Loads one of the generated Montserrat font assets, matched by TYPE NAME rather than by type.
        /// </summary>
        /// <remarks>
        ///     WHY NOT LoadAssetAtPath&lt;TMP_FontAsset&gt;. From inside this editor assembly that call returns null
        ///     for an asset that loads perfectly by the same path from a runtime-compiled script, and an
        ///     <c>is TMP_FontAsset</c> test on the loaded objects fails too. That is the signature of the type having
        ///     a different identity in the two compilation contexts - a duplicate TextMeshPro assembly - and it made
        ///     every ApplyFont call silently keep the old face, so the entire typography pass was a no-op that
        ///     reported success. Matching on the type NAME sidesteps type identity completely.
        /// </remarks>
        private static Object Ft(string n)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(FontDir + "/" + n + " SDF.asset");
            for (var i = 0; i < assets.Length; i++)
            {
                var a = assets[i];
                if (a != null && a.GetType().Name == "TMP_FontAsset") return a;
            }
            return null;
        }

        public static void Apply()
        {
            ApplyRowMetrics();

            var root = PrefabUtility.LoadPrefabContents(PanelPath);
            try
            {
                var t = root.transform;
                ApplyFrame(t);
                ApplyTitle(t);
                ApplyRail(t);
                ApplyColumn(t);
                ApplyBottomBar(t);
                RewireFactory(t);
                ApplySurfaceWear(t);
                PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
                Debug.Log("[SettingsUiLayoutBuilder] Layout applied.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            PropagateToHostPrefabs();
            AssetDatabase.Refresh();
        }

        /// <summary>
        ///     Clears stale overrides on the nested settings panel in the host menu prefabs.
        /// </summary>
        /// <remarks>
        ///     THE PAGE IS NESTED THREE DEEP: MainMenu.unity -> MainMenu.prefab -> SettingsPanel_Modern.prefab. An
        ///     override stored at the middle level wins over the source, so editing the panel appeared to do nothing
        ///     at runtime - the rail stayed 290 wide and the column 671 no matter what the source said, and the
        ///     prefab looked correct the whole time. Reverting here is what makes this builder idempotent: running it
        ///     is always enough to see its own changes on screen.
        /// </remarks>
        private static void PropagateToHostPrefabs()
        {
            string[] hosts =
            {
                "Assets/02_Shared/Prefabs/Systems/UI/Menus/MainMenu.prefab"
            };

            foreach (var host in hosts)
            {
                var root = PrefabUtility.LoadPrefabContents(host);
                try
                {
                    Transform panel = null;
                    foreach (var c in root.transform.GetComponentsInChildren<Transform>(true))
                        if (c.name == "SettingsPanel") { panel = c; break; }

                    if (panel == null || !PrefabUtility.IsPartOfPrefabInstance(panel.gameObject)) continue;

                    PrefabUtility.RevertPrefabInstance(panel.gameObject, InteractionMode.AutomatedAction);
                    ((RectTransform)panel).localScale = Vector3.one;
                    PrefabUtility.SaveAsPrefabAsset(root, host);
                    Debug.Log("[SettingsUiLayoutBuilder] Reverted stale overrides in " + host);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }

            RevertSceneOverrides();
        }

        /// <summary>
        ///     Clears overrides on the settings panel instance living in an open scene.
        /// </summary>
        /// <remarks>
        ///     THE CHAIN HAS FOUR LEVELS, NOT THREE: the scene hosts an instance of MainMenu.prefab, which hosts an
        ///     instance of the panel. Clearing overrides at the prefab level is not enough - an anchoredPosition or
        ///     sizeDelta stored on the scene's own instance still wins, which is how RESET TO DEFAULTS stayed 190x52
        ///     at (0,0) under the nav rail while every value in both prefabs read correctly.
        ///     <para>
        ///         The scene is then marked dirty rather than saved: deciding when World_Gen-scale scenes get written
        ///         is not this tool's call, and the user can see the change before committing it.
        ///     </para>
        /// </remarks>
        private static void RevertSceneOverrides()
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;

                foreach (var go in scene.GetRootGameObjects())
                {
                    foreach (var t in go.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name != "SettingsPanel") continue;
                        if (!PrefabUtility.IsPartOfPrefabInstance(t.gameObject)) continue;

                        PrefabUtility.RevertPrefabInstance(t.gameObject, InteractionMode.AutomatedAction);
                        ((RectTransform)t).localScale = Vector3.one;
                        EditorSceneManager.MarkSceneDirty(scene);
                        Debug.Log("[SettingsUiLayoutBuilder] Reverted stale overrides in scene '" + scene.name + "'.");
                    }
                }
            }
        }

        /// <summary>The shared row template lives in the other prefab, and sets the pitch for every tab.</summary>
        private static void ApplyRowMetrics()
        {
            var troot = PrefabUtility.LoadPrefabContents(TemplatePath);
            try
            {
                Transform tpl = null;
                foreach (var c in troot.transform.GetComponentsInChildren<Transform>(true))
                    if (c.name == "Templates") { tpl = c; break; }
                if (tpl == null) return;

                var row = tpl.Find("SettingsRow");
                if (row != null)
                {
                    var rt = (RectTransform)row;
                    rt.sizeDelta = new Vector2(0f, 46f);
                    var le = row.GetComponent<LayoutElement>();
                    if (le != null) { le.minHeight = 46f; le.preferredHeight = 46f; }
                }
                PrefabUtility.SaveAsPrefabAsset(troot, TemplatePath);
            }
            finally { PrefabUtility.UnloadPrefabContents(troot); }
        }

        // ---------------------------------------------------------------- frame

        private static void ApplyFrame(Transform t)
        {
            var frame = (RectTransform)t.Find("MainFrame");

            // HORIZONTAL IS FIXED FROM THE LEFT; VERTICAL STAYS STRETCHED. Both halves matter.
            //
            // The panel is a column down the left, so its width must come from the design and not from the screen.
            // Anchoring both horizontal edges with a right-hand inset (-810) only produced the reference's 1058px
            // panel at exactly 1920x1080 of design space - which, with CanvasScaler match=0.5, happens only at 16:9.
            // At 16:10 the design space narrows to ~1822 and the panel shrank to 960, less than the 1055 the rail
            // and column need, so the content overflowed its own border; at 21:9 the space widens to ~2225 and the
            // panel stretched to 1363, leaving a 300px void inside the frame. Pinning anchorMin.x == anchorMax.x
            // makes the width 1058 at every resolution and aspect, and the spare width falls to the artwork, which
            // is what the reference intends.
            //
            // Vertically it must NOT be fixed: a fixed 882 would run off the top of a 21:9 design space, which is
            // only ~932 tall. Stretching keeps the panel inside the screen, and CenterPanel's ScrollRect absorbs
            // the shortfall when the rows no longer fit.
            frame.anchorMin = new Vector2(0f, 0f);
            frame.anchorMax = new Vector2(0f, 1f);
            frame.pivot = new Vector2(0f, 0.5f);
            frame.offsetMin = new Vector2(52f, 126f);    // left edge at design x 52; bottom inset 126
            frame.offsetMax = new Vector2(1110f, -72f);  // right edge at design x 1110 -> width 1058, always

            // No outline around the page. A gold hairline was added here to separate the panel from the art; it
            // read as an unwanted frame in practice, so any existing one is removed rather than left behind.
            var border = t.Find("MainFrame/Border");
            if (border != null) Object.DestroyImmediate(border.gameObject);

            // OPAQUE, SO THE TITLE SCREEN CANNOT BLEED THROUGH. This was 0.45, and because the art above it is
            // itself 0.88, the composite left roughly 5% of whatever sat behind the panel showing through -
            // which is exactly the ghost of the main menu's QUIT button and title that was visible inside the
            // settings page. The art is the only backdrop the reference has; the menu underneath it is not.
            var back = t.Find("BackDrop");
            if (back != null)
            {
                var img = back.GetComponent<Image>();
                if (img != null) img.color = new Color(0f, 0f, 0f, 1f);
            }

            var vignette = t.Find("VignetteOverlay");
            if (vignette != null)
            {
                var img = vignette.GetComponent<Image>();
                if (img != null) img.color = new Color(0f, 0f, 0f, 0.30f);
            }

            var body = (RectTransform)t.Find("MainFrame/BodyRow");
            body.offsetMin = new Vector2(0f, 50f);
            body.offsetMax = new Vector2(0f, -81f);
            body.anchoredPosition = Vector2.zero;

            var h = body.GetComponent<HorizontalLayoutGroup>();
            if (h != null)
            {
                h.spacing = 10f;                 // rail ends at 330, column starts at 340
                h.childAlignment = TextAnchor.UpperLeft;
                h.childControlWidth = true;
                h.childForceExpandWidth = false;
            }
        }

        private static void ApplyTitle(Transform t)
        {
            var top = (RectTransform)t.Find("MainFrame/TopBar");
            if (top != null) top.sizeDelta = new Vector2(0f, 81f);

            var group = (RectTransform)t.Find("MainFrame/TopBar/TitleGroup");
            if (group != null)
            {
                group.sizeDelta = new Vector2(420f, 60f);
                group.anchoredPosition = new Vector2(29f, 0f);   // design x 81, matching the art's title inset
                var h = group.GetComponent<HorizontalLayoutGroup>();
                if (h != null) { h.spacing = 16f; h.childAlignment = TextAnchor.MiddleLeft; }
            }

            var label = t.Find("MainFrame/TopBar/TitleGroup/Label");
            if (label != null)
            {
                var tmp = label.GetComponent<TextMeshProUGUI>();
                ApplyFont(tmp, "ExtraBold", 56f, TitleColor);
                if (tmp != null) tmp.characterSpacing = 6f;
                ((RectTransform)label).sizeDelta = new Vector2(360f, 62f);
            }

            var close = t.Find("MainFrame/TopBar/TitleGroup/IconText");
            if (close != null)
            {
                var tmp = close.GetComponent<TextMeshProUGUI>();
                ApplyFont(tmp, "SemiBold", 26f, MutedColor);
            }
        }

        // ---------------------------------------------------------------- rail

        private static void ApplyRail(Transform t)
        {
            var nav = t.Find("MainFrame/BodyRow/LeftNavPanel");
            if (nav == null) return;

            var rt = (RectTransform)nav;
            rt.sizeDelta = new Vector2(275f, rt.sizeDelta.y);
            var le = nav.GetComponent<LayoutElement>();
            if (le != null) { le.preferredWidth = 275f; le.flexibleWidth = 0f; }

            var img = nav.GetComponent<Image>();
            if (img != null) { img.sprite = Sp("UI_Panel"); img.type = Image.Type.Sliced; img.color = RailFill; }

            var v = nav.GetComponent<VerticalLayoutGroup>();
            if (v != null)
            {
                v.padding = new RectOffset(10, 10, 10, 10);
                v.spacing = 2f;
                v.childForceExpandWidth = true;
                v.childAlignment = TextAnchor.UpperCenter;
            }

            foreach (var child in nav.GetComponentsInChildren<Transform>(true))
            {
                if (!child.name.EndsWith("_Button")) continue;
                StyleNavButton(child);
            }

            // Searched from the PANEL, not the rail. This runs once and moves the button into the action bar, so a
            // rail-scoped lookup finds nothing on every later run and the styling is silently skipped - which is
            // exactly how it kept a 219x39 size and its old offset after the reparent had already succeeded.
            Transform reset = null;
            foreach (var c in t.GetComponentsInChildren<Transform>(true))
                if (c.name == "ResetButton") { reset = c; break; }
            if (reset != null) MoveResetToBottomBar(t, reset);
        }

        private static void StyleNavButton(Transform btn)
        {
            var rt = (RectTransform)btn;
            rt.sizeDelta = new Vector2(0f, 76f);
            var le = btn.GetComponent<LayoutElement>();
            if (le != null) { le.minHeight = 76f; le.preferredHeight = 76f; }
            else { var n = btn.gameObject.AddComponent<LayoutElement>(); n.minHeight = 76f; n.preferredHeight = 76f; }

            var background = btn.Find("Background");
            if (background != null)
            {
                var bi = background.GetComponent<Image>();
                if (bi != null) { bi.sprite = Sp("UI_Panel"); bi.type = Image.Type.Sliced; }
            }

            var strip = btn.Find("SelectionRoot/AccentStrip");
            if (strip != null)
            {
                var si = strip.GetComponent<Image>();
                if (si != null) { si.sprite = Sp("UI_Field"); si.type = Image.Type.Sliced; si.color = Gold; }
                ((RectTransform)strip).sizeDelta = new Vector2(3f, 0f);
            }

            var gradient = btn.Find("SelectionRoot/Gradient");
            if (gradient != null)
            {
                var gi = gradient.GetComponent<Image>();
                if (gi != null) { gi.sprite = Sp("UI_Field"); gi.type = Image.Type.Sliced; gi.color = new Color(0.114f, 0.094f, 0.063f, 1f); }
            }

            var content = btn.Find("Content");
            if (content != null)
            {
                var h = content.GetComponent<HorizontalLayoutGroup>();
                if (h != null)
                {
                    h.padding = new RectOffset(18, 10, 0, 0);
                    h.spacing = 16f;
                    h.childAlignment = TextAnchor.MiddleLeft;
                    h.childControlWidth = false;
                    h.childControlHeight = false;
                    h.childForceExpandWidth = false;
                }
            }

            var icon = btn.Find("Content/Icon");
            if (icon != null)
            {
                ((RectTransform)icon).sizeDelta = new Vector2(26f, 26f);
                var ii = icon.GetComponent<Image>();
                var sprite = Sp("Icon_Nav_" + btn.name.Replace("_Button", string.Empty));
                if (ii != null && sprite != null) { ii.sprite = sprite; ii.preserveAspect = true; }
            }

            var label = btn.Find("Content/Text");
            if (label != null)
            {
                ((RectTransform)label).sizeDelta = new Vector2(170f, 30f);
                var tmp = label.GetComponent<TextMeshProUGUI>();
                ApplyFont(tmp, "SemiBold", 20f, MutedColor);
                if (tmp != null) tmp.characterSpacing = 6f;
            }

            var nav = btn.GetComponent<Zombera.UI.SettingsV2.SettingsNavigationButton>();
            if (nav != null)
            {
                var so = new SerializedObject(nav);
                var iconProp = so.FindProperty("_icon");
                if (iconProp != null && icon != null) iconProp.objectReferenceValue = icon.GetComponent<Image>();
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // ---------------------------------------------------------------- content column

        private static void ApplyColumn(Transform t)
        {
            var col = t.Find("MainFrame/BodyRow/CenterPanel");
            if (col == null) return;

            var rt = (RectTransform)col;
            rt.sizeDelta = new Vector2(770f, rt.sizeDelta.y);
            var le = col.GetComponent<LayoutElement>();
            if (le != null) { le.preferredWidth = 770f; le.flexibleWidth = 0f; }

            var img = col.GetComponent<Image>();
            if (img != null) { img.sprite = Sp("UI_Panel"); img.type = Image.Type.Sliced; img.color = ColumnFill; }

            var content = col.Find("Viewport/Content");
            if (content == null) return;

            // The column draws the category name and its description above the list, so the scroll area has to
            // start below them - otherwise the first row is laid out straight through the subtitle.
            var viewport = (RectTransform)col.Find("Viewport");
            viewport.offsetMin = new Vector2(0f, 0f);
            viewport.offsetMax = new Vector2(0f, -76f);

            MoveCategoryHeader(t, col);

            var v = content.GetComponent<VerticalLayoutGroup>();
            if (v != null)
            {
                v.padding = new RectOffset(22, 22, 22, 22);
                v.spacing = 0f;
                v.childForceExpandWidth = true;
                v.childAlignment = TextAnchor.UpperLeft;
            }
        }

        // ---------------------------------------------------------------- action bar

        private static void ApplyBottomBar(Transform t)
        {
            var bar = (RectTransform)t.Find("MainFrame/BottomBar");
            if (bar != null) bar.sizeDelta = new Vector2(0f, 50f);

            var container = t.Find("MainFrame/BottomBar/ButtonContainer");
            if (container == null) return;

            // Reference order is BACK then APPLY, reading left to right.
            var back = container.Find("BackButton");
            var apply = container.Find("ApplyButton");
            if (back != null) back.SetSiblingIndex(0);
            if (apply != null) apply.SetSiblingIndex(1);

            var crt = (RectTransform)container;
            crt.sizeDelta = new Vector2(355f, 50f);
            crt.anchoredPosition = new Vector2(-54f, 0f);

            var h = container.GetComponent<HorizontalLayoutGroup>();
            if (h != null) { h.spacing = 17f; h.childAlignment = TextAnchor.MiddleRight; h.childForceExpandWidth = false; }

            StyleActionButton(back, new Vector2(172f, 50f), BackFill, LabelColor, false);
            StyleActionButton(apply, new Vector2(166f, 50f), Gold, DarkText, true);
        }

        private static void StyleActionButton(Transform btn, Vector2 size, Color fill, Color text, bool primary)
        {
            if (btn == null) return;

            ((RectTransform)btn).sizeDelta = size;
            var le = btn.GetComponent<LayoutElement>();
            if (le != null) { le.preferredWidth = size.x; le.minWidth = size.x; }

            var img = btn.GetComponent<Image>();
            if (img != null) { img.sprite = Sp("UI_Field"); img.type = Image.Type.Sliced; img.color = fill; }

            var outline = btn.Find("Background");
            if (outline != null)
            {
                var oi = outline.GetComponent<Image>();
                if (oi != null)
                {
                    oi.sprite = Sp("UI_FieldOutline");
                    oi.type = Image.Type.Sliced;
                    oi.color = primary ? new Color(1f, 1f, 1f, 0.18f) : new Color(1f, 1f, 1f, 0.14f);
                }
            }

            var label = btn.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
            {
                ApplyFont(label, "Bold", 18f, text);
                label.characterSpacing = 6f;
                label.alignment = TextAlignmentOptions.Center;
            }

            // APPLY IS THE PRIMARY ACTION AND STAYS GOLD WHILE DISABLED. It ships non-interactable until something
            // changes, and Unity's default disabled tint multiplies colour by (0.78, 0.78, 0.78, 0.5) - the half
            // alpha is what turned the gold button into a dark smudge that read as missing rather than as waiting.
            // A slight 85% tint still separates enabled from disabled without hiding the button.
            var button = btn.GetComponent<Button>();
            if (button != null)
            {
                var colors = button.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
                colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
                colors.selectedColor = Color.white;
                colors.disabledColor = new Color(0.85f, 0.85f, 0.85f, 1f);
                colors.fadeDuration = 0.08f;
                button.colors = colors;
            }
        }

        /// <summary>
        ///     The reference puts RESET TO DEFAULTS under the content column, not inside the rail.
        /// </summary>
        /// <remarks>
        ///     It was previously a rail child, positioned by the rail's vertical layout group, which is what dragged
        ///     it off the left edge. Reparenting it into the action bar is what makes its position something the
        ///     design controls rather than a side effect of how many tabs exist.
        /// </remarks>
        private static void MoveResetToBottomBar(Transform t, Transform reset)
        {
            var bar = t.Find("MainFrame/BottomBar");
            if (bar == null) return;

            reset.SetParent(bar, false);
            reset.SetSiblingIndex(0);

            var rt = (RectTransform)reset;
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(321f, 0f);   // design x 373, the content column's text inset
            rt.sizeDelta = new Vector2(258f, 50f);

            var img = reset.GetComponent<Image>();
            if (img != null) { img.sprite = Sp("UI_FieldOutline"); img.type = Image.Type.Sliced; img.color = new Color(1f, 1f, 1f, 0.22f); }

            var label = reset.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
            {
                ApplyFont(label, "SemiBold", 15f, GoldText);
                label.characterSpacing = 4f;
                label.alignment = TextAlignmentOptions.Center;
            }
        }

        /// <summary>
        ///     Re-points the row factory at the rebuilt templates.
        /// </summary>
        /// <remarks>
        ///     THE BUILDERS DESTROY AND RECREATE THE TEMPLATE OBJECTS, which silently orphans every field that
        ///     referenced them. The symptom is not an error but an empty list: the factory instantiates a null
        ///     template, returns null, and the tab draws with no rows at all. Pointing the six fields at the new
        ///     objects is what closes that gap.
        ///     <para>
        ///         The templates live in the other prefab and are referenced AS ASSET OBJECTS (through the loaded
        ///         prefab root, not through <c>LoadPrefabContents</c>, which returns throwaway scene objects that
        ///         would not survive the save).
        ///     </para>
        /// </remarks>
        private static void RewireFactory(Transform t)
        {
            var factory = t.Find("MainFrame/BodyRow/CenterPanel")?.GetComponent<Zombera.UI.SettingsV2.SettingsRowFactory>();
            if (factory == null) { Debug.LogWarning("[SettingsUiLayoutBuilder] Row factory not found; rows will be empty."); return; }

            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePath);
            var templates = sourcePrefab == null ? null : sourcePrefab.transform.Find("Templates");
            if (templates == null) { Debug.LogWarning("[SettingsUiLayoutBuilder] Templates root not found."); return; }

            var so = new SerializedObject(factory);
            Assign(so, "_sectionHeaderTemplate", templates, "SectionHeader");
            Assign(so, "_settingsRowTemplate", templates, "SettingsRow");
            Assign(so, "_dropdownTemplate", templates, "DropdownTemplate");
            Assign(so, "_toggleTemplate", templates, "ToggleTemplate");
            Assign(so, "_sliderTemplate", templates, "SliderTemplate");
            Assign(so, "_segmentedTemplate", templates, "SegmentedTemplate");
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Assign(SerializedObject so, string field, Transform templates, string name)
        {
            var prop = so.FindProperty(field);
            if (prop == null) return;

            var child = templates.Find(name);
            prop.objectReferenceValue = child == null ? null : child.gameObject;
        }

        private static void ApplyFont(TextMeshProUGUI tmp, string fontName, float size, Color color)
        {
            if (tmp == null) return;

            // The face goes in through the serialized property, for the type-identity reason documented on Ft().
            var font = Ft(fontName);
            if (font != null)
            {
                var so = new SerializedObject(tmp);
                var prop = so.FindProperty("m_fontAsset");
                if (prop != null) { prop.objectReferenceValue = font; so.ApplyModifiedPropertiesWithoutUndo(); }
            }

            tmp.fontSize = size;
            tmp.color = color;
        }

        /// <summary>
        ///     Moves the category name and description out of the right-hand panel and into the content column.
        /// </summary>
        /// <remarks>
        ///     THE REFERENCE HAS NO RIGHT-HAND PANEL. It draws the category name and its one-line description at the
        ///     top of the settings column, directly above the rows. The page instead held them in a separate
        ///     <c>RightInfoPanel</c> - which the controller hides on any window narrower than 1024px, so on a
        ///     1013px-wide view the heading disappeared altogether while its text was still being written every
        ///     time a tab was clicked.
        ///     <para>
        ///         The objects are MOVED, not recreated, so the controller's serialized references to them stay
        ///         valid. The emptied panel is then switched off and the controller's reference to it cleared, so it
        ///         cannot be re-enabled into an empty dark column on a wider window.
        ///     </para>
        /// </remarks>
        private static void MoveCategoryHeader(Transform t, Transform column)
        {
            var panel = t.Find("MainFrame/BodyRow/RightInfoPanel");
            if (panel == null) return;

            var title = panel.Find("InfoTitle");
            var description = panel.Find("InfoDescription");

            if (title != null)
            {
                title.SetParent(column, false);
                PlaceHeader((RectTransform)title, -10f, 34f);
                var tmp = title.GetComponent<TextMeshProUGUI>();
                ApplyFont(tmp, "ExtraBold", 30f, GoldText);
                if (tmp != null) { tmp.characterSpacing = 4f; tmp.alignment = TextAlignmentOptions.TopLeft; }
            }

            if (description != null)
            {
                description.SetParent(column, false);
                PlaceHeader((RectTransform)description, -46f, 28f);
                var tmp = description.GetComponent<TextMeshProUGUI>();
                ApplyFont(tmp, "Regular", 18f, new Color(0.725f, 0.718f, 0.710f, 1f));
                if (tmp != null) tmp.alignment = TextAlignmentOptions.TopLeft;
            }

            panel.gameObject.SetActive(false);

            var controller = t.GetComponent<Zombera.UI.SettingsV2.SettingsPageController>();
            if (controller != null)
            {
                var so = new SerializedObject(controller);
                var prop = so.FindProperty("_rightPanel");
                if (prop != null) { prop.objectReferenceValue = null; so.ApplyModifiedPropertiesWithoutUndo(); }
            }
        }

        private static void PlaceHeader(RectTransform rt, float y, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(-40f, height);
        }

        // ---------------------------------------------------------------- surface wear

        /// <summary>
        ///     Wears the surfaces the reference shows as weathered: the heavy display headings, the primary button,
        ///     and the two panel faces.
        /// </summary>
        /// <remarks>
        ///     WHAT MAKES THIS THE BIGGEST VISUAL WIN. Everything here was flat vector colour, which reads clean and
        ///     digital; the reference reads as worn industrial metal. The difference is texture, not hue - and it
        ///     costs three generated greyscale tiles rather than any new art.
        ///     <para>
        ///         THE HEADINGS WEAR THROUGH THE FONT'S OWN FACE SLOT rather than a baked image. TMP's
        ///         distance-field shader multiplies a face texture into the glyph coverage, so the letters keep their
        ///         SDF outline - crisp at any size, and still real text. Painting the title into a sprite would have
        ///         meant re-baking it per resolution and losing the ability to change the string.
        ///     </para>
        /// </remarks>
        private static void ApplySurfaceWear(Transform t)
        {
            var worn = EnsureWornHeadingMaterial();

            // Title and category heading share the heavy display face, which is the set the reference wears.
            if (worn != null)
            {
                ApplyWornMaterial(t.Find("MainFrame/TopBar/TitleGroup/Label"), worn);
                ApplyWornMaterial(t.Find("MainFrame/BodyRow/CenterPanel/InfoTitle"), worn);
            }

            // The primary action is scuffed metal, not a flat gold pill.
            var apply = t.Find("MainFrame/BottomBar/ButtonContainer/ApplyButton");
            AddWearOverlay(apply, "Grunge_Scratch", new Color(0f, 0f, 0f, 0.22f), Image.Type.Simple);
            AddWearOverlay(apply, "Grunge_Fine", new Color(0f, 0f, 0f, 0.12f), Image.Type.Simple);

            // The panels get a light tooth only: they are already dark, so anything heavier turns them muddy.
            AddWearOverlay(t.Find("MainFrame/BodyRow/LeftNavPanel"), "Grunge_Fine", new Color(1f, 1f, 1f, 0.035f), Image.Type.Tiled);
            AddWearOverlay(t.Find("MainFrame/BodyRow/CenterPanel"), "Grunge_Fine", new Color(1f, 1f, 1f, 0.030f), Image.Type.Tiled);
        }

        /// <summary>
        ///     Creates (once) a material preset for the display face with grunge bound into its Face slot.
        /// </summary>
        /// <remarks>
        ///     A PRESET, NOT AN EDIT TO THE FONT ASSET. Writing the texture onto the shared font material would wear
        ///     every string using that face - including the ones that should stay clean - and would edit an imported
        ///     asset in place. A preset leaves the font untouched and can be swapped per text object.
        /// </remarks>
        private static Material EnsureWornHeadingMaterial()
        {
            const string path = "Assets/02_Shared/Art/UI/Settings/Fonts/Montserrat-ExtraBold SDF Worn.mat";

            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            var font = Ft("ExtraBold");
            if (font == null) return null;

            // Read the source material reflectively: Ft returns an Object precisely so it is not tied to a type
            // identity, which means the strongly-typed .material accessor is not available here.
            var matProp = font.GetType().GetProperty("material");
            var sourceMat = matProp == null ? null : matProp.GetValue(font) as Material;
            if (sourceMat == null) return null;

            var mat = new Material(sourceMat) { name = "Montserrat-ExtraBold SDF Worn" };
            var grunge = AssetDatabase.LoadAssetAtPath<Texture2D>(SpriteDir + "/Grunge_Wear.png");

            if (grunge != null && mat.HasProperty("_FaceTex"))
            {
                mat.SetTexture("_FaceTex", grunge);
                // Repeat within the glyph UV span so each letter samples a different patch of wear rather than every
                // letter sharing one stretched copy.
                if (mat.HasProperty("_FaceTex_ST")) mat.SetVector("_FaceTex_ST", new Vector4(3.5f, 3.5f, 0f, 0f));
            }
            if (mat.HasProperty("_FaceColor")) mat.SetColor("_FaceColor", Color.white);

            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void ApplyWornMaterial(Transform target, Material worn)
        {
            if (target == null) return;
            var tmp = target.GetComponent<TextMeshProUGUI>();
            if (tmp == null) return;
            tmp.fontSharedMaterial = worn;
        }

        /// <summary>Lays a grunge tile over a surface. Idempotent: an existing overlay is replaced, not stacked.</summary>
        private static void AddWearOverlay(Transform target, string sprite, Color color, Image.Type type)
        {
            if (target == null) return;

            string name = "__Wear_" + sprite;
            var old = target.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(target, false);

            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var img = go.AddComponent<Image>();
            img.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + "/" + sprite + ".png");
            img.type = type;
            img.color = color;
            img.raycastTarget = false;

            go.transform.SetAsLastSibling();
        }
    }
}
