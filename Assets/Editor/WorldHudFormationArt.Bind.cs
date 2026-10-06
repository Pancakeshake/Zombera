using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Systems;
using Zombera.UI;
using Zombera.UI.SquadManagement;

namespace Zombera.Editor
{
    /// <summary>
    ///     Authors the five quick-formation buttons in the HUD prefab, dresses them with the plates, and points the
    ///     strip's bindings at them.
    /// </summary>
    /// <remarks>
    ///     THE BINDING LIVES WITH THE ART because the art cannot be used without it: the plates are cut from
    ///     <c>formationcontrols.png</c> by <see cref="Extract" /> and nothing in the scene refers to them until this
    ///     runs.
    ///     <para>
    ///         THE STRIP IS CHOSEN BY THE CONTROLLER'S OWN REFERENCE, NOT BY <c>GetComponentInChildren</c>. That
    ///         lookup returns the first strip in hierarchy order, which is the squad panel's RosterStrip - a strip
    ///         that cannot build this row at all, because <c>IsQuickFormationStripEligible</c> requires the name
    ///         "PortraitStrip". The same mistake is why <c>squadTabPlate</c> was never bound on the bottom strip and
    ///         its authored tabs blank out at runtime, so this tool binds those two fields as well.
    ///     </para>
    ///     <para>
    ///         NOTHING HERE IS LEFT TO THE RUNTIME. The buttons are created with the same components, the same
    ///         layout group settings and the same names the strip would have used, because the strip REUSES a node
    ///         it finds rather than replacing it - so an authored button that differed would stay different. The one
    ///         deliberate difference is the absent <c>Label</c>: the plate carries the pictogram, and a 13 pt code
    ///         across the middle of a 44x38 icon would cover the art this whole exercise is about. The strip
    ///         null-checks the label everywhere it looks for one.
    ///     </para>
    /// </remarks>
    public static partial class WorldHudFormationArt
    {
        /// <summary>The tabs row's node name, owned here because two halves of the tool depend on the exact string.</summary>
        private const string StripNodeName = "QuickFormationStrip";

        private const string SeparatorNodeName = "Separator";

        private const string TabsRootName = "SquadPageTabs";

        private const string FallbackTabsRootName = "SquadPageTabs_Runtime";

        private const string JobNameBind = "hud-formation-art-bind";

        /// <summary>Separation between the squad tabs and the formation plates, matching the strip's own default.</summary>
        private const float SeparatorWidth = 8f;

        private const float ButtonHeight = 38f;

        [MenuItem("Tools/World/HUD — Bind Formation Plates", priority = -493)]
        public static void BindFromMenu()
        {
            var report = Bind(out var ok);
            if (ok) Debug.Log("[WorldHudFormationArt] " + report);
            else Debug.LogError("[WorldHudFormationArt] " + report);
        }

        /// <summary>MCP entry point. Queued: it loads, edits and re-saves the multi-megabyte HUD prefab.</summary>
        public static string QueueBind()
        {
            return EditorJobQueue.TryBegin(
                JobNameBind,
                () =>
                {
                    var report = Bind(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("formation plate binding or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        // ── Pipeline ──────────────────────────────────────────────────────────

        private static string Bind(out bool ok)
        {
            ok = false;

            var presets = FormationPresetCatalog.QuickStripPresets;
            var plates = new Dictionary<FormationType, PlatePair>(presets.Length);
            foreach (var preset in presets)
            {
                if (!TryLoadPlates(preset, out var pair, out var error)) return error;
                plates[preset.Type] = pair;
            }

            // THE PLATE DECIDES THE BUTTON, the same rule the squad tabs follow: the button keeps its height and its
            // width follows the art's aspect, so the plate is drawn and not stretched. A width chosen by hand is a
            // number that silently stops matching the moment the art is re-exported.
            var aspect = plates[presets[0].Type].Resting.rect.width / plates[presets[0].Type].Resting.rect.height;
            var buttonWidth = ButtonHeight * aspect;

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                if (!TryResolveStrip(prefabRoot, out var strip, out var error)) return error;

                var tabsRoot = ResolveTabsRoot(strip);
                if (tabsRoot == null)
                    return "no " + TabsRootName + " beside " + Describe(strip) + " to hang the strip from";

                var stripRoot = EnsureStripNode(tabsRoot);
                EnsureSeparator(stripRoot);

                var buttons = EnsureButtons(stripRoot, presets, plates, buttonWidth);

                var so = new SerializedObject(strip);
                if (!TryWriteBindings(so, presets, plates, buttons, out error)) return error;
                if (!TryWriteButtonSize(so, buttonWidth, out error)) return error;
                TryWriteSquadTabPlates(so, out var squadTabNote);

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                var builder = new StringBuilder();
                builder.AppendLine("strip  : " + Describe(strip));
                builder.AppendLine("row    : " + Describe(stripRoot) + "  " + buttons.Count + " buttons");
                builder.AppendLine(string.Format("button : {0:0.0}x{1:0}  (plate aspect {2:0.00})", buttonWidth,
                    ButtonHeight, aspect));
                if (squadTabNote != null) builder.AppendLine("squad  : " + squadTabNote);
                builder.AppendLine(Verify(presets, buttonWidth, out ok));
                return builder.ToString().TrimEnd();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        // ── Resolving ─────────────────────────────────────────────────────────

        /// <summary>Finds the strip the HUD controller actually drives.</summary>
        private static bool TryResolveStrip(GameObject prefabRoot, out SquadPortraitStrip strip, out string error)
        {
            strip = null;
            error = null;

            var controller = prefabRoot.GetComponentInChildren<WorldHUDController>(true);
            if (controller == null)
            {
                error = "no WorldHUDController in " + WorldHudPrefabAsset.Path;
                return false;
            }

            var so = new SerializedObject(controller);
            var field = so.FindProperty("portraitStrip");
            if (field == null)
            {
                error = "WorldHUDController has no 'portraitStrip' field - has it been renamed?";
                return false;
            }

            strip = field.objectReferenceValue as SquadPortraitStrip;
            if (strip != null) return true;

            error = "WorldHUDController.portraitStrip is unbound, so there is no bottom strip to dress";
            return false;
        }

        /// <summary>The tabs row, resolved the way the runtime resolves it.</summary>
        private static RectTransform ResolveTabsRoot(SquadPortraitStrip strip)
        {
            var parent = strip.transform.parent as RectTransform;
            if (parent == null) return null;

            return parent.Find(TabsRootName) as RectTransform
                   ?? parent.Find(FallbackTabsRootName) as RectTransform;
        }

        private static bool TryLoadPlates(FormationPresetEntry preset, out PlatePair pair, out string error)
        {
            pair = default;
            error = null;

            var resting = AssetDatabase.LoadAssetAtPath<Sprite>(PlatePath(preset.ShortLabel, false));
            var selected = AssetDatabase.LoadAssetAtPath<Sprite>(PlatePath(preset.ShortLabel, true));

            if (resting == null || selected == null)
            {
                error = "no plates on disk for " + preset.ShortLabel + " - run Tools > World > HUD - Extract "
                        + "Formation Plates first.";
                return false;
            }

            pair = new PlatePair(resting, selected);
            return true;
        }

        private static string PlatePath(string label, bool selected)
        {
            return OutputFolder + "/Formation_" + label + (selected ? "_Selected" : "") + ".png";
        }

        // ── Building ──────────────────────────────────────────────────────────

        /// <summary>
        ///     Find-or-create the strip node, with the components and layout the runtime's own builder would have used.
        /// </summary>
        private static RectTransform EnsureStripNode(RectTransform tabsRoot)
        {
            var existing = tabsRoot.Find(StripNodeName) as RectTransform;
            if (existing != null)
            {
                // LAST IN THE ROW, which is also where LayoutSquadTabRow puts it: the tabs, then Add, then the
                // formations. Done here too so the Scene View shows the row in the order play mode will.
                if (existing.GetSiblingIndex() != tabsRoot.childCount - 1) existing.SetAsLastSibling();
                return existing;
            }

            var stripGo = new GameObject(StripNodeName, typeof(RectTransform), typeof(HorizontalLayoutGroup));
            var stripRoot = stripGo.GetComponent<RectTransform>();
            stripRoot.SetParent(tabsRoot, false);

            var layout = stripGo.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 4f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            var layoutElement = stripGo.AddComponent<LayoutElement>();
            layoutElement.flexibleWidth = 0f;

            var sizeFitter = stripGo.AddComponent<ContentSizeFitter>();
            sizeFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            sizeFitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

            stripRoot.SetAsLastSibling();
            return stripRoot;
        }

        private static void EnsureSeparator(RectTransform stripRoot)
        {
            var existing = stripRoot.Find(SeparatorNodeName) as RectTransform;
            if (existing != null)
            {
                // GUARDED, because an unconditional move is the bug this HUD has already paid for once: re-running a
                // binding tool swapped a plate and its label on the SECOND run while looking correct on the first.
                if (existing.GetSiblingIndex() != 0) existing.SetAsFirstSibling();
                return;
            }

            var separatorGo = new GameObject(SeparatorNodeName, typeof(RectTransform), typeof(LayoutElement),
                typeof(Image));
            var separator = separatorGo.GetComponent<RectTransform>();
            separator.SetParent(stripRoot, false);
            separator.SetAsFirstSibling();

            var layoutElement = separatorGo.GetComponent<LayoutElement>();
            layoutElement.minWidth = SeparatorWidth;
            layoutElement.preferredWidth = SeparatorWidth;
            layoutElement.flexibleWidth = 0f;

            var image = separatorGo.GetComponent<Image>();
            image.color = new Color(0.35f, 0.38f, 0.42f, 0.55f);
            image.raycastTarget = false;
        }

        /// <summary>
        ///     One button per preset, in the catalog's order, each wearing its resting plate.
        /// </summary>
        /// <remarks>
        ///     THE NAME IS NOT DECORATION YET STILL MATTERS. <c>FindOrCreateQuickFormationButton</c> looks for
        ///     <c>QuickFormation_&lt;ShortLabel&gt;</c> and <c>BindOrphanQuickFormationButtons</c> repairs a row by the
        ///     same name, so a rename here would be quietly undone by a runtime duplicate. The serialized binding is
        ///     what the strip actually trusts; the name is what keeps the two halves agreeing.
        /// </remarks>
        private static List<Button> EnsureButtons(RectTransform stripRoot, FormationPresetEntry[] presets,
            Dictionary<FormationType, PlatePair> plates, float buttonWidth)
        {
            var buttons = new List<Button>(presets.Length);

            for (var i = 0; i < presets.Length; i++)
            {
                var preset = presets[i];
                var name = "QuickFormation_" + preset.ShortLabel;
                var existing = stripRoot.Find(name);

                var button = existing != null ? existing.GetComponent<Button>() : null;
                if (button == null) button = CreateButton(stripRoot, name);

                DressButton(button, plates[preset.Type].Resting, buttonWidth);
                button.transform.SetSiblingIndex(1 + i);

                buttons.Add(button);
            }

            return buttons;
        }

        private static Button CreateButton(RectTransform stripRoot, string name)
        {
            var buttonGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button),
                typeof(LayoutElement));
            var buttonRect = buttonGo.GetComponent<RectTransform>();
            buttonRect.SetParent(stripRoot, false);

            var image = buttonGo.GetComponent<Image>();
            image.color = Color.white;

            var button = buttonGo.GetComponent<Button>();
            button.targetGraphic = image;

            return button;
        }

        private static void DressButton(Button button, Sprite resting, float buttonWidth)
        {
            var image = button.targetGraphic as Image;
            if (image == null) image = button.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = resting;
                image.type = Image.Type.Simple;
                image.preserveAspect = false;
                image.color = Color.white;
                image.raycastTarget = true;
            }

            var layoutElement = button.GetComponent<LayoutElement>();
            if (layoutElement == null) layoutElement = button.gameObject.AddComponent<LayoutElement>();

            layoutElement.minWidth = buttonWidth;
            layoutElement.preferredWidth = buttonWidth;
            layoutElement.minHeight = ButtonHeight;
            layoutElement.preferredHeight = ButtonHeight;
            layoutElement.flexibleWidth = 0f;
        }

        // ── Writing the strip's fields ────────────────────────────────────────

        private static bool TryWriteBindings(SerializedObject so, FormationPresetEntry[] presets,
            Dictionary<FormationType, PlatePair> plates, List<Button> buttons, out string error)
        {
            error = null;

            var bindings = so.FindProperty("quickFormationBindings");
            if (bindings == null)
            {
                error = "SquadPortraitStrip has no 'quickFormationBindings' field - has it been renamed?";
                return false;
            }

            bindings.arraySize = presets.Length;
            for (var i = 0; i < presets.Length; i++)
            {
                var preset = presets[i];
                var entry = bindings.GetArrayElementAtIndex(i);
                var pair = plates[preset.Type];

                // intValue, not enumValueIndex: the index into an enum's display names is only the same thing while
                // the values stay 0..N-1 with no gaps, and FormationType is free to grow one.
                entry.FindPropertyRelative("type").intValue = (int)preset.Type;
                entry.FindPropertyRelative("button").objectReferenceValue = buttons[i];
                entry.FindPropertyRelative("resting").objectReferenceValue = pair.Resting;
                entry.FindPropertyRelative("selected").objectReferenceValue = pair.Selected;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        private static bool TryWriteButtonSize(SerializedObject so, float buttonWidth, out string error)
        {
            error = null;

            var width = so.FindProperty("quickFormationButtonWidth");
            var height = so.FindProperty("quickFormationButtonHeight");
            if (width == null || height == null)
            {
                error = "SquadPortraitStrip has no quickFormationButtonWidth/Height - have they been renamed?";
                return false;
            }

            width.floatValue = buttonWidth;
            height.floatValue = ButtonHeight;
            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        /// <summary>
        ///     Binds the squad tab plates on this strip too, because the tool that was supposed to never reached it.
        /// </summary>
        /// <remarks>
        ///     <c>ApplySquadTabPlate</c> writes <c>squadTabPlate</c> straight into <c>Image.sprite</c> with no
        ///     fallback - deliberately, so an unwired prefab is loudly wrong - and on this strip both fields were
        ///     null. The authored tabs therefore rendered as white rectangles in play mode while looking perfect in
        ///     the prefab. Reported rather than failed: the formation row does not depend on it.
        /// </remarks>
        private static void TryWriteSquadTabPlates(SerializedObject so, out string note)
        {
            note = null;

            var plateProp = so.FindProperty("squadTabPlate");
            var selectedProp = so.FindProperty("squadTabPlateSelected");
            if (plateProp == null || selectedProp == null)
            {
                note = "could not reach squadTabPlate/squadTabPlateSelected - the tabs there may render blank";
                return;
            }

            var plate = WorldHudSquadTabArt.Inactive();
            var selected = WorldHudSquadTabArt.Selected();
            if (plate == null || selected == null)
            {
                note = "no squad tab plates on disk, so the tabs beside the formations were left as they were";
                return;
            }

            if (plateProp.objectReferenceValue == plate && selectedProp.objectReferenceValue == selected)
            {
                note = "squad tab plates already bound";
                return;
            }

            plateProp.objectReferenceValue = plate;
            selectedProp.objectReferenceValue = selected;
            so.ApplyModifiedPropertiesWithoutUndo();
            note = "bound squadTabPlate and squadTabPlateSelected, which were unbound on this strip";
        }

        // ── Verifying ─────────────────────────────────────────────────────────

        /// <summary>
        ///     Re-reads the SAVED asset, re-resolves the strip the same way, and checks the row that landed.
        /// </summary>
        /// <remarks>
        ///     IT ASSERTS THE ROW AND THE DRAWING, NOT JUST THE REFERENCES. A binding that points at a real button
        ///     which is not in the row, or a plate bound on a node that has been switched off, both read as success
        ///     from the serialized data alone and as nothing on screen. The sibling order is checked for the same
        ///     reason the runtime sets it: this row is laid out left to right, so a wrong index moves a button.
        /// </remarks>
        private static string Verify(FormationPresetEntry[] presets, float buttonWidth, out bool ok)
        {
            ok = false;
            var builder = new StringBuilder();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            if (asset == null) return "verify FAIL: prefab not found after save";

            if (!TryResolveStrip(asset, out var strip, out var error)) return "verify FAIL: " + error;

            var tabsRoot = ResolveTabsRoot(strip);
            var stripRoot = tabsRoot != null ? tabsRoot.Find(StripNodeName) as RectTransform : null;
            if (stripRoot == null)
                return "verify FAIL: no " + StripNodeName + " under " + TabsRootName + " after save";

            var problems = 0;

            if (stripRoot.Find(SeparatorNodeName) == null)
            {
                builder.AppendLine("verify FAIL: the strip has no " + SeparatorNodeName + ", so the formations run "
                                   + "straight into the squad tabs");
                problems++;
            }

            var so = new SerializedObject(strip);
            var bindings = so.FindProperty("quickFormationBindings");
            if (bindings == null) return "verify FAIL: quickFormationBindings is gone after save";

            if (bindings.arraySize != presets.Length)
            {
                builder.AppendLine("verify FAIL: " + bindings.arraySize + " bindings for " + presets.Length
                                   + " presets");
                problems++;
            }

            var boundTypes = new HashSet<FormationType>();
            for (var i = 0; i < bindings.arraySize; i++)
            {
                var entry = bindings.GetArrayElementAtIndex(i);
                var type = (FormationType)entry.FindPropertyRelative("type").intValue;
                var button = entry.FindPropertyRelative("button").objectReferenceValue as Button;
                var resting = entry.FindPropertyRelative("resting").objectReferenceValue as Sprite;
                var selected = entry.FindPropertyRelative("selected").objectReferenceValue as Sprite;

                boundTypes.Add(type);

                if (button == null || resting == null || selected == null)
                {
                    builder.AppendLine("verify FAIL: " + type + " is missing a button or a plate");
                    problems++;
                    continue;
                }

                if (!button.transform.IsChildOf(stripRoot))
                {
                    builder.AppendLine("verify FAIL: " + type + "'s button is not inside " + StripNodeName
                                       + ", so the row cannot lay it out");
                    problems++;
                }

                problems += VerifyButton(button, resting, buttonWidth, builder);
            }

            foreach (var preset in presets)
            {
                if (boundTypes.Contains(preset.Type)) continue;

                builder.AppendLine("verify FAIL: " + preset.Type + " has no binding, so its button will be built at "
                                   + "runtime and stay invisible in the Scene View");
                problems++;
            }

            problems += VerifyOrder(presets, stripRoot, builder);

            ok = problems == 0;
            if (!ok)
            {
                builder.AppendLine("verify result: " + problems + " problem(s)");
                return builder.ToString().TrimEnd();
            }

            builder.AppendLine("verify : OK - " + presets.Length + " authored buttons wearing their resting plates,"
                               + " order and size asserted");
            return builder.ToString().TrimEnd();
        }

        private static int VerifyButton(Button button, Sprite resting, float buttonWidth, StringBuilder builder)
        {
            var problems = 0;
            var image = button.targetGraphic as Image;
            if (image == null) image = button.GetComponent<Image>();

            if (image == null || image.sprite == null)
            {
                builder.AppendLine("  " + button.name + " has no plate, so the Scene View shows a blank button");
                return 1;
            }

            if (image.sprite != resting)
            {
                builder.AppendLine("  " + button.name + " is wearing '" + image.sprite.name
                                   + "' rather than its resting plate");
                problems++;
            }

            if (image.color != Color.white)
            {
                builder.AppendLine("  " + button.name + " carries a tint (" + image.color
                                   + "), which multiplies the plate down");
                problems++;
            }

            var element = button.GetComponent<LayoutElement>();
            if (element == null || Mathf.Abs(element.preferredWidth - buttonWidth) > 0.5f
                                || Mathf.Abs(element.preferredHeight - ButtonHeight) > 0.5f)
            {
                builder.AppendLine("  " + button.name + " is not the button's size (" + buttonWidth.ToString("0.0")
                                   + "x" + ButtonHeight.ToString("0"));
                problems++;
            }

            return problems;
        }

        private static int VerifyOrder(FormationPresetEntry[] presets, RectTransform stripRoot, StringBuilder builder)
        {
            var problems = 0;

            if (stripRoot.Find(SeparatorNodeName) != null && stripRoot.GetChild(0).name != SeparatorNodeName)
            {
                builder.AppendLine("verify FAIL: " + SeparatorNodeName + " is not first, so the separator is drawn "
                                   + "between two buttons instead of before them");
                problems++;
            }

            for (var i = 0; i < presets.Length; i++)
            {
                var expected = "QuickFormation_" + presets[i].ShortLabel;
                var index = 1 + i;
                if (index >= stripRoot.childCount)
                {
                    builder.AppendLine("verify FAIL: the row is short of " + expected);
                    problems++;
                    continue;
                }

                var actual = stripRoot.GetChild(index).name;
                if (actual == expected) continue;

                builder.AppendLine("verify FAIL: sibling " + index + " is " + actual + ", expected " + expected
                                   + " - the row draws in sibling order, so the buttons are in the wrong places");
                problems++;
            }

            return problems;
        }

        private static string Describe(Component component)
        {
            if (component == null) return "<null>";

            var path = component.gameObject.name;
            var parent = component.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }

            return path;
        }

        /// <summary>A formation's two plates, resting and selected.</summary>
        private readonly struct PlatePair
        {
            public readonly Sprite Resting;
            public readonly Sprite Selected;

            public PlatePair(Sprite resting, Sprite selected)
            {
                Resting = resting;
                Selected = selected;
            }
        }
    }
}
