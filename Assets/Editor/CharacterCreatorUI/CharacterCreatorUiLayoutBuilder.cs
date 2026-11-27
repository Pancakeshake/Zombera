using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Zombera.UI.Menus.CharacterCreation;

// Short alias: every figure in the builder passes through the metrics, and spelling the full type name at each of
// several hundred call sites buries the geometry in noise.
using M = Zombera.Editor.CharacterCreatorUI.CharacterCreatorUiMetrics;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Restyles and repositions the character-creator panel into the reference art's three-column composition.
    /// </summary>
    /// <remarks>
    ///     RESTYLE IN PLACE. DO NOT RESTRUCTURE. This is the single most important thing to know before editing this
    ///     file. <c>CharacterCreatorCustomizationController</c> is <c>[ExecuteAlways]</c> and rebuilds its UI from
    ///     <c>OnEnable</c>/<c>OnValidate</c>, and every control it owns is found by EXACT NAME under an EXACT
    ///     PARENT - there is no serialized list and no index arithmetic to fall back on. Rebuilding or renaming the
    ///     tree looks like it works, because the controller silently creates a replacement, and the result is two
    ///     of everything: two tab strips, two gender rows, two sets of rows.
    ///     <para>
    ///         So this builder moves nothing the controller looks up by name. It only sets geometry, colours,
    ///         sprites and fonts on objects that are already there, and adds purely decorative children that the
    ///         controller has no opinion about.
    ///     </para>
    ///     <para>
    ///         IDEMPOTENT, AND SAFE TO RE-RUN. Every step rewrites its own values from
    ///         <see cref="CharacterCreatorUiMetrics" /> and adds children with find-or-create semantics.
    ///     </para>
    /// </remarks>
    public static partial class CharacterCreatorUiLayoutBuilder
    {
        private const string PanelPath = "Assets/02_Shared/Prefabs/Systems/UI/Menus/CharacterCreatorPanel.prefab";

        private const string HostPrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/Menus/MainMenu.prefab";

        /// <summary>The raw image the avatar is drawn into, whose scene placement the revert must not discard.</summary>
        private const string PreviewDisplayName = "UmaPreviewRawImage";

        /// <summary>
        ///     Which name plate the text field is drawn with.
        /// </summary>
        /// <remarks>
        ///     The plainest of the four - a black plate with a thin gold border - because a field is a surface to type
        ///     on rather than a call to action. The other three are the rusted, the bright-edged and the desaturated
        ///     one; swapping this single name is the whole change.
        /// </remarks>
        private const string NamePlateSprite = "NamePlate_2";

        /// <summary>
        ///     Which box plate sits behind the Body tab's slider rows.
        /// </summary>
        /// <remarks>
        ///     The plainest of the three - a bordered, grunge-textured panel with no divider lines and no hazard
        ///     stripe. Box_Background_1 has ruled lines across it and Box_Background_2 is the striped one; swapping
        ///     this single name is the whole change.
        /// </remarks>
        private const string SlidersBoxSprite = "Box_Background_0";

        /// <summary>The full-canvas framed plate used behind the slider rows.</summary>
        private const string ScrollAreaPath = "Assets/02_Shared/Art/UI/ScrollArea.png";

        /// <summary>
        ///     The frame's 9-slice border, in Unity's (left, bottom, right, top) order.
        /// </summary>
        /// <remarks>
        ///     Measured off the plate rather than guessed: the corner plates and the edge tabs reach about 100px in
        ///     from the sides and a little further from the top and bottom, so this holds all of them at their drawn
        ///     size and leaves the flat middle to take the compression.
        /// </remarks>
        private static readonly Vector4 ScrollAreaBorder = new Vector4(100f, 110f, 100f, 110f);

        /// <summary>
        ///     How far the content is kept clear of the frame's goldwork, in canvas units.
        /// </summary>
        /// <remarks>
        ///     SIDES AND ENDS DIFFER, BECAUSE THE FRAME DOES. The 9-slice draws the border at its own pixel size, so the
        ///     gold trim lands where the art puts it rather than scaled with the panel - measured, a band about 50-70
        ///     units in down the sides, while the corner plates reach further in from the top and bottom. One figure for
        ///     all four edges has to be the larger of the two, which is why the content was inset about 50 units more
        ///     than the sides need.
        ///     <para>
        ///         TIGHTENED ONCE THE ROWS LOST THEIR CAPTIONS. The old figures were chosen when every row carried a
        ///         line of text and a readout, which is what needed the margin; with the icon and the track as the whole
        ///         row, the same inset left a visible dead band between the gold and the content on all four sides.
        ///         These sit just inside the trim - a couple of units of daylight, not a margin.
        ///     </para>
        /// </remarks>
        private static readonly Vector2 FrameClearance = new Vector2(44f, 60f);

        private const string CatalogPath = "Assets/02_Shared/ScriptableObjects/CharacterAppearanceCatalog.asset";

        private const string PanelObjectName = "CharacterCreatorPanel";

        /// <summary>
        ///     The four tabs, in the order the panel shows them. These strings are a CONTRACT with the runtime:
        ///     <c>SetActiveTab</c> compares against them with <c>StringComparison.Ordinal</c>, and the tab button and
        ///     tab root names are derived from them (<c>BodyTabButton</c>/<c>BodyTabRoot</c>).
        /// </summary>
        private static readonly string[] Categories = { "Body", "Hair", "Skin", "Presets" };

        /// <summary>Glyph file suffix per tab. These match the ATLAS names, not the button names.</summary>
        /// <remarks>
        ///     The fourth tab's button is <c>PresetsTabButton</c> but its atlas tile is <c>Tab_Preset</c> - singular.
        ///     Deriving the sprite name from the button name therefore missed it and silently fell back to a plain
        ///     plate, which is why one of the four tabs looked different from the other three.
        /// </remarks>
        private static readonly string[] TabIcons = { "Tab_Body", "Tab_Hair", "Tab_Skin", "Tab_Preset" };

        [MenuItem("Tools/Character Creator/Apply Reference Layout")]
        public static void Apply()
        {
            // The scale is read from the live canvas BEFORE anything is measured, because every figure in
            // CharacterCreatorUiMetrics is in art pixels and converts through it. The prefab's own rect cannot be
            // used: in prefab isolation the root takes whatever size the prefab stage happens to be, which is how
            // an earlier pass silently built the whole composition at 0.58x.
            CharacterCreatorUiMetrics.SetCanvas(ResolveDesignSize());

            var root = PrefabUtility.LoadPrefabContents(PanelPath);
            try
            {
                var t = root.transform;
                ApplyRoot(t);
                ApplyTopBar(t);
                ApplyRail(t);
                ApplyControlPanel(t);
                ApplyActionBar(t);
                ApplyPreview(t);
                ApplyPreviewSurface(t);
                ApplyCatalog(t);
                    ApplyWear(t);
                ApplyRowIconAsset(t);
                ApplyToneIcons(t);
                ApplyHairOptionIcons(t);
                ApplyGenderIcons(t);
                ApplyTabIcons(t);
                ApplyCardIcons(t);
                ApplyScrollbarIcons(t);
                ApplySliderIcons(t);
                ApplyContentFrame(t);

                PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
                Debug.Log("[CharacterCreatorUiLayoutBuilder] Reference layout applied. Design space "
                          + CharacterCreatorUiMetrics.CanvasSize + ", scale "
                          + CharacterCreatorUiMetrics.Scale.ToString("0.####"));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            PropagateToHostPrefabs();
            AssetDatabase.Refresh();
        }

        /// <summary>
        ///     The size of the design space the panel will actually be laid out in.
        /// </summary>
        /// <remarks>
        ///     Taken from the main-menu canvas in the OPEN SCENE. The panel is nested inside that canvas, so the
        ///     canvas's rect is the space its children are measured in. In prefab isolation no such canvas exists and
        ///     the prefab root simply takes the prefab stage's viewport size, which is unrelated to the game's - so
        ///     this falls back to the reference aspect rather than trusting a number that would silently rescale
        ///     every element.
        /// </remarks>
        private static Vector2 ResolveDesignSize()
        {
            var canvasGo = GameObject.Find("MainMenuCanvas");
            if (canvasGo != null)
            {
                var rect = ((RectTransform)canvasGo.transform).rect;
                if (rect.width > 1f && rect.height > 1f) return rect.size;
            }

            Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] MainMenuCanvas not found in the open scene; "
                             + "falling back to the reference aspect. Open MainMenu.unity and re-run for exact geometry.");
            return CharacterCreatorUiMetrics.ArtSize;
        }

        // ------------------------------------------------------------------ root

        /// <summary>The panel is the full-bleed composition, not an inset frame.</summary>
        private static void ApplyRoot(Transform root)
        {
            var rt = (RectTransform)root;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;

            // The art has no plate: the scene render is the backdrop. The root's Image is made transparent rather
            // than removed - it is the panel's full-screen raycast catcher, and removing it would let clicks fall
            // through to the main menu behind.
            var img = root.GetComponent<Image>();
            if (img != null) img.color = new Color(0f, 0f, 0f, 0f);

            var bg = root.Find("Background");
            if (bg != null)
            {
                CcUiFactory.Stretch((RectTransform)bg, 0f, 0f, 0f, 0f);
                ApplyBackdrop((RectTransform)bg);
            }

            // Content and the bars are made to span the full panel, so that every child placed against them is
            // positioned in the DESIGN SPACE rather than in some smaller inset rect. They shipped with insets of
            // their own - Content was offset by -18 and sized -220 vertically - which quietly shifted the control
            // panel up and shrank it, because an absolutely placed child's geometry is measured from its parent.
            StretchChild(root, "Content");
            StretchChild(root, "TopBar");
            StretchChild(root, "BottomBar");
        }

        /// <summary>
        ///     Multiplied into the backdrop plate so it settles behind the controls instead of competing with them.
        /// </summary>
        /// <remarks>
        ///     An Image multiplies its sprite by this colour, so anything below white darkens the plate AND lowers its
        ///     contrast in absolute terms - the highlights come down towards the shadows, which is the "less contrast,
        ///     darker" the panel wanted. White is the untouched art. This is the single knob for how far back the
        ///     backdrop sits; lower is darker.
        /// </remarks>
        private static readonly Color BackdropTint = new(0.75f, 0.75f, 0.75f, 1f);

        /// <summary>
        ///     Wears the character creator's backdrop plate, and keeps it behind everything else on the panel.
        /// </summary>
        /// <remarks>
        ///     WHY THIS NODE AND NOT <c>UMACharacterPanel</c>. The backdrop is the full-screen plate the whole creator
        ///     is composed over - the card rail, the control plate and the BACK / CONFIRM pair all sit on it - so it has
        ///     to be the first child of the PANEL. <c>UMACharacterPanel</c> is a full-screen surface too, but it lives
        ///     under <c>Content/PreviewRegion</c>, which renders after <c>TopBar</c> and <c>BottomBar</c>: a sprite
        ///     there would be drawn over the name field, RANDOM, the gender row and both action buttons. That is
        ///     precisely the "some are behind it" symptom, and it is a sibling-order problem rather than a colour one.
        ///     <para>
        ///         SIBLING ORDER IS RE-ASSERTED EVERY RUN. Unity draws a canvas strictly in hierarchy order, a
        ///         full-screen Image does not blend with what is under it, and any node the controller or a rebuild
        ///         adds ahead of this one puts that node behind an opaque plate. Setting it to first is the one line
        ///         that makes "everything else is in front" true by construction rather than by luck.
        ///     </para>
        ///     <para>
        ///         The panel root's own Image stays transparent on purpose: it is the full-screen raycast catcher, and
        ///         two opaque full-screen images would cost a second overdraw for nothing.
        ///     </para>
        /// </remarks>
        private static void ApplyBackdrop(RectTransform background)
        {
            background.SetAsFirstSibling();
            background.localScale = Vector3.one;

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(CharacterCreatorBackground.TexturePath);
            if (sprite == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No sprite at " + CharacterCreatorBackground.TexturePath
                                 + " - run Tools > Character Creator > Configure Background Import.");
                return;
            }

            var image = background.GetComponent<Image>();
            if (image == null) image = background.gameObject.AddComponent<Image>();

            image.sprite = sprite;
            image.color = BackdropTint;

            // Simple and stretched: the plate is already the composition's aspect, and it is meant to fill the panel
            // edge to edge. Sliced would need a border the sprite does not have, and preserveAspect would letterbox it
            // on any canvas that is not exactly 1672x941.
            image.type = Image.Type.Simple;
            image.preserveAspect = false;

            // Not a click target: the panel root already catches those, and a raycast target here would only swallow
            // them before they reach it.
            image.raycastTarget = false;

            // Opted out of the panel root's VerticalLayoutGroup, which would otherwise stack the backdrop in flow
            // order beside the bars instead of leaving it stretched over them.
            var element = background.GetComponent<LayoutElement>() ?? background.gameObject.AddComponent<LayoutElement>();
            element.ignoreLayout = true;
        }

        private static void StretchChild(Transform root, string name)
        {
            var t = root.Find(name);
            if (t != null) CcUiFactory.Stretch((RectTransform)t, 0f, 0f, 0f, 0f);
        }

        // ------------------------------------------------------------------ top bar

        /// <summary>
        ///     Name field left, RANDOM right, and the gender segmented control tucked under the name field.
        /// </summary>
        /// <remarks>
        ///     THE GENDER ROW STAYS UNDER <c>TopBar</c> AND IS MERELY MOVED DOWN. The art puts it in the left
        ///     column, which is where it is placed - but <c>FindTopBarGenderRow()</c> looks for a direct child of
        ///     <c>TopBar</c> named <c>GenderMetaRow</c> and, finding none, CREATES a replacement RaceRow. Reparenting
        ///     it into the rail would therefore produce a second gender control rather than moving the first. Its two
        ///     buttons are positioned a long way from the bar's own origin, which is legitimate: the bar is a plain
        ///     RectTransform, not a layout group.
        /// </remarks>
        private static void ApplyTopBar(Transform root)
        {
            var top = root.Find("TopBar");
            if (top == null) return;

            CcUiFactory.Stretch((RectTransform)top, 0f, 0f, 0f, 0f);
            var barImg = top.GetComponent<Image>();
            if (barImg != null)
            {
                barImg.color = new Color(0f, 0f, 0f, 0f);

                // Hit-testable for the same reason BottomBar is not, and it is the same bug from the other side: this
                // bar spans the panel and holds the name field, the dice and the gender toggle, so leaving it able to
                // receive raycasts means the field's own background and the buttons compete with a blank sheet laid
                // over them. See the note in ApplyActionBar.
                barImg.raycastTarget = false;
            }

            ApplyNameField(top);
            ApplyNameDiceButton(top);
            ApplyRandomButton(top);
            ApplyGenderRow(top);
        }

        /// <summary>
        ///     The dice button that sits immediately right of the name field.
        /// </summary>
        /// <remarks>
        ///     THE ART PUTS IT THERE, and it is the control the name field has been missing: the only way to roll a
        ///     name was the RANDOM button on the far side of the page, in a different corner from the field it changes.
        ///     The reference draws the pair as one control - a field with its dice on its right edge - so this follows
        ///     the field rather than being placed at a position of its own.
        ///     <para>
        ///         IT IS BUILT HERE, NOT IN THE PREFAB. The panel's action buttons are authored objects this pass
        ///         re-styles, but there is no dice object to restyle - so the node is created, which
        ///         <c>CcUiFactory.Node</c> does idempotently, and every later run finds the one it made.
        ///     </para>
        /// </remarks>
        private static void ApplyNameDiceButton(Transform top)
        {
            var rect = CcUiFactory.Node(top, "NameDiceButton");

            // A Button HAS TO BE ADDED BEFORE THE CHROME, because the chrome is what points the button's
            // targetGraphic at the image it draws with.
            if (rect.GetComponent<Button>() == null) rect.gameObject.AddComponent<Button>();

            var side = M.Px(M.NameHeight);
            var left = M.Px(M.Gutter + M.NameWidth + M.NameRandomGap);

            CcUiFactory.PlaceTopLeft(rect, new Vector2(left, M.Px(M.NameTop)), new Vector2(side, side));
            EnsureIgnoredLayout(rect);

            ApplyAtlasButtonChrome(rect, "Dice_Default", false);
            BindNameDiceReference(top, rect.GetComponent<Button>());
        }

        /// <summary>
        ///     Points the controller's <c>nameDiceButton</c> at the dice.
        /// </summary>
        /// <remarks>
        ///     BOUND HERE RATHER THAN LEFT TO THE RUNTIME, WHICH IS HOW THE OTHER BUTTONS DO IT AND WHY THIS ONE WAS
        ///     DEAD. The controller resolves its button references once behind an <c>IsInitialized</c> guard, and the
        ///     scene's references were resolved long before this button existed - so the field stayed null and the dice
        ///     did nothing when clicked. The builder already writes the controller's sprites through a
        ///     SerializedObject; a reference is the same kind of value.
        ///     <para>
        ///         The runtime resolver also matches this object by name, so a fresh scene resolves it either way -
        ///         this is what makes the editor agree with the game rather than what makes the game work.
        ///     </para>
        /// </remarks>
        private static void BindNameDiceReference(Transform top, Button dice)
        {
            if (dice == null) return;

            var refs = top.GetComponentInParent<CharacterCreatorRefs>(true);
            if (refs == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No CharacterCreatorRefs above the top bar, so the"
                                 + " dice is drawn but not wired.");
                return;
            }

            var so = new SerializedObject(refs);
            var prop = so.FindProperty("nameDiceButton");
            if (prop == null) return;

            prop.objectReferenceValue = dice;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ApplyNameField(Transform top)
        {
            var field = top.Find("NameInput");
            if (field == null) return;

            CcUiFactory.PlaceTopLeft((RectTransform)field,
                new Vector2(M.Gutter, M.Px(M.NameTop)),
                new Vector2(M.Px(M.NameWidth), M.Px(M.NameHeight)));
            EnsureIgnoredLayout((RectTransform)field);

            var inner = field.Find("CharacterNameInput");
            if (inner == null) return;

            CcUiFactory.Stretch((RectTransform)inner, 0f, 0f, 0f, 0f);

            // A NAME PLATE, NOT A COMPOSITED FIELD. The art draws this control - a dark plate with a thin gold
            // border, in the same family as the row plates and the box backgrounds - so it is used as drawn, like
            // every other piece of chrome in this panel.
            //
            // SLICED, BECAUSE THE FIELD IS WIDER THAN THE TILE. The plate is 474 wide and the field is about 800, so
            // a simple stretch would scale the corners and the bevel with it. The 9-slice border the name table
            // publishes for this tile is what holds the frame at its drawn size and stretches only the middle.
            var plate = CharacterCreatorAtlas.Sprite(NamePlateSprite);
            var img = plate != null
                ? CcUiFactory.Image((RectTransform)inner, plate, Color.white, Image.Type.Sliced)
                : CcUiFactory.Image((RectTransform)inner, CcUiFactory.Sprite("UI_Field"),
                    Zombera.UI.Menus.CharacterCreation.CharacterCreatorStyle.NameFieldTint);

            var input = inner.GetComponent<TMPro.TMP_InputField>();
            if (input != null) input.targetGraphic = img;

            // The plate carries its own border, so the composited outline is only there for the fallback.
            if (plate != null)
            {
                CcUiFactory.Remove(inner, "Border");
            }
            else
            {
                var border = CcUiFactory.Node(inner, "Border");
                CcUiFactory.Stretch(border, 0f, 0f, 0f, 0f);
                CcUiFactory.Image(border, CcUiFactory.Sprite("UI_FieldOutline"),
                    new Color(1f, 1f, 1f, 0.22f));
            }

            StyleFieldText(inner, "Text Area/Placeholder", "Enter name...",
                new Color(0.706f, 0.706f, 0.706f, 1f), true);
            StyleFieldText(inner, "Text Area/Text", string.Empty, M.LabelColor, false);
        }

        private static void StyleFieldText(Transform inner, string path, string text, Color color, bool italic)
        {
            var t = inner.Find(path);
            if (t == null) return;

            var rt = (RectTransform)t;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(M.Px(19f), M.Px(9f));
            rt.offsetMax = new Vector2(M.Px(-19f), M.Px(-9f));

            var tmp = CcUiFactory.Text(rt, text, "Regular", M.Px(M.NameFontSize), color,
                TMPro.TextAlignmentOptions.Left);
            if (italic) tmp.fontStyle = TMPro.FontStyles.Italic;
            if (string.IsNullOrEmpty(text)) tmp.fontStyle = TMPro.FontStyles.Normal;
        }

        private static void ApplyRandomButton(Transform top)
        {
            var button = top.Find("RandomNameButton");
            if (button == null) return;

            var size = M.Px(M.RandomSize);
            CcUiFactory.PlaceTopRight((RectTransform)button,
                new Vector2(M.CanvasSize.x - M.PanelRight, M.Px(M.RandomTop)), size);
            EnsureIgnoredLayout((RectTransform)button);

            // THE ATLAS TILE IS THIS WHOLE BUTTON, die included. The earlier pass composited its own: a tinted
            // UI_Field plate, an outline, and a separate `Icon` child holding the die - and that child was built from
            // CcUiFactory.Icon("Icon_Dice"), a name the extracted set does not contain, so it resolved to null. An
            // Image with no sprite draws as a plain quad, which is the pale square that sat at the button's right
            // end. Both the plate and the child are gone now; the art carries them.
            ApplyAtlasButtonChrome(button, "Btn_Random_Default", false, artHoverReads: false);
            CcUiFactory.Remove(button, "Icon");

            // The pre-existing label is reused rather than replaced, because the runtime rewrites its text.
            var label = button.Find("Random");
            if (label == null) label = button.Find("Label");
            if (label == null) label = CcUiFactory.Node(button, "Label");
            CcUiFactory.Stretch((RectTransform)label, 0f, 0f, 0f, 0f);

            var tmp = CcUiFactory.Text((RectTransform)label,
                HasAtlasArt("Btn_Random_Default") ? string.Empty : "RANDOM", "Bold", M.Px(M.ButtonFontSize),
                M.GoldBright, TMPro.TextAlignmentOptions.Center);
            tmp.characterSpacing = 6f;
        }

        /// <summary>
        ///     The two gender buttons, sized and placed as the art's segmented control.
        /// </summary>
        /// <remarks>
        ///     THE LABELS STAY <c>TMP_Text</c> NAMED <c>GenderGlyph</c>. The controller colours that exact object by
        ///     name, so replacing it with an Image sprite would leave the selected/unselected tinting with nothing to
        ///     tint. They are given the art's measured boxes instead, and the male/female symbols are already written
        ///     into them as text by <c>ConfigureGenderButton</c>.
        /// </remarks>
        private static void ApplyGenderRow(Transform top)
        {
            var row = top.Find("GenderMetaRow");
            if (row == null) return;

            var size = M.Px(M.GenderSize);
            CcUiFactory.PlaceTopLeft((RectTransform)row, new Vector2(M.Gutter, M.Px(M.GenderTop)), size);
            EnsureIgnoredLayout((RectTransform)row);

            var layout = row.GetComponent<HorizontalLayoutGroup>();
            if (layout != null)
            {
                // The two buttons are placed individually; a layout group would re-space them to its own spacing.
                layout.enabled = false;
            }

            // SQUARE SEGMENTS, AND THE ATLAS TILES THEMSELVES. The gender toggle is drawn in the art as two square
            // tiles around 89x87, so they are placed at the row's own height and left as authored. The earlier pass
            // filled the 180x57 row with a tinted field and a text glyph, which is what read as two loose coloured
            // rectangles with a speck in each: a 57-tall segment stretched the square art, and the tint was unrelated
            // to the art it stood in for.
            // THE DEFAULT SELECTION IS BAKED IN, so the scene view matches what the game draws. The pair is a toggle,
            // and the runtime shows which side is chosen by swapping to the _Selected tile - which means that in the
            // editor, with no runtime pass running, both buttons sat on their idle tiles and the control read as two
            // dark squares with no state at all. A new profile defaults to male, which is the state baked here; the
            // runtime re-picks the tiles from the loaded profile on the next enable.
            // THE GAP COMES FROM THE CONTROLLER, because it is the runtime's figure too. The two used to be written
            // out separately - three art pixels here, eight design units there - and since only this one is ever laid
            // out, the other was a number nobody could see. See GenderSegmentGap.
            var gap = CharacterCreatorCustomizationController.GenderSegmentGap;
            var side = size.y;
            PlaceSegment(row, "RacePrevButton", 0f, side, size.y, "Gender_Male_Selected");
            PlaceSegment(row, "RaceNextButton", side + gap, side, size.y, "Gender_Female_Default");
        }

        private static void PlaceSegment(Transform row, string name, float x, float side, float rowHeight,
            string spriteName)
        {
            var segment = row.Find(name);
            if (segment == null) return;

            var y = (rowHeight - side) * 0.5f;
            CcUiFactory.PlaceCentred((RectTransform)segment, new Vector2(x + side * 0.5f, y + side * 0.5f),
                new Vector2(side, side));

            // CcUiFactory.Icon, NOT Sprite: Sprite() searches the Settings folder only, so the gender tiles came
            // back null and the buttons fell through to a flat fill with a text symbol on top.
            var img = CcUiFactory.Image((RectTransform)segment, CcUiFactory.Icon(spriteName), Color.white);
            var btn = segment.GetComponent<Button>();
            if (btn != null) btn.targetGraphic = img;

            // A SEGMENT IS A CONTROL, SO ITS ART HAS TO BE HIT-TESTABLE. CcUiFactory.Image clears raycastTarget on
            // everything it draws - right for decoration, wrong here and at the other two places a targetGraphic is
            // assigned. Measured before this line: the gender toggle, all four cards, CONFIRM, BACK and RANDOM were
            // all raycastTarget false, so the EventSystem found nothing over any of them and no click ever landed.
            img.raycastTarget = true;

            // The tile carries its own glyph, so the text glyph the earlier pass drew is cleared rather than left
            // sitting on top of the art.
            var glyph = segment.Find("GenderGlyph");
            if (glyph == null) return;

            CcUiFactory.Stretch((RectTransform)glyph, 0f, 0f, 0f, 0f);
            var tmp = CcUiFactory.Text((RectTransform)glyph, string.Empty, "Regular",
                M.Px(M.GenderGlyphFontSize), M.LabelColor, TMPro.TextAlignmentOptions.Center);
            tmp.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        }

        // ------------------------------------------------------------------ left rail

        /// <summary>
        ///     The four category cards.
        /// </summary>
        /// <remarks>
        ///     PURELY DECORATIVE, AND THEREFORE ACTUALLY SAFE TO ADD. Nothing in the controller looks for an object
        ///     named <c>CategoryRail</c> or <c>Card_*</c>, so this is the one part of the composition that can be
        ///     new structure rather than restyling. The cards are not wired to the tabs yet - that is a controller
        ///     change, deliberately left out of a layout pass.
        /// </remarks>
        private static void ApplyRail(Transform root)
        {
            var rail = CcUiFactory.Node(root, "CategoryRail");

            // Sized to the cards rather than to a borrowed art column, so the rail is exactly as wide as its
            // content and cannot leave a gap beside the plate.
            var cardWidth = M.CardWidth;
            var cardHeight = M.Px(M.CardSize.y);
            var pitch = M.Px(M.CardPitch);
            var top = M.Px(M.CardTop);

            CcUiFactory.PlaceTopLeft(rail, new Vector2(M.Gutter, top),
                new Vector2(cardWidth, pitch * 3f + cardHeight));

            for (var i = 0; i < Categories.Length; i++)
                BuildCategoryCard(rail, Categories[i], TabIcons[i], i, cardWidth, cardHeight, pitch);
        }

        private static void BuildCategoryCard(RectTransform rail, string title, string icon, int index,
                                              float cardWidth, float cardHeight, float pitch)
        {
            var rect = new Rect(0f, index * pitch, cardWidth, cardHeight);

            var card = CcUiFactory.Box(rail, "Card_" + title, rect);

            // THE ATLAS CARD IS THE WHOLE CARD - artwork, gold border, and the BODY/HAIR/SKIN/PRESET caption are
            // all baked into the tile. So the plate, the border, the accent strip and the separate title label are
            // all dropped when the art is present; compositing them on top would draw a second border and duplicate
            // the caption. Falls back to the previous composed version if the cards have not been extracted.
            //
            // FROM THE ICONS FOLDER, NOT THE FIRST ATLAS. These four come off the second sheet, where each category
            // is drawn twice - dark for unselected and gold for selected - so the file name is Card_<Category> for
            // the idle tile and Card_<Category>_Selected for the gold one. The first atlas no longer names them.
            var atlas = CcUiFactory.Icon("Card_" + title);
            if (atlas != null)
            {
                var art = CcUiFactory.Image(card, atlas, Color.white, Image.Type.Simple);
                art.preserveAspect = false;

                // CARDS ARE THE CATEGORY CONTROL - the rail replaced the tab strip - so their art is a hit target like
                // any other button's. See the note in PlaceSegment.
                art.raycastTarget = true;

                CcUiFactory.Remove(card, "Border");
                CcUiFactory.Remove(card, "AccentStrip");
                CcUiFactory.Remove(card, "Thumbnail");
                CcUiFactory.Remove(card, "Title");
                return;
            }

            CcUiFactory.Image(card, CcUiFactory.Sprite("UI_Panel"), M.CardFill);

            var border = CcUiFactory.Node(card, "Border");
            CcUiFactory.Stretch(border, 0f, 0f, 0f, 0f);
            CcUiFactory.Image(border, CcUiFactory.Sprite("UI_FieldOutline"),
                index == 0 ? new Color(0.831f, 0.651f, 0.318f, 0.95f) : new Color(1f, 1f, 1f, 0.10f));

            // BODY is the tab the art shows selected, so it carries the gold edge.
            if (index == 0)
            {
                var accent = CcUiFactory.Node(card, "AccentStrip");
                CcUiFactory.PlaceTopLeft(accent, Vector2.zero, new Vector2(M.Px(4f), cardHeight));
                CcUiFactory.Image(accent, CcUiFactory.Sprite("UI_Field"), M.Gold);
            }

            var pad = M.Px(12f);
            var thumbWidth = cardHeight - pad * 2f;
            var artFallback = CcUiFactory.Node(card, "Thumbnail");
            CcUiFactory.PlaceTopLeft(artFallback, new Vector2(pad, pad),
                new Vector2(thumbWidth, cardHeight - pad * 2f));
            var artImage = CcUiFactory.Image(artFallback, CcUiFactory.Icon(icon),
                index == 0 ? new Color(0.831f, 0.651f, 0.318f, 0.55f) : new Color(1f, 1f, 1f, 0.26f),
                Image.Type.Simple);
            artImage.preserveAspect = true;

            var label = CcUiFactory.Node(card, "Title");
            var labelLeft = thumbWidth + pad * 2f;
            CcUiFactory.PlaceTopLeft(label, new Vector2(labelLeft, 0f),
                new Vector2(Mathf.Max(10f, cardWidth - labelLeft - pad), cardHeight));
            var tmp = CcUiFactory.Text(label, title, "Bold", M.Px(M.CardTitleFontSize),
                index == 0 ? M.GoldBright : M.LabelColor, TMPro.TextAlignmentOptions.Left);
            tmp.characterSpacing = 4f;
        }

        // ------------------------------------------------------------------ control panel

        /// <summary>
        ///     Sizes and styles the right-hand control panel and its tab strip.
        /// </summary>
        /// <remarks>
        ///     THE PANEL ROOT IS <c>CustomizationPanelRoot</c>, AND IT MUST STAY A DIRECT CHILD OF
        ///     <c>ControlsRegion</c>. The controller adopts it by name and then re-applies its own anchors - and
        ///     those anchors come from the SERIALIZED <c>panelAnchorMin</c>/<c>panelAnchorMax</c>, so writing
        ///     anchors here would be overwritten at runtime. They are set through the serialized properties instead,
        ///     which is the only edit that survives.
        /// </remarks>
        private static void ApplyControlPanel(Transform root)
        {
            var panel = root.Find("Content/ControlsRegion");
            if (panel == null) return;

            // Pinned to the BOTTOM-right. The right edge is the art's own plate margin, so the plate lines up with the
            // RANDOM button above it and with the settings page's column; the bottom inset clears the BACK / CONFIRM
            // pair, which the art puts BELOW the plate rather than inside it.
            var plateWidth = M.PlateWidth;
            var plateHeight = M.Px(M.PlateHeight);
            CcUiFactory.PlaceAnchored((RectTransform)panel, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(M.CanvasSize.x - M.PanelRight, M.Px(M.ArtPlateBottomInset)),
                new Vector2(plateWidth, plateHeight));

            // ControlsRegion keeps a fully transparent Image: it is a click blocker for the panel area, and the
            // controller's own panel image draws the visible plate underneath it.
            var img = panel.GetComponent<Image>();
            if (img != null) img.color = new Color(0f, 0f, 0f, 0f);

            ApplyPanelRoot(panel);
            ApplyTabRow(panel);
            ApplyTabContent(panel);
        }

        private static void ApplyPanelRoot(Transform panel)
        {
            var panelRoot = panel.Find("CustomizationPanelRoot");
            if (panelRoot == null) return;

            var rt = (RectTransform)panelRoot;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var controller = panel.GetComponentInParent<Zombera.UI.Menus.CharacterCreation.CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var so = new SerializedObject(controller);
            SetVector(so, "panelAnchorMin", Vector2.zero);
            SetVector(so, "panelAnchorMax", Vector2.one);
            SetColor(so, "panelTint", M.PanelFill);
            SetColor(so, "tabActiveTint", M.Gold);
            SetColor(so, "tabNormalTint", M.TabIdle);
            SetColor(so, "panelBackgroundTint", new Color(1f, 1f, 1f, 0f));
            so.ApplyModifiedPropertiesWithoutUndo();

            // The root is forced into a VerticalLayoutGroup by the controller, so every direct child that should be
            // absolutely placed has to opt out of it.
            EnsureIgnoredLayout(rt);
            EnsureIgnoredLayout((RectTransform)panelRoot.Find("TabContentRoot"));

            // The plate is set here rather than left to the controller, because the controller only applies its
            // tint when it CREATES the panel - on an existing prefab object it never re-runs - and the prefab's
            // image happened to carry alpha 0, which drew the whole control panel as nothing at all.
            var plate = panelRoot.GetComponent<Image>();
            if (plate != null)
            {
                plate.sprite = CcUiFactory.Sprite("UI_Panel");
                plate.type = Image.Type.Sliced;
                plate.color = M.PanelFill;
                plate.raycastTarget = false;
            }

            // TabRow and TabContentRoot are placed explicitly below; TabsRow is the ORPHANED strip (empty,
            // ignoreLayout, referenced by no code) that only needs flattening so it cannot draw.
            var orphan = panelRoot.Find("TabsRow");
            if (orphan != null) CcUiFactory.StretchAndReset((RectTransform)orphan);

            var tabContent = panelRoot.Find("TabContentRoot");
            if (tabContent == null) return;

            // THIS USED TO RESERVE ROOM FOR THE TAB STRIP, and now reserves room for the CONTENT FRAME instead. The
            // strip is hidden (see ApplyTabRow), so its height went back to the rows; the frame's ornaments then took
            // a deeper bite, and because the controller re-stretches TabContentRoot from this padding on every build,
            // the editor's own placement in ApplyTabContent is discarded - this figure is the one that decides where
            // the rows actually sit.
            var tabController = panel.GetComponentInParent<Zombera.UI.Menus.CharacterCreation.CharacterCreatorCustomizationController>();
            if (tabController != null)
            {
                var inset = M.Px(M.PanelInset);
                var horizontal = inset + FrameClearance.x;
                var vertical = inset + FrameClearance.y;

                var tabSettings = new SerializedObject(tabController);
                var padding = tabSettings.FindProperty("tabContentPadding");
                if (padding != null)
                {
                    padding.vector4Value = new Vector4(horizontal, vertical, horizontal, vertical);
                    tabSettings.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            foreach (var name in new[] { "BodyTabRoot", "HairTabRoot", "SkinTabRoot", "PresetsTabRoot" })
            {
                var t = tabContent.Find(name);
                if (t != null) CcUiFactory.StretchAndReset((RectTransform)t);
            }
        }

        /// <summary>
        ///     Lays out the existing four tab buttons as the art's strip.
        /// </summary>
        /// <remarks>
        ///     THE BUTTONS ARE NOT REBUILT. <c>TabRow</c>'s four children are found by name and the runtime rewrites
        ///     their labels and click handlers, so only their geometry, icons and labels' styling are touched here.
        ///     <c>SetTabButtonState</c> recolours each button's target graphic, which is why the tint colours are set
        ///     on the controller rather than baked into the images.
        /// </remarks>
        private static void ApplyTabRow(Transform panel)
        {
            var row = panel.Find("CustomizationPanelRoot/TabRow");
            if (row == null) return;

            // THE STRIP IS HIDDEN, NOT DELETED. The four rail cards select the category now, so a second row of the
            // same four controls was redundant. The objects stay in the hierarchy and stay ACTIVE-OR-NOT is no
            // concern to the runtime: CharacterCreatorUIFactory.FindChildRectTransform walks
            // GetComponentsInChildren(true), so BodyTabButton and its siblings are still found by name and are NOT
            // recreated by the scaffolding path. SetActiveTab keeps driving their images, which simply never draw.
            row.gameObject.SetActive(false);
        }

        /// <summary>
        ///     Lays out the four tab buttons as the art's strip - kept for when the strip is shown again.
        /// </summary>
        private static void StyleTabStrip(Transform panel)
        {
            var row = panel.Find("CustomizationPanelRoot/TabRow");
            if (row == null) return;

            var width = M.PlateWidth - M.Px(M.PanelInset) * 2f;
            var gap = M.Px(M.TabGap);

            // THE TABS TAKE THEIR WIDTH FROM THE ART; THE STRIP KEEPS A FIXED HEIGHT. The atlas tab is 97x72 -
            // close to square - so four of them stretched across the full plate would be about three times too tall
            // and would swallow the top of the panel, pushing the nine slider rows out of the viewport where the
            // mask would clip them. Fixing the strip and deriving the width keeps the art's proportions and leaves
            // the rows their space.
            var art = CharacterCreatorAtlas.Sprite(TabIcons[0]);
            var stripHeight = M.Px(M.TabBarHeight);
            var tabWidth = art != null && art.rect.width > 0f
                ? stripHeight * art.rect.width / art.rect.height
                : (width - gap * 3f) / 4f;

            CcUiFactory.PlaceTopLeft((RectTransform)row, new Vector2(M.Px(M.PanelInset), M.Px(M.PanelInset)),
                new Vector2(width, stripHeight));
            EnsureIgnoredLayout((RectTransform)row);

            // TabRow normally carries a HorizontalLayoutGroup that sizes the four buttons to its own spacing. The
            // art's tabs are placed individually instead, left-aligned in the strip.
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            if (layout != null) layout.enabled = false;

            // The tabs are CENTRED in the strip. Sized from the art they occupy about a quarter of the plate's width,
            // and left-aligned that reads as a mistake rather than as a bar.
            var tabsTotal = Categories.Length * tabWidth + gap * (Categories.Length - 1);
            var tabOffset = (width - tabsTotal) * 0.5f;

            for (var i = 0; i < Categories.Length; i++)
                StyleTab(row.Find(Categories[i] + "TabButton"), Categories[i], i,
                    new Rect(tabOffset + i * (tabWidth + gap), 0f, tabWidth, stripHeight));
        }

        private static void StyleTab(Transform tab, string title, int index, Rect rect)
        {
            if (tab == null) return;

            CcUiFactory.Place((RectTransform)tab, rect);

            // The atlas tab tile carries its own icon AND caption, so nothing is composited over it.
            var tabArt = CharacterCreatorAtlas.Sprite(TabIcons[index]);
            if (tabArt != null)
            {
                CcUiFactory.Image((RectTransform)tab, tabArt, Color.white, Image.Type.Simple);
                CcUiFactory.Remove(tab, "Icon");
                CcUiFactory.Remove(tab, "Label");
                return;
            }

            var img = CcUiFactory.Image((RectTransform)tab, CcUiFactory.Sprite("UI_Field"), M.TabIdle);
            var btn = tab.GetComponent<Button>();
            if (btn != null) btn.targetGraphic = img;

            var iconSize = M.Px(26f);
            var iconRect = CcUiFactory.Node(tab, "Icon");
            CcUiFactory.PlaceCentred(iconRect, new Vector2(rect.width * 0.28f, rect.height * 0.5f),
                new Vector2(iconSize, iconSize));

            var iconAtlas = CharacterCreatorAtlas.Sprite("Tab_" + title);
            var iconImage = CcUiFactory.Image(iconRect,
                iconAtlas != null ? iconAtlas : CcUiFactory.Icon("Tab_" + title),
                iconAtlas != null ? Color.white : M.MutedColor, Image.Type.Simple);
            iconImage.preserveAspect = true;

            // The label object is reused: the runtime writes the tab's display text into it.
            var label = tab.Find("Label");
            if (label == null) label = CcUiFactory.Node(tab, "Label");
            var labelWidth = rect.width * 0.60f;
            CcUiFactory.PlaceCentred((RectTransform)label,
                new Vector2(rect.width * 0.46f + labelWidth * 0.5f, rect.height * 0.5f),
                new Vector2(labelWidth, M.Px(26f)));
            var tmp = CcUiFactory.Text((RectTransform)label, title.ToUpperInvariant(), "Bold",
                M.Px(M.TabFontSize), M.MutedColor, TMPro.TextAlignmentOptions.Left);
            tmp.characterSpacing = 5f;
        }

        /// <summary>The tab content area, below the strip and inside the panel's padding.</summary>
        private static void ApplyTabContent(Transform panel)
        {            var content = panel.Find("CustomizationPanelRoot/TabContentRoot");
            if (content == null) return;

            // INSET BY THE FRAME, NOT JUST BY THE PANEL. The content frame's ornaments are about 100px deep, so a
            // control placed within that of the panel's edge is drawn underneath the goldwork - which is exactly what
            // the slider labels and readouts were doing when the frame was only as wide as the tab root.
            var inset = M.Px(M.PanelInset);
            var horizontal = inset + FrameClearance.x;
            var vertical = inset + FrameClearance.y;
            var top = vertical;
            var width = M.PlateWidth - horizontal * 2f;
            var height = M.Px(M.PlateHeight) - top - vertical;

            // Anchored to the panel's TOP-left and placed downward. The panel itself is bottom-anchored, so these
            // offsets are in its own space. The run below the strip is what the strip used to reserve - see
            // ApplyControlPanel.
            var rt = (RectTransform)content;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(inset, -top);
            rt.sizeDelta = new Vector2(width, height);

            StyleBodyRows(content);
        }

        /// <summary>
        ///     Puts the box plate behind the Body tab's slider rows.
        /// </summary>
        /// <remarks>
        ///     A CHILD OF THE TAB ROOT, NOT OF THE SCROLL AREA. The scroll area carries the ScrollRect, and its
        ///     viewport masks the rows to itself; a plate added inside either would either scroll with the rows or be
        ///     clipped by the mask. Sitting under both makes it a static surface the rows move across.
        ///     <para>
        ///         IT IS THE FIRST CHILD, so it draws behind everything already there - the alternative is a sibling
        ///         order that depends on when each object happened to be created.
        ///     </para>
        ///     <para>
        ///         SLICED, AND THE PROPORTIONS HAPPEN TO SUIT. The tile is 216x208 and the tab root is 735x738, so it
        ///         maps almost exactly - but the 9-slice border is what holds the frame's corners at their drawn size
        ///         rather than scaling them with the plate.
        ///     </para>
        /// </remarks>
        /// <summary>
        ///     Puts the framed plate on the customization panel itself, so it is the content's container.
        /// </summary>
        /// <remarks>
        ///     ON THE PANEL, NOT INSIDE IT. Drawn on the Body tab's root instead, the frame sat in the middle of the
        ///     content with the rows running out past both of its edges - the labels outside its left frame and the
        ///     readouts outside its right - which reads as a decorative box that happens to be in the way rather than
        ///     as the surface the controls live on. As the panel's own plate it bounds the whole thing.
        ///     <para>
        ///         IT MUST SIT ABOVE THE PANEL'S OWN PLATE AND BELOW EVERYTHING ELSE. The panel already carries
        ///         <c>PanelBackgroundImage</c>; a frame placed behind it would be hidden by it, and one placed in
        ///         front of the content would cover the controls. Sibling index 1 is exactly that gap.
        ///     </para>
        ///     <para>
        ///         THE CONTENT IS INSET TO MATCH, in <see cref="ApplyTabContent" />: the frame's ornaments are about
        ///         100px deep, so anything drawn closer to the panel's edge than that lands underneath the goldwork.
        ///     </para>
        /// </remarks>
        private static void ApplyContentFrame(Transform root)
        {
            var panelRoot = root.Find("Content/ControlsRegion/CustomizationPanelRoot");
            if (panelRoot == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] CustomizationPanelRoot not found; no content frame.");
                return;
            }

            // The plate used to be a child of the Body tab, and then a sibling node of its own. Both are removed so
            // that only the one on the panel's existing background object can draw: a leftover node is invisible in
            // the hierarchy but not on screen, and it silently wins by being later among the siblings.
            var bodyRoot = panelRoot.Find("TabContentRoot/BodyTabRoot");
            if (bodyRoot != null) CcUiFactory.Remove((RectTransform)bodyRoot, "SlidersBackground");
            CcUiFactory.Remove((RectTransform)panelRoot, "ContentFrame");

            var plate = LoadScrollArea();
            if (plate == null) return;

            // ON the panel's existing background object rather than on a node of our own. That object is already the
            // panel's plate, already first among the panel's children and already kept in step by the runtime's
            // EnsurePanelBackgroundImage - which preserves whatever sprite it finds. A second node would sit either
            // behind that plate, and be hidden, or in front of the content, and cover it.
            var background = panelRoot.Find("PanelBackgroundImage") as RectTransform;
            if (background == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] PanelBackgroundImage not found; no content frame.");
                return;
            }

            var image = CcUiFactory.Image(background, plate, Color.white, Image.Type.Sliced);
            image.raycastTarget = false;

            ClearPanelPlate(root, panelRoot);
        }

        /// <summary>
        ///     Takes the panel root's own rectangle out of the picture, and makes sure the frame's plate is visible.
        /// </summary>
        /// <remarks>
        ///     TWO PLATES WERE STACKED, AND ONLY ONE SHOULD SHOW. The root carries a full-rectangle Image as well as
        ///     the background image, and that rectangle has square corners - so an ornate frame with cut corners drawn
        ///     on top of it left the rectangle's corners sticking out around the goldwork, which reads as a larger
        ///     straight-cut box that the frame sits inside.
        ///     <para>
        ///         THE CONTROLLER IS ON THE PANEL ROOT, NOT ON THIS OBJECT. Both fields below are serialized on it, and
        ///         looking for it here - on the customization panel root, one level down - returns null and silently
        ///         does nothing, which is how the dark rectangle survived the first attempt at removing it.
        ///     </para>
        ///     <para>
        ///         THE SPRITE GOES AS WELL AS THE COLOUR. Clearing only the tint leaves the root holding a UI_Panel
        ///         sprite that the runtime then moves down to the background child - which already carries the frame -
        ///         so the sprite is destroyed rather than relocated, and the art checker reports it as lost.
        ///     </para>
        ///     <para>
        ///         All three are re-applied by the runtime on every build, so they are cleared here rather than by
        ///         switching anything off, which the runtime would simply undo.
        ///     </para>
        /// </remarks>
        private static void ClearPanelPlate(Transform root, Transform panelRoot)
        {
            var rootImage = panelRoot.GetComponent<Image>();
            if (rootImage != null)
            {
                rootImage.sprite = null;
                rootImage.color = new Color(0f, 0f, 0f, 0f);
            }

            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No customization controller on the panel root, "
                                 + "so the plate behind the content frame could not be cleared.");
                return;
            }

            var so = new SerializedObject(controller);
            SetAlpha(so, "panelTint", 0f);

            // ...and the frame's own plate is made opaque, because the same runtime pass drives it from this field and
            // a zero alpha here leaves the frame drawn and invisible.
            SetAlpha(so, "panelBackgroundTint", 1f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetAlpha(SerializedObject so, string field, float alpha)
        {
            var prop = so.FindProperty(field);
            if (prop == null) return;

            var colour = prop.colorValue;
            if (Mathf.Approximately(colour.a, alpha)) return;

            prop.colorValue = new Color(colour.r, colour.g, colour.b, alpha);
        }

        /// <summary>
        ///     Loads the framed scroll-area plate, setting the 9-slice border it needs on the way.
        /// </summary>
        /// <remarks>
        ///     THE BORDER IS SET HERE BECAUSE THE ASSET IS NOT AN EXTRACTED TILE. Everything else this builder draws
        ///     comes out of the icon folders with a border already published by the name table; this one is a
        ///     full-canvas plate the artist supplies directly, so its import settings are this method's business.
        ///     <para>
        ///         THE FIGURES COME OFF THE ART. The frame's corner plates and edge tabs reach roughly 100px in from
        ///         each side and a little further top and bottom, so a border a little larger than that keeps every
        ///         gold ornament at its drawn size and leaves only the flat middle to stretch. That middle measures a
        ///         standard deviation of 5.6 luminance, so compressing it is invisible - which is what makes a
        ///         1672x941 tile usable on a 640x643 area at all.
        ///     </para>
        /// </remarks>
        private static Sprite LoadScrollArea()
        {
            var importer = AssetImporter.GetAtPath(ScrollAreaPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No importer for " + ScrollAreaPath + ".");
                return null;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;

            if (importer.spriteBorder != ScrollAreaBorder)
            {
                importer.spriteBorder = ScrollAreaBorder;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(ScrollAreaPath);
        }

        /// <summary>
        ///     Pushes the art's row pitch and inset into the scroll area that already holds the nine rows.
        /// </summary>
        /// <remarks>
        ///     The nine <c>&lt;dnaName&gt;Row</c> objects are adopted by name at runtime and re-laid-out by a
        ///     VerticalLayoutGroup, so their individual geometry is not the builder's to set - the group's spacing
        ///     and the viewport's padding are. Fixing the inset here is what stops the rows sitting hard against the
        ///     panel's left edge, which is what made the old layout look like it had fallen out of its own frame.
        /// </remarks>
        private static void StyleBodyRows(Transform content)
        {
            var scroll = content.Find("BodyTabRoot/SliderScrollArea");
            if (scroll == null) return;

            CcUiFactory.Stretch((RectTransform)scroll, 0f, 0f, 0f, 0f);

            var viewport = scroll.Find("Viewport");
            if (viewport != null)
            {
                var vrt = (RectTransform)viewport;
                vrt.anchorMin = Vector2.zero;
                vrt.anchorMax = Vector2.one;
                vrt.pivot = new Vector2(0.5f, 0.5f);
                // Left inset matches the label column's own inset so the icon and the header line up; the right
                // inset clears the scrollbar.
                vrt.offsetMin = new Vector2(0f, 0f);
                vrt.offsetMax = new Vector2(-18f, 0f);
            }

            var inner = scroll.Find("Viewport/Content");
            if (inner == null) return;

            // The scroll content carries a stale anchoredPosition from the prefab, and a ScrollRect only rewrites
            // it when something scrolls. Nine rows therefore sat ~940 units above the viewport - entirely outside
            // the RectMask2D - so the body tab rendered as an empty plate with no error anywhere.
            var innerRect = (RectTransform)inner;
            innerRect.anchoredPosition = Vector2.zero;
            innerRect.offsetMin = Vector2.zero;
            innerRect.offsetMax = Vector2.zero;

            var group = inner.GetComponent<VerticalLayoutGroup>();
            if (group != null)
            {
                group.padding = new RectOffset(0, 0, 0, 0);
                group.childAlignment = TextAnchor.UpperLeft;

                // Spacing is DERIVED from the row block height rather than set to a fixed number, so the nine rows
                // always add up to the content area. A fixed pitch that overshoots would push rows past the
                // viewport, where the RectMask2D silently swallows them.
                var block = M.Px(M.RowBlockHeight);
                var available = ((RectTransform)inner.parent).rect.height;
                var pitch = Mathf.Min(M.Px(M.RowPitch), available / 9f);
                group.spacing = Mathf.Max(0f, pitch - block);
            }

            // ROW INTERNALS ARE CONSTRAINED TO THE REFERENCE'S COLUMNS. Left to itself the runtime's row group
            // stretches the header and the slider to the full content width - measured at 1464 of a 1484-wide
            // plate, or 99%. The reference puts the label in the left fifth, the track from about 20% to 82%, and
            // the value readout at the right edge. Unconstrained, the labels were clipped at the plate's left edge
            // and the sliders ran across the character preview.
            ConstrainRows(inner, ((RectTransform)inner.parent).rect.width);

            // Icons go on AFTER the columns, because they join the label rather than sitting beside it.
            ApplyRowIcons(inner, AssetDatabase.LoadAssetAtPath<CharacterAppearanceCatalog>(CatalogPath));
        }

        /// <summary>Reference column boundaries as a fraction of the plate's inner width.</summary>
        private const float LabelColumnStart = 0.02f;

        private const float SliderColumnStart = 0.20f;

        private const float SliderColumnEnd = 0.82f;

        /// <summary>
        ///     Pins each row's header and slider into the reference's three columns.
        /// </summary>
        /// <remarks>
        ///     THIS PASS IS THE FALLBACK, NOT THE FIX. The runtime rebuilds every row on load and lays it out through
        ///     <c>HorizontalLayoutGroup</c> and <c>VerticalLayoutGroup</c> groups that run with <c>childControlWidth</c>:
        ///     they DERIVE each child's rect from its <see cref="LayoutElement" /> and overwrite the anchored position,
        ///     so the anchors and <c>sizeDelta</c> written here are read by nobody once the game is running. They are
        ///     still worth writing because they are what the prefab shows in isolation, before any controller has
        ///     built anything - but the columns that actually appear on screen come from
        ///     <c>CharacterCreatorBodyTabHelper.ApplyRowColumnLayout</c>, which is why the two share their fractions.
        /// </remarks>
        private static void ConstrainRows(Transform content, float innerWidth)
        {
            var labelStart = innerWidth * LabelColumnStart;
            var sliderStart = innerWidth * SliderColumnStart;
            var sliderEnd = innerWidth * SliderColumnEnd;
            var labelWidth = sliderStart - labelStart - M.Px(8f);
            var valueWidth = innerWidth - sliderEnd - M.Px(6f);

            foreach (Transform row in content)
            {
                var header = row.Find("HeaderRow");
                if (header != null)
                {
                    foreach (Transform child in header)
                    {
                        if (child.name.EndsWith("Value")) continue;   // the readout keeps its own narrow column
                        var rt = (RectTransform)child;
                        rt.anchorMin = new Vector2(0f, 0.5f);
                        rt.anchorMax = new Vector2(0f, 0.5f);
                        rt.pivot = new Vector2(0f, 0.5f);
                        rt.anchoredPosition = new Vector2(labelStart, 0f);
                        rt.sizeDelta = new Vector2(labelWidth, rt.sizeDelta.y);

                        // flexibleWidth is the value that decides the column at runtime. From
                        // CharacterCreatorUIFactory.CreateLabel it is 1, and a flexible label takes the whole header
                        // line and pushes the value readout off the right edge.
                        PinColumn(rt, labelWidth);
                    }
                }

                // The slider is a direct child of the row, named "<dnaName>RowSlider".
                for (var i = 0; i < row.childCount; i++)
                {
                    var child = row.GetChild(i);
                    if (!child.name.EndsWith("Slider")) continue;

                    var rt = (RectTransform)child;
                    rt.anchorMin = new Vector2(0f, 0.5f);
                    rt.anchorMax = new Vector2(0f, 0.5f);
                    rt.pivot = new Vector2(0f, 0.5f);
                    rt.anchoredPosition = new Vector2(sliderStart, 0f);
                    rt.sizeDelta = new Vector2(sliderEnd - sliderStart, rt.sizeDelta.y);

                    PinColumn(rt, sliderEnd - sliderStart);
                }

                // The value readout: last child of the header, hugging the right edge.
                var headerRow = row.Find("HeaderRow");
                if (headerRow == null) continue;

                foreach (Transform child in headerRow)
                {
                    if (!child.name.EndsWith("Value")) continue;

                    var rt = (RectTransform)child;
                    rt.anchorMin = new Vector2(1f, 0.5f);
                    rt.anchorMax = new Vector2(1f, 0.5f);
                    rt.pivot = new Vector2(1f, 0.5f);
                    rt.anchoredPosition = Vector2.zero;
                    rt.sizeDelta = new Vector2(valueWidth, rt.sizeDelta.y);

                    PinColumn(rt, valueWidth);
                }
            }
        }

        /// <summary>Fixes a row child's width so neither row group can stretch it back to full width.</summary>
        private static void PinColumn(RectTransform rt, float width)
        {
            if (rt == null) return;

            var element = rt.GetComponent<LayoutElement>();
            if (element == null) element = rt.gameObject.AddComponent<LayoutElement>();

            element.flexibleWidth = 0f;
            element.minWidth = width;
            element.preferredWidth = width;
        }

        // ------------------------------------------------------------------ action bar

        private static void ApplyActionBar(Transform root)
        {
            var bar = root.Find("BottomBar");
            if (bar == null) return;

            CcUiFactory.Stretch((RectTransform)bar, 0f, 0f, 0f, 0f);
            var barImg = bar.GetComponent<Image>();
            if (barImg != null)
            {
                barImg.color = new Color(0f, 0f, 0f, 0f);

                // A TRANSPARENT FULL-SCREEN IMAGE IS AN INVISIBLE CLICK-EATER. Clearing the colour makes the bar
                // invisible but leaves it hit-testable, and the bar is drawn at a LATER sibling index than TopBar -
                // so it sat over the name field, the dice, the gender toggle and RANDOM and took every click meant for
                // them. Measured with EventSystem.RaycastAll: all four reported 'BottomBar' as their top hit, at depth
                // 29 against the buttons' 22-28. CONFIRM survived only because it is INSIDE this bar and so draws
                // above it. The bar is a container; everything in it has a graphic of its own.
                barImg.raycastTarget = false;
            }

            // The art's pair is right-aligned, with CONFIRM's right edge a small fraction of the width in from the
            // screen edge and BACK one gap to its left.
            var size = M.Px(M.ButtonSize);
            var gap = M.Px(M.ButtonGap);
            var confirmRightInset = M.CanvasSize.x * M.ButtonRightFraction;
            var backRightInset = confirmRightInset + size.x + gap;
            var bottomInset = M.Px(M.ArtSize.y - M.ButtonTop - M.ButtonSize.y);

            // CONFIRM's hover tile is the bright gold face and reads from across the screen; BACK's is two points
            // brighter than its resting tile and reads as nothing, so BACK lifts its colour instead.
            StyleActionButton(bar.Find("ConfirmButton"), "CONFIRM", "Btn_Confirm_Default", size, confirmRightInset,
                bottomInset, true, artHoverReads: true);
            StyleActionButton(bar.Find("CloseButton"), "BACK", "Btn_Back_Default", size, backRightInset, bottomInset,
                false, artHoverReads: false);
        }

        /// <summary>
        ///     Styles one of the two action buttons from the atlas, pinned to the bottom-right as the art's pair.
        /// </summary>
        /// <remarks>
        ///     THE ATLAS SPRITE IS THE WHOLE BUTTON - plate, bevel, border and all - so no separate fill or border is
        ///     composited over it. THE WORD IS DRAWN INTO THE ART TOO, which is why the live label is left blank when
        ///     the art is present: an earlier version kept it, on the belief that the controller rewrote button text
        ///     at runtime, and the result printed "CONFIRM" and "BACK" twice at two different offsets - the atlas's
        ///     own copy, and a TMP label sitting on top of it. Nothing rewrites that text; the two label constants in
        ///     <c>CharacterCreatorStyle</c> have no readers.
        /// </remarks>
        private static void StyleActionButton(Transform button, string text, string spriteName, Vector2 size,
                                              float rightInset, float bottomInset, bool primary,
                                              bool artHoverReads)
        {
            if (button == null) return;

            CcUiFactory.PlaceAnchored((RectTransform)button, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(rightInset, bottomInset), size);
            EnsureIgnoredLayout((RectTransform)button);

            ApplyAtlasButtonChrome(button, spriteName, primary, artHoverReads);

            // The label object is reused so the runtime keeps writing into the same TMP_Text.
            //
            // Deliberately NOT `??`: Unity overloads == for Object, so a destroyed-but-not-null reference is
            // "null" to `==` and "not null" to `??`, and the coalescing chain would hand back a dead Transform.
            var label = button.Find("Confirm");
            if (label == null) label = button.Find("Close");
            if (label == null) label = button.Find("Label");
            if (label == null) label = CcUiFactory.Node(button, "Label");
            CcUiFactory.Stretch((RectTransform)label, 0f, 0f, 0f, 0f);

            // BLANK WHEN THE ART CARRIES THE WORD, so it is not printed twice. The object itself is kept rather than
            // deleted - it is where a relabel would go, and keeping it means the hierarchy is the same shape whether
            // or not the atlas resolved. Without the art the label IS the button's only text, so it is drawn.
            var labelText = HasAtlasArt(spriteName) ? string.Empty : text;
            var tmp = CcUiFactory.Text((RectTransform)label, labelText, "Bold", M.Px(M.ButtonFontSize),
                primary ? M.Ink : M.LabelColor, TMPro.TextAlignmentOptions.Center);
            tmp.characterSpacing = 6f;
        }

        /// <summary>Whether the atlas carries a button tile under this name.</summary>
        private static bool HasAtlasArt(string spriteName)
        {
            return CharacterCreatorAtlas.Sprite(spriteName) != null;
        }

        /// <summary>
        ///     Puts an atlas button tile on a button, and takes off the chrome it replaces.
        /// </summary>
        /// <remarks>
        ///     THE ATLAS TILE IS THE WHOLE BUTTON - plate, bevel, border and the word itself - so nothing is
        ///     composited over it: no fill, no border, and no hover or pressed tint, because the art carries those as
        ///     separate tiles and a tint on top of them would double the effect. Everything this skips still happens
        ///     when the sprite does not resolve, so a project without the atlas keeps the composited look rather than
        ///     losing its buttons.
        /// </remarks>
        /// <summary>
        ///     The name of a button's sibling state sprite: <c>Btn_Confirm_Default</c> + <c>_Pressed</c> gives
        ///     <c>Btn_Confirm_Pressed</c>.
        /// </summary>
        /// <remarks>
        ///     Returns null for a name that is not a <c>_Default</c> tile, so a caller passing something else - the
        ///     dice icon, say - simply gets no state sprites rather than a name that happens to collide with another
        ///     button's art.
        /// </remarks>
        private static string StateSpriteName(string baseName, string stateSuffix)
        {
            const string defaultSuffix = "_Default";
            if (string.IsNullOrEmpty(baseName)) return null;
            if (!baseName.EndsWith(defaultSuffix, System.StringComparison.Ordinal)) return null;

            return baseName.Substring(0, baseName.Length - defaultSuffix.Length) + stateSuffix;
        }

        /// <summary>Multiplied into a button's art while the pointer is over it.</summary>
        /// <remarks>
        ///     Above one on purpose: the UI shader multiplies, so this brightens the sprite in place. It exists because
        ///     several of the atlas's hover tiles are indistinguishable from their resting tile.
        /// </remarks>
        private static readonly Color HoverLift = new(1.25f, 1.25f, 1.25f, 1f);

        /// <summary>Multiplied into a button's art while it is held down.</summary>
        private static readonly Color PressedDip = new(0.82f, 0.82f, 0.82f, 1f);

        private static void ApplyAtlasButtonChrome(Transform button, string spriteName, bool primary,
                                                   bool artHoverReads = true)
        {
            var atlas = CharacterCreatorAtlas.Sprite(spriteName);

            var img = CcUiFactory.Image((RectTransform)button,
                atlas != null ? atlas : CcUiFactory.Sprite("UI_Field"),
                atlas != null ? Color.white : (primary ? M.Gold : new Color(0.035f, 0.039f, 0.047f, 0.78f)),
                atlas != null ? Image.Type.Simple : Image.Type.Sliced);

            var btn = button.GetComponent<Button>();
            if (btn != null)
            {
                btn.targetGraphic = img;

                // A BUTTON'S GRAPHIC HAS TO BE HIT-TESTABLE, AND THIS ONE COMES FROM A HELPER THAT TURNS RAYCASTS OFF.
                // CcUiFactory.Image clears raycastTarget on everything it draws, which is right for the many pieces
                // that are decoration and wrong for the one thing the EventSystem has to find: with it cleared, the
                // GraphicRaycaster returns nothing over the button, no pointer event is raised, and onClick never runs.
                // Measured across the panel before this line: CONFIRM, BACK, RANDOM, both gender segments and all four
                // cards were raycastTarget false, so none of them could be clicked.
                img.raycastTarget = true;

                var colors = btn.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = Color.white;
                colors.pressedColor = Color.white;
                colors.selectedColor = Color.white;
                colors.disabledColor = Color.white;
                colors.fadeDuration = 0.08f;
                btn.colors = colors;

                // HOVER AND PRESSED COME FROM THE ART OR FROM THE COLOUR BLOCK, AND THE ART DECIDES WHICH.
                //
                // The atlas carries a state tile per button, but only CONFIRM's hover tile actually reads as a
                // highlight. Measured over the tiles as the share of pixels lit: CONFIRM runs 12% at rest to 84% on
                // hover, while BACK, RESET and RANDOM move by two or three points and are indistinguishable at button
                // size - a sprite swap there produces a hover the player simply cannot see, which is exactly how RANDOM
                // came to have no visible hover at all. Those buttons tint instead, which also gives them a pressed
                // state the art does not meaningfully provide.
                if (artHoverReads)
                {
                    // THE SIBLING SPRITES ARE RESOLVED BY NAME RATHER THAN PASSED IN, so this covers every button that
                    // comes through here without each caller remembering a pair. A tile that was never cut resolves to
                    // null, and uGUI then leaves the graphic on whatever sprite it is already showing instead of
                    // blanking it.
                    //
                    // selectedSprite IS DELIBERATELY LEFT ALONE. A button that keeps the keyboard focus would otherwise
                    // sit permanently in its hover art, which reads as stuck rather than focused.
                    btn.transition = Selectable.Transition.SpriteSwap;

                    var states = btn.spriteState;
                    states.highlightedSprite = CharacterCreatorAtlas.Sprite(StateSpriteName(spriteName, "_Hover"));
                    states.pressedSprite = CharacterCreatorAtlas.Sprite(StateSpriteName(spriteName, "_Pressed"));
                    btn.spriteState = states;
                }
                else
                {
                    var lift = btn.colors;
                    lift.normalColor = Color.white;
                    lift.highlightedColor = HoverLift;
                    lift.pressedColor = PressedDip;
                    lift.selectedColor = Color.white;
                    lift.disabledColor = Color.white;
                    lift.colorMultiplier = 1f;
                    lift.fadeDuration = 0.08f;
                    btn.colors = lift;
                    btn.transition = Selectable.Transition.ColorTint;
                }
            }

            if (atlas == null)
            {
                var border = CcUiFactory.Node(button, "Border");
                CcUiFactory.Stretch(border, 0f, 0f, 0f, 0f);
                CcUiFactory.Image(border, CcUiFactory.Sprite("UI_FieldOutline"),
                    primary ? new Color(0.749f, 0.596f, 0.310f, 1f) : new Color(0.451f, 0.392f, 0.278f, 1f));
                return;
            }

            CcUiFactory.Remove(button, "Border");
        }

        // ------------------------------------------------------------------ preview

        /// <summary>
        ///     Keeps the middle column clear and shrinks the portrait thumbnail out of the way.
        /// </summary>
        /// <remarks>
        ///     <c>PreviewRegion</c> MUST NOT BE REPARENTED. <c>PreviewFitting</c> resolves it with the literal path
        ///     <c>transform.Find("Content/PreviewRegion")</c>, so moving it under a different parent silently costs
        ///     the preview its fit-to-avatar behaviour. Only its rectangle is set here.
        /// </remarks>
        private static void ApplyPreview(Transform root)
        {
            var preview = root.Find("Content/PreviewRegion");
            if (preview == null) return;

            CcUiFactory.Stretch((RectTransform)preview, 0f, 0f, 0f, 0f);

            var img = preview.GetComponent<Image>();
            if (img != null) img.color = new Color(0f, 0f, 0f, 0f);

            // The portrait thumbnail is a small square tucked into the bottom-left of the preview void.
            var portrait = preview.Find("PortraitPreview");
            if (portrait == null) return;

            CcUiFactory.PlaceBottomLeft((RectTransform)portrait,
                new Vector2(M.Gutter, M.Px(110f)), M.Px(new Vector2(96f, 96f)));
        }

        // ------------------------------------------------------------------ data + wear

        /// <summary>
        ///     Points the controller at the appearance catalog.
        /// </summary>
        /// <remarks>
        ///     THIS WAS NULL, AND IT WAS SILENTLY DISABLING THE WHOLE BODY TAB. The prefab ships
        ///     <c>optionCatalog: {fileID: 0}</c> and the fallback in <c>TryResolveCatalog</c> does
        ///     <c>Resources.Load&lt;CharacterAppearanceCatalog&gt;</c> - but the only catalog in the project lives at
        ///     <c>Assets/02_Shared/ScriptableObjects/</c>, which is not a <c>Resources</c> folder, so the load returns
        ///     null on every machine. With a null catalog the body-row loop never runs, the slider dictionary is
        ///     cleared and left empty, and all nine prefab sliders end up with no <c>onValueChanged</c> listener -
        ///     they move but change nothing. The same null also collapses the race list to a hardcoded pair.
    /// </remarks>
        private static void ApplyCatalog(Transform root)
        {
            var controller = root.GetComponent<Zombera.UI.Menus.CharacterCreation.CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var catalog = AssetDatabase.LoadAssetAtPath<ScriptableObject>(CatalogPath);
            if (catalog == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] Catalog not found at " + CatalogPath);
                return;
            }

            var so = new SerializedObject(controller);
            var prop = so.FindProperty("optionCatalog");
            if (prop == null) return;

            if (prop.objectReferenceValue == null)
            {
                prop.objectReferenceValue = catalog;
                so.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[CharacterCreatorUiLayoutBuilder] Assigned optionCatalog (was null in the prefab).");
            }
        }

        /// <summary>Wears the panel plate, matching the settings page.</summary>
        private static void ApplyWear(Transform root)
        {
            var panel = root.Find("ControlsRegion/CustomizationPanelRoot");
            if (panel != null)
                CcUiFactory.Wear((RectTransform)panel, "Grunge_Fine", new Color(1f, 1f, 1f, 0.030f),
                    Image.Type.Tiled);

            var confirm = root.Find("BottomBar/ConfirmButton");
            if (confirm != null)
                CcUiFactory.Wear((RectTransform)confirm, "Grunge_Scratch", new Color(0f, 0f, 0f, 0.22f),
                    Image.Type.Simple);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        ///     Marks a direct child of the customization panel as absolutely placed.
        /// </summary>
        /// <remarks>
        ///     The controller puts a VerticalLayoutGroup on <c>CustomizationPanelRoot</c> and controls padding, but
        ///     it never touches <c>ignoreLayout</c> - so this flag, once set, is one of the few authored values in
        ///     that subtree the runtime will not overwrite. Without it the tab strip and the content area are
        ///     stacked in flow order and every measured position is ignored.
        /// </remarks>
        /// <summary>
        ///     Stops the preview surface painting over the backdrop, and makes sure it is fed by a live camera.
        /// </summary>
        /// <remarks>
        ///     THE DARK RECTANGLE IS <c>UMACharacterPanel</c>'s OWN IMAGE, NOT THE CHARACTER. It is a full-panel Image
        ///     with a near-black colour and no sprite, and it sits IN FRONT of the backdrop - so it hides the art while
        ///     the character, which is drawn by the <c>UmaPreviewRawImage</c> child ON TOP of it, stays visible either
        ///     way. That is why clearing it looked like it would remove the character: the two are stacked, and only
        ///     the lower of them is the rectangle.
        ///     <para>
        ///         The Image is switched off rather than tinted, so nothing has to stay in sync with the backdrop's
        ///         colour and an opaque full-screen fill is not paid for twice.
        ///     </para>
        ///     <para>
        ///         THE DISPLAY AND THE CAMERA ALSO DISAGREE. In the prefab the preview camera renders into
        ///         <c>RT_CharacterPreview</c> while the RawImage shows <c>RT_UMA_Preview</c>, so nothing connects them
        ///         until the controller happens to reassign the texture at runtime. This points the display at the
        ///         camera's actual target, which is the arrangement the controller itself establishes.
        ///     </para>
        /// </remarks>
        private static void ApplyPreviewSurface(Transform root)
        {
            var surface = root.Find("Content/PreviewRegion/UMACharacterPanel");
            if (surface == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] UMACharacterPanel not found under PreviewRegion.");
                return;
            }

            var fill = surface.GetComponent<Image>();
            if (fill != null)
            {
                fill.enabled = false;
                fill.color = new Color(0f, 0f, 0f, 0f);
            }

            var display = surface.Find("UmaPreviewRawImage");
            var raw = display != null ? display.GetComponent<RawImage>() : null;
            if (raw == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No RawImage on UmaPreviewRawImage.");
                return;
            }

            var camera = FindPreviewCamera(root);
            if (camera == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No preview camera found; leaving the display texture as is.");
                return;
            }

            var cameraTarget = camera.targetTexture;
            if (cameraTarget == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] Preview camera '" + camera.name
                                 + "' renders straight to the screen; the display has nothing to sample.");
                return;
            }

            if (raw.texture != cameraTarget)
            {
                Debug.Log("[CharacterCreatorUiLayoutBuilder] Preview display is showing '"
                          + (raw.texture != null ? raw.texture.name : "nothing") + "' while camera '" + camera.name
                          + "' renders to '" + cameraTarget.name + "'; pointing the display at the camera.");
            }

            raw.texture = cameraTarget;
            raw.color = Color.white;
            raw.raycastTarget = false;
        }

        /// <summary>
        ///     The camera the preview display should be sampling: the one the controller was given, else the only
        ///     camera that renders into a texture.
        /// </summary>
        private static Camera FindPreviewCamera(Transform root)
        {
            var controller = root.GetComponent<Zombera.UI.Menus.CharacterCreation.CharacterCreatorCustomizationController>();
            if (controller != null)
            {
                var so = new SerializedObject(controller);
                var prop = so.FindProperty("previewCamera");
                if (prop != null && prop.objectReferenceValue is Camera assigned) return assigned;
            }

            var refs = root.GetComponent<Zombera.UI.Menus.CharacterCreation.CharacterCreatorRefs>();
            var display = refs != null ? refs.previewDisplay : null;
            if (display != null && display.texture is RenderTexture shown)
            {
                foreach (var camera in Resources.FindObjectsOfTypeAll<Camera>())
                    if (camera.targetTexture == shown)
                        return camera;
            }

            foreach (var camera in Resources.FindObjectsOfTypeAll<Camera>())
                if (camera.targetTexture != null)
                    return camera;

            return null;
        }

        /// <summary>
        ///     Sprite name for a Body-tab row icon, keyed by the control's dnaName.
        /// </summary>
        /// <remarks>
        ///     THE KEYS ARE THE DNA NAMES, NOT THE DISPLAY NAMES, because the rows are adopted by dnaName and the
        ///     controller looks them up the same way - so a row can be renamed for display without this mapping
        ///     silently pointing at the wrong glyph. The names on the right are the files
        ///     <c>CharacterCreatorRowArtExtractor</c> cuts from the second sheet, so the two agree by name rather than
        ///     by position; the extractor names each tile after the entry it drew, which is why HEAD SIZE is written
        ///     last on the sheet but still keyed to <c>headSize</c> here.
        /// </remarks>
        private static readonly Dictionary<string, string> RowIcons = new Dictionary<string, string>
        {
            { "height", "Row_Height_Labeled" },
            { "upperMuscle", "Row_UpperMuscle_Labeled" },
            { "lowerMuscle", "Row_LowerMuscle_Labeled" },
            { "belly", "Row_Belly_Labeled" },
            { "headSize", "Row_HeadSize_Labeled" },
            { "armLength", "Row_ArmLength_Labeled" },
            { "forearmLength", "Row_ForearmLength_Labeled" },
            { "legSeparation", "Row_LegSeparation_Labeled" },
            { "feetSize", "Row_FeetSize_Labeled" }
        };

        /// <summary>
        ///     Every row-icon file present after extraction, keyed by the display name the runtime looks up.
        /// </summary>
        /// <remarks>
        ///     BUILT FROM WHATEVER WAS ACTUALLY STRIPPED, so this does not need editing when the icon set changes. The
        ///     display name is resolved through <see cref="RowIcons" />; an icon that no row maps to is registered
        ///     under its own file name, which keeps it available without inventing a mapping for it.
        /// </remarks>
        private static Dictionary<string, string> RowIconFiles()
        {
            var files = new Dictionary<string, string>();
            if (!Directory.Exists(RowIconDir)) return files;

            foreach (var path in Directory.GetFiles(RowIconDir, "Row_*.png"))
            {
                var sprite = Path.GetFileNameWithoutExtension(path);
                files[DisplayNameFor(sprite)] = sprite;
            }

            return files;
        }

        /// <summary>Directory holding the row icons, one PNG each.</summary>
        private const string RowIconDir = "Assets/02_Shared/Art/UI/CharacterCreator/Icons";

        /// <summary>Sprite asset the row icons are registered in, created on first use.</summary>
        private const string IconSpriteAssetPath = "Assets/02_Shared/Art/UI/CharacterCreator/CreatorIcons.asset";

        /// <summary>
        ///     Puts each row's own icon in front of its label.
        /// </summary>
        /// <remarks>
        ///     INLINE, THROUGH THE LABEL'S OWN RICH TEXT - not as a child Image. The label's column, the slider's start
        ///     and the readout's right edge are all constrained to fractions of the row width, and every one of those
        ///     numbers is measured and asserted by the geometry probe. A sibling Image would have to be added to the
        ///     header's flow, which re-splits that width and moves the very columns the reference check pins down; a
        ///     rich-text tag joins the layout the label already has, where it is measured by the font engine, and
        ///     leaves the columns exactly where they are.
        ///     <para>
        ///         The label is always rebuilt from its display text rather than appended to, so re-running this is
        ///         idempotent and a row that loses its icon cannot keep a stale one.
        ///     </para>
        /// </remarks>
        private static void ApplyRowIcons(Transform content, CharacterAppearanceCatalog catalog)
        {
            if (catalog == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No catalog; row labels left without icons.");
                return;
            }

            foreach (var definition in catalog.dnaControls)
            {
                var header = content.Find(definition.dnaName + "Row/HeaderRow");
                var label = header != null ? header.Find(definition.dnaName + "RowLabel") : null;
                var text = label != null ? label.GetComponent<TMPro.TMP_Text>() : null;
                if (text == null) continue;

                // PLAIN TEXT ONLY. The glyph is a child Image created by the runtime pass, which owns the label
                // content because it rewrites every row on enable - anything written here is replaced on the first
                // frame. Setting the text at all is what makes the PREFAB read correctly outside play mode.
                text.text = definition.displayName;
                text.richText = true;
                text.spriteAsset = null;
            }
        }

        /// <summary>The icon sprite name for a dnaName, or null when that control has no icon of its own.</summary>
        private static string RowIcon(string dnaName)
        {
            if (string.IsNullOrEmpty(dnaName)) return null;

            return RowIcons.TryGetValue(dnaName, out var sprite) ? sprite : null;
        }

        /// <summary>
        ///     Registers the row icons with TextMeshPro so their tags resolve.
        /// </summary>
        /// <remarks>
        ///     A sprite in an atlas can be tagged by name, but these are separate PNGs with no atlas behind them, so
        ///     they are collected into one <c>TMP_SpriteAsset</c> whose glyph table the tags index into.
        ///     <c>UpdateLookupTables</c> and <c>material</c> are the two calls that make a built sprite asset actually
        ///     resolve at runtime; skipping either produces tags that render as literal text.
        /// </remarks>
        private static class SpriteAsset
        {
            /// <summary>Asset path, mirroring the constant above so the nested class reads on its own.</summary>
            private const string AssetPath = IconSpriteAssetPath;

            public static bool IsReady { get; private set; }

            public static void Build()
            {
                var asset = AssetDatabase.LoadAssetAtPath<TMPro.TMP_SpriteAsset>(AssetPath);
                if (asset == null)
                {
                    asset = ScriptableObject.CreateInstance<TMPro.TMP_SpriteAsset>();
                    AssetDatabase.CreateAsset(asset, AssetPath);
                }

                asset.spriteGlyphTable.Clear();
                asset.spriteCharacterTable.Clear();
                RemoveGeneratedChildren(asset);

                // KEYED BY DISPLAY NAME, NOT BY FILE NAME. The runtime builds its tag from the catalog's display name -
                // it has no access to this editor-only mapping, and it should not grow one - so a table keyed
                // "Row_UpperMuscle" answers nothing when asked for "Upper Muscle". The tag is emitted by INDEX, so the
                // glyph's identity lives here and its name only has to be the string the lookup will use.
                var iconFiles = RowIconFiles();
                var names = new List<string>(iconFiles.Keys);
                names.Sort(StringComparer.Ordinal);

                var sheet = BuildAtlas(names, iconFiles);
                if (sheet == null)
                {
                    Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] Could not build the row icon atlas.");
                    return;
                }
                // THE SHEET GOES IN FIRST, because the reference below can only point at it once it is a sub-asset, and
                // a reference to an object Unity does not persist is null again on the next load - which shows up as
                // the icons vanishing after a reimport rather than immediately.
                if (sheet.Texture != null) AssetDatabase.AddObjectToAsset(sheet.Texture, asset);

                for (var i = 0; i < names.Count; i++) Add(asset, sheet, i, names[i], iconFiles[names[i]]);

                // AND THE SHEET REFERENCE IS WHAT THE SPRITE PASS SAMPLES. TextureTables tells TMP which texture a
                // glyph's UVs live in, and it falls back to spriteSheet. Left null - which it is on a sprite asset
                // built from code rather than by the importer - the glyphs render as flat boxes with the metrics, the
                // rects and the material's texture all correct and nothing logged.
                //
                // THE FIELD IS "spriteSheet", NOT "m_SpriteSheet". TMP declares the backing field without the usual
                // serialized prefix, so FindProperty("m_SpriteSheet") returns null and the assignment is skipped in
                // silence - which is exactly how this stayed broken through several rebuilds.
                if (sheet.Texture != null)
                {
                    var so = new SerializedObject(asset);
                    var sheetProperty = so.FindProperty("spriteSheet");
                    if (sheetProperty == null)
                    {
                        Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] TMP_SpriteAsset has no 'spriteSheet' "
                                         + "field; the row icons will render as flat boxes. Field names may have "
                                         + "changed in this TextMeshPro version.");
                    }
                    else
                    {
                        sheetProperty.objectReferenceValue = sheet.Texture;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                asset.UpdateLookupTables();

                // FACE INFO IS NOT OPTIONAL. A sprite asset built from code starts with pointSize 0, and TMP derives
                // its display scale as (pointSize * scale) / faceInfo.pointSize - so a zero divisor is a divide by
                // zero, and the glyphs come out as flat blocks that fill their box. Measured on the broken asset, every
                // glyph had correct metrics, a correct sprite, correct UVs and correct material, and drew as a solid
                // white square, with nothing logged anywhere.
                var face = asset.faceInfo;
                face.pointSize = 36;
                if (face.scale == 0f) face.scale = 1f;
                asset.faceInfo = face;

                // ...and the glyph scale then decides how large an icon draws. The stripped icons are whole buttons
                // around 110px tall, far too tall to sit inside a 22-unit header line, so each is scaled down rather
                // than repacked at a second resolution.
                //
                // A SPRITE GLYPH'S SIZE IS (metrics x glyph.scale) / faceInfo.pointSize, in ems. The metrics are the
                // sprite's pixel size, so the scale that lands a glyph at a target height is
                // target / pixelHeight * pointSize - recording the RATIO alone leaves it at pointSize times too big,
                // which draws one enormous icon per row and pushes the caption out of the row entirely.
                var pointSize = asset.faceInfo.pointSize;
                const float fallbackHeight = 110f;

                for (var i = 0; i < asset.spriteGlyphTable.Count; i++)
                {
                    var glyph = asset.spriteGlyphTable[i];
                    var pixelHeight = glyph.metrics.height > 1f ? glyph.metrics.height : fallbackHeight;
                    glyph.scale = TargetIconHeight / pixelHeight * pointSize;
                    asset.spriteGlyphTable[i] = glyph;

                    var character = asset.spriteCharacterTable[i];
                    character.scale = 1f;
                    asset.spriteCharacterTable[i] = character;
                }

                asset.UpdateLookupTables();

                // ONE TEXTURE, ONE MATERIAL. These icons arrive as separate PNGs, and a sprite asset draws EVERY glyph
                // through a single material and its single main texture. Pointed at one file's texture, the glyphs
                // belonging to the other seven sample a texture that does not contain them - which renders as empty
                // boxes with no error anywhere. They are packed into one sheet first for that reason, not for tidiness.
                if (sheet.Texture != null)
                {
                    asset.material = new Material(Shader.Find("TextMeshPro/Sprite"))
                    {
                        name = "CreatorRowIcons",
                        mainTexture = sheet.Texture
                    };
                    AssetDatabase.AddObjectToAsset(asset.material, asset);
                }

                EditorUtility.SetDirty(asset);
                IsReady = true;
            }

            /// <summary>
            ///     Packs the icons into a single texture and returns one sprite per icon, in the same order.
            /// </summary>
            /// <remarks>
            ///     A plain grid, because these are eight fixed 128x128 icons - a packer would add a dependency and a
            ///     result that changes between runs, and this has to be reproducible for the asset to diff cleanly.
            ///     Cells are padded so bilinear filtering at the edges cannot pull a neighbouring icon's pixels in.
            /// </remarks>
            private static Sheet BuildAtlas(List<string> names, Dictionary<string, string> iconFiles)
            {
                // CELL SIZE COMES FROM THE LARGEST ICON, not a guess. The stripped row icons are whole BUTTONS - icon
                // and caption together - so they are around 110x120 rather than the 128x128 glyph a fixed cell would
                // assume, and a cell that is too small silently crops every one of them.
                var cell = 64;
                var sources = new Texture2D[names.Count];
                for (var i = 0; i < names.Count; i++)
                {
                    sources[i] = LoadIcon(iconFiles[names[i]]);
                    if (sources[i] == null) continue;

                    cell = Mathf.Max(cell, Mathf.Max(sources[i].width, sources[i].height));
                }

                const int padding = 2;
                var columns = Mathf.CeilToInt(Mathf.Sqrt(names.Count));
                var rows = Mathf.CeilToInt((float)names.Count / columns);
                var width = columns * (cell + padding) + padding;
                var height = rows * (cell + padding) + padding;

                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                var clear = new Color[width * height];
                for (var i = 0; i < clear.Length; i++) clear[i] = new Color(0f, 0f, 0f, 0f);
                texture.SetPixels(clear);

                var sprites = new Sprite[names.Count];

                try
                {
                    for (var i = 0; i < names.Count; i++)
                    {
                        var source = sources[i];
                        if (source == null) continue;

                        var x = padding + (i % columns) * (cell + padding);
                        var y = padding + (i / columns) * (cell + padding);
                        var w = Mathf.Min(cell, source.width);
                        var h = Mathf.Min(cell, source.height);
                        texture.SetPixels(x, y, w, h, source.GetPixels(0, 0, w, h));

                        sprites[i] = Sprite.Create(texture, new Rect(x, y, w, h), new Vector2(0.5f, 0.5f),
                            100f, 0, SpriteMeshType.FullRect);
                        sprites[i].name = iconFiles[names[i]];
                    }
                }
                finally
                {
                    for (var i = 0; i < sources.Length; i++)
                        if (sources[i] != null) UnityEngine.Object.DestroyImmediate(sources[i]);
                }

                texture.Apply();
                texture.name = "CreatorRowIconsSheet";

                return new Sheet(texture, sprites, columns, cell, padding);
            }

            /// <summary>
            ///     Loads one stripped icon straight from its file.
            /// </summary>
            /// <remarks>
            ///     READ FROM DISK, NOT THROUGH THE ASSET DATABASE. The extraction writes these PNGs moments earlier in
            ///     the same pipeline run, and an AssetDatabase load at that point can still miss them - it reports
            ///     "No icon at &lt;path&gt;" for a file that is sitting on disk, and the rows then come out with no glyph
            ///     at all. Reading the bytes has no such window.
            /// </remarks>
            private static Texture2D LoadIcon(string fileStem)
            {
                var path = Path.GetFullPath(RowIconDir + "/" + fileStem + ".png");
                try
                {
                    if (!File.Exists(path)) return null;

                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (texture.LoadImage(File.ReadAllBytes(path))) return texture;

                    UnityEngine.Object.DestroyImmediate(texture);
                    return null;
                }
                catch (IOException e)
                {
                    Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] could not read " + path + ": " + e.Message);
                    return null;
                }
            }

            private static Texture2D ReadPixels(Texture2D source)
            {
                var readable = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
                var temporary = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
                try
                {
                    Graphics.Blit(source, temporary);
                    var previous = RenderTexture.active;
                    RenderTexture.active = temporary;
                    readable.ReadPixels(new Rect(0f, 0f, source.width, source.height), 0, 0);
                    readable.Apply();
                    RenderTexture.active = previous;
                }
                finally
                {
                    RenderTexture.ReleaseTemporary(temporary);
                }

                return readable;
            }

            /// <summary>Drops the texture, sprites and material a previous run added, so a rebuild does not stack them.</summary>
            private static void RemoveGeneratedChildren(TMPro.TMP_SpriteAsset asset)
            {
                var path = AssetDatabase.GetAssetPath(asset);
                foreach (var child in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (child == asset) continue;
                    if (child is Texture2D || child is Sprite || child is Material)
                        AssetDatabase.RemoveObjectFromAsset(child);
                }
            }

            public static string Tag(string spriteName)
            {
                if (string.IsNullOrEmpty(spriteName)) return string.Empty;

                var asset = AssetDatabase.LoadAssetAtPath<TMPro.TMP_SpriteAsset>(AssetPath);
                if (asset == null) return string.Empty;

                for (var i = 0; i < asset.spriteCharacterTable.Count; i++)
                    if (asset.spriteCharacterTable[i].name == spriteName)
                        return "<sprite=" + i + "> ";

                return string.Empty;
            }

            private static void Add(TMPro.TMP_SpriteAsset asset, Sheet sheet, int index, string entryName,
                                    string fileStem)
            {
                var sprite = index < sheet.Sprites.Length ? sheet.Sprites[index] : null;
                if (sprite == null) return;

                // The glyph's own name stays the FILE's name, so the sprite can still be traced back to the asset it
                // came from; only the character-table entry - the string a tag resolves against - takes the display
                // name the runtime asks for.
                sprite.name = fileStem;

                var glyph = new TMPro.TMP_SpriteGlyph
                {
                    index = (uint)asset.spriteGlyphTable.Count,
                    sprite = sprite,
                    scale = 1f,
                    metrics = new UnityEngine.TextCore.GlyphMetrics(
                        sprite.rect.width, sprite.rect.height, 0f, sprite.rect.height, sprite.rect.width)
                };
                asset.spriteGlyphTable.Add(glyph);

                var character = new TMPro.TMP_SpriteCharacter((uint)glyph.index, glyph)
                {
                    name = entryName,
                    scale = 1f
                };
                asset.spriteCharacterTable.Add(character);
            }

            /// <summary>The packed sheet, its sprites in source order, and where each one sits.</summary>
            private sealed class Sheet
            {
                public Sheet(Texture2D texture, Sprite[] sprites, int columns, int cell, int padding)
                {
                    Texture = texture;
                    Sprites = sprites;
                    Columns = columns;
                    Cell = cell;
                    Padding = padding;
                }

                public Texture2D Texture { get; }

                public Sprite[] Sprites { get; }

                public int Columns { get; }

                public int Cell { get; }

                public int Padding { get; }
            }
        }

        /// <summary>The catalog display name whose row uses a given icon, which is the name the runtime looks up.</summary>
        private static string DisplayNameFor(string spriteName)
        {
            foreach (var pair in RowIcons)
                if (pair.Value == spriteName)
                    return CatalogDisplayName(pair.Key);

            return spriteName;
        }

        /// <summary>
        ///     The catalog's display text for a dnaName.
        /// </summary>
        /// <remarks>
        ///     Read from the catalog rather than hard-coded, so renaming a control renames its lookup instead of
        ///     silently breaking the icon. Falls back to the dnaName when the catalog has no such control.
        /// </remarks>
        private static string CatalogDisplayName(string dnaName)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<CharacterAppearanceCatalog>(CatalogPath);
            if (catalog != null)
                foreach (var definition in catalog.dnaControls)
                    if (definition.dnaName == dnaName)
                        return definition.displayName;

            return dnaName;
        }

        /// <summary>
        ///     Hands the controller one glyph per row control.
        /// </summary>
        /// <remarks>
        ///     A SERIALIZED REFERENCE, BECAUSE THE RUNTIME CANNOT LOAD IT. The art lives under
        ///     <c>Assets/02_Shared/Art/</c>, which is not a <c>Resources</c> folder, so there is no path the running
        ///     game can use - the same reason <c>optionCatalog</c> is wired this way.
        ///     <para>
        ///         THE LABELLED TILES, NOT THE BARE GLYPHS. Each labelled tile IS the sheet's own row entry - a glyph
        ///         square with the word pill drawn under it - and a body row draws no caption of its own, so the art is
        ///         the label. This remark used to claim the opposite, and that is worth recording rather than quietly
        ///         correcting: the code has preferred the labelled cut for as long as <c>LoadRowGlyph</c> has existed,
        ///         so the comment described a path nothing took, and a reader checking whether the rows and the editor
        ///         agree got the wrong answer from it.
        ///     </para>
        ///     <para>
        ///         Missing bindings are survivable and are listed rather than skipped silently: a row with no glyph
        ///         renders its name, and a warning that names the controls is how a renamed catalog entry is noticed
        ///         instead of quietly losing its icon.
        ///     </para>
        /// </remarks>
        private static void ApplyRowIconAsset(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var catalog = AssetDatabase.LoadAssetAtPath<CharacterAppearanceCatalog>(CatalogPath);
            if (catalog == null || catalog.dnaControls == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No catalog at " + CatalogPath
                                 + "; row icons left unbound.");
                return;
            }

            var bindings = new List<CharacterCreatorRowIcon>();
            var missing = new List<string>();

            foreach (var definition in catalog.dnaControls)
            {
                var sprite = LoadRowGlyph(RowIcon(definition.dnaName));
                if (sprite == null)
                {
                    missing.Add(definition.dnaName);
                    continue;
                }

                bindings.Add(new CharacterCreatorRowIcon { dnaName = definition.dnaName, sprite = sprite });
            }

            if (missing.Count > 0)
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No row glyph for: " + string.Join(", ", missing)
                                 + ". Those rows will draw their name alone.");

            var so = new SerializedObject(controller);
            var prop = so.FindProperty("rowIcons");
            if (prop == null) return;

            prop.arraySize = bindings.Count;
            for (var i = 0; i < bindings.Count; i++)
            {
                var element = prop.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("dnaName").stringValue = bindings[i].dnaName;
                element.FindPropertyRelative("sprite").objectReferenceValue = bindings[i].sprite;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound " + bindings.Count + " row glyphs to the controller.");
        }

        /// <summary>The sprite for a row tile name, or null when it has not been extracted yet.</summary>
        /// <remarks>
        ///     THE LABELLED CUT IS PREFERRED, and the glyph-only one is the fallback. The second sheet draws each row
        ///     as an icon square with its word pill beneath, and the extractor composes the two into one
        ///     <c>_Labeled</c> sprite - which is what the rows are meant to wear now that they have no caption of
        ///     their own. The <c>_Glyph</c> crops still exist for the eight rows the first atlas covered, so a run
        ///     that has not yet cut the second sheet degrades to an iconless-but-working row rather than to nothing.
        /// </remarks>
        private static Sprite LoadRowGlyph(string rowSpriteName)
        {
            if (string.IsNullOrEmpty(rowSpriteName)) return null;

            var labelled = AssetDatabase.LoadAssetAtPath<Sprite>(RowIconDir + "/" + rowSpriteName + ".png");
            if (labelled != null) return labelled;

            return AssetDatabase.LoadAssetAtPath<Sprite>(RowIconDir + "/" + rowSpriteName + "_Glyph.png");
        }

        /// <summary>
        ///     Binds the Skin tab's tone-row glyphs to the controller.
        /// </summary>
        /// <remarks>
        ///     THE SHEET DRAWS THREE TILES IN THIS BAND - skin, hair and beard - AND ONLY TWO ARE BOUND. The beard
        ///     belongs to the Hair tab's own beard control rather than to the Eye Tone row, and labelling that row with
        ///     it to avoid a second binding would be the kind of shortcut that reads as a bug later. That row keeps its
        ///     words, which is the same path an unbound or not-yet-cut glyph takes, so a miss is reported and not
        ///     treated as a fault.
        /// </remarks>
        private static void ApplyToneIcons(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var so = new SerializedObject(controller);
            var bound = Bind(so, "skinToneIcon", "Icon_Skin") + Bind(so, "hairToneIcon", "Icon_Hair");

            if (bound == 0) return;

            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound " + bound + " of 2 tone-row glyphs to the controller.");
        }

        /// <summary>How many portraits the second sheet's block holds.</summary>
        private const int HairOptionIconCount = 16;

        /// <summary>
        ///     Binds the Hair tab's style portraits to the controller.
        /// </summary>
        /// <remarks>
        ///     ORDER IS THE CONTRACT. The picker pairs a portrait with a style by position and wraps when there are more
        ///     styles than pictures, so the list is read in the extractor's own numbering rather than in whatever order
        ///     the folder happens to return - and a gap stops the read. A missing <c>OptionIcon_07</c> means the block
        ///     was re-cut, and carrying on past it would put the wrong face on every style after the gap while looking
        ///     perfectly healthy in the inspector.
        /// </remarks>
        private static void ApplyHairOptionIcons(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var sprites = new List<Sprite>();
            for (var i = 0; i < HairOptionIconCount; i++)
            {
                var name = "OptionIcon_" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                var sprite = CcUiFactory.Icon(name);
                if (sprite == null)
                {
                    Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] " + name + " is missing from the icons folder"
                                     + (i == 0
                                         ? "; the Hair tab will keep its arrows and no picker."
                                         : ", so the hair portraits stop at " + sprites.Count
                                           + " - the picker wraps the ones it has."));
                    break;
                }

                sprites.Add(sprite);
            }

            if (sprites.Count == 0) return;

            var so = new SerializedObject(controller);
            var prop = so.FindProperty("hairOptionIcons");
            if (prop == null) return;

            prop.arraySize = sprites.Count;
            for (var i = 0; i < sprites.Count; i++)
                prop.GetArrayElementAtIndex(i).objectReferenceValue = sprites[i];

            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound " + sprites.Count + " hair option portraits.");
        }

        /// <summary>
        ///     Binds the gender toggle's four tiles to the controller.
        /// </summary>
        /// <remarks>
        ///     THE RUNTIME SWAPS IDLE FOR SELECTED, and cannot load either by path - the art is outside any
        ///     <c>Resources</c> folder, so these have to arrive as serialized references. Without them the toggle
        ///     falls back to painting a flat colour over a solid fill.
        /// </remarks>
        private static void ApplyGenderIcons(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var so = new SerializedObject(controller);
            var bound = 0;

            bound += Bind(so, "genderMaleIdle", "Gender_Male_Default");
            bound += Bind(so, "genderMaleSelected", "Gender_Male_Selected");
            bound += Bind(so, "genderFemaleIdle", "Gender_Female_Default");
            bound += Bind(so, "genderFemaleSelected", "Gender_Female_Selected");

            if (bound == 0) return;

            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound " + bound + " of 4 gender tiles to the controller.");
        }

        /// <summary>Binds one icon sprite name to a controller field, and reports whether it resolved.</summary>
        private static int Bind(SerializedObject so, string field, string spriteName)
        {
            var prop = so.FindProperty(field);
            if (prop == null) return 0;

            var sprite = CcUiFactory.Icon(spriteName);
            if (sprite == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] No icon named " + spriteName + " for " + field + ".");
                return 0;
            }

            prop.objectReferenceValue = sprite;
            return 1;
        }

        /// <summary>
        ///     Binds the scrollbar's track and handle tiles to the controller.
        /// </summary>
        /// <remarks>
        ///     These live in the Panels folder, not Icons - they are wide plates, and <c>Destination</c> sorts by
        ///     prefix - so this loads them from the atlas rather than through <c>CcUiFactory.Icon</c>.
        /// </remarks>
        private static void ApplyScrollbarIcons(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var track = CcUiFactory.Panel("Scrollbar_Track");
            var handle = CcUiFactory.Panel("Scrollbar_Handle");

            if (track == null || handle == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] The scrollbar tiles are missing (track "
                                 + (track != null) + ", handle " + (handle != null)
                                 + "); the bar will be built from flat fills.");
                return;
            }

            var so = new SerializedObject(controller);
            so.FindProperty("scrollbarTrack").objectReferenceValue = track;
            so.FindProperty("scrollbarHandle").objectReferenceValue = handle;
            so.ApplyModifiedPropertiesWithoutUndo();

            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound the scrollbar's track and handle tiles.");
        }

        /// <summary>
        ///     Binds the slider's groove, fill and knob to the controller.
        /// </summary>
        /// <remarks>
        ///     THREE FILES FROM ONE ATLAS TILE. The sheet draws a slider as a single picture - groove, gradient and
        ///     knob together, with the knob at a fixed position - and the extractor cuts it into these three so the
        ///     control can actually move. See <c>CharacterCreatorIconExtractor.SplitSliderTrack</c>.
        ///     <para>
        ///         BOUND HERE RATHER THAN LOADED AT RUNTIME because a player build has no AssetDatabase. Unbound, the
        ///         rows keep the flat fills the factory builds, which is a visible regression rather than a crash - so
        ///         a miss is reported loudly.
        ///     </para>
        /// </remarks>
        private static void ApplySliderIcons(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var groove = CcUiFactory.Panel("Slider_Groove");
            var fill = CcUiFactory.Panel("Slider_Fill");
            var knob = CcUiFactory.Panel("Slider_Handle");

            if (groove == null || fill == null || knob == null)
            {
                Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] The slider tiles are missing (groove "
                                 + (groove != null) + ", fill " + (fill != null) + ", knob " + (knob != null)
                                 + "); the rows will be built from flat fills.");
                return;
            }

            var so = new SerializedObject(controller);
            so.FindProperty("sliderTrack").objectReferenceValue = groove;
            so.FindProperty("sliderFill").objectReferenceValue = fill;
            so.FindProperty("sliderHandle").objectReferenceValue = knob;
            so.ApplyModifiedPropertiesWithoutUndo();

            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound the slider's groove, fill and knob.");
        }

        /// <summary>
        ///     Binds each tab's idle and selected tiles to the controller.
        /// </summary>
        /// <remarks>
        ///     THE RUNTIME SWAPS THE TWO, and can reach neither by path. The sprite names do not follow the tab names -
        ///     the last tab is <c>Presets</c> but its tile is <c>Tab_Preset</c> - so the mapping is written out rather
        ///     than derived, which is the same reason <see cref="RowIcons" /> is a table.
        /// </remarks>
        private static void ApplyTabIcons(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var so = new SerializedObject(controller);
            var prop = so.FindProperty("tabIcons");
            if (prop == null) return;

            prop.arraySize = Categories.Length;
            var bound = 0;

            for (var i = 0; i < Categories.Length; i++)
            {
                var element = prop.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("tabName").stringValue = Categories[i];

                var selected = CcUiFactory.Icon(TabIcons[i]);
                var idle = CcUiFactory.Icon(TabIcons[i] + "_Idle");

                element.FindPropertyRelative("selected").objectReferenceValue = selected;
                element.FindPropertyRelative("idle").objectReferenceValue = idle;

                if (selected != null && idle != null) bound++;
                else Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] Tab " + Categories[i] + " is missing "
                                      + (selected == null ? TabIcons[i] : TabIcons[i] + "_Idle") + ".");
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound " + bound + " of " + Categories.Length
                      + " tab tile pairs to the controller.");
        }

        /// <summary>
        ///     Binds each rail card's unselected and gold tiles to the controller.
        /// </summary>
        /// <remarks>
        ///     FROM THE SECOND SHEET, which draws every category twice - once dark and once gold - so the two live in
        ///     Card_&lt;Category&gt;.png and Card_&lt;Category&gt;_Selected.png rather than as atlas sub-sprites.
        ///     Without them the rail falls back to dimming the unselected cards.
        /// </remarks>
        private static void ApplyCardIcons(Transform root)
        {
            var controller = root.GetComponent<CharacterCreatorCustomizationController>();
            if (controller == null) return;

            var so = new SerializedObject(controller);
            var prop = so.FindProperty("cardIcons");
            if (prop == null) return;

            prop.arraySize = Categories.Length;
            var bound = 0;

            for (var i = 0; i < Categories.Length; i++)
            {
                var element = prop.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("tabName").stringValue = Categories[i];

                var idle = CcUiFactory.Icon("Card_" + Categories[i]);
                var selected = CcUiFactory.Icon("Card_" + Categories[i] + "_Selected");

                element.FindPropertyRelative("idle").objectReferenceValue = idle;
                element.FindPropertyRelative("selected").objectReferenceValue = selected;

                if (idle != null && selected != null) bound++;
                else Debug.LogWarning("[CharacterCreatorUiLayoutBuilder] Category " + Categories[i]
                                      + " is missing its " + (idle == null ? "unselected" : "gold") + " card.");
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[CharacterCreatorUiLayoutBuilder] Bound " + bound + " of " + Categories.Length
                      + " category card pairs to the controller.");
        }

        /// <summary>How tall a row icon should draw, in design units.</summary>
        /// <remarks>
        ///     A row's header line is 22 units and its label is 13pt, so this is the size that reads as an icon beside
        ///     the text rather than as a picture with a caption. The stripped icons are whole buttons around 110px
        ///     tall, so they are scaled down here rather than being repacked at a second resolution - one fewer copy
        ///     of the art to keep in step.
        /// </remarks>
        private const float TargetIconHeight = 14f;

        private static void EnsureIgnoredLayout(RectTransform rt)
        {
            if (rt == null) return;

            var element = rt.GetComponent<LayoutElement>();
            if (element == null) element = rt.gameObject.AddComponent<LayoutElement>();
            element.ignoreLayout = true;
        }

        private static void SetVector(SerializedObject so, string field, Vector2 value)
        {
            var prop = so.FindProperty(field);
            if (prop != null) prop.vector2Value = value;
        }

        private static void SetColor(SerializedObject so, string field, Color value)
        {
            var prop = so.FindProperty(field);
            if (prop != null) prop.colorValue = value;
        }

        // ------------------------------------------------------------------ propagation

        /// <summary>
        ///     Clears stale overrides on the nested panel in the host prefab and in any open scene.
        /// </summary>
        /// <remarks>
        ///     THE CHAIN IS THREE LEVELS DEEP: MainMenu.unity -> MainMenu.prefab -> CharacterCreatorPanel.prefab.
        ///     An override at either outer level wins over the source, so the panel reads back correct while the
        ///     running game ignores every change. This has cost this project real time three separate times on the
        ///     settings page, which is why the pass exists here from the start.
        /// </remarks>
        private static void PropagateToHostPrefabs()
        {
            var root = PrefabUtility.LoadPrefabContents(HostPrefabPath);
            try
            {
                var panel = FindDescendant(root.transform, PanelObjectName);
                if (panel != null && PrefabUtility.IsPartOfPrefabInstance(panel.gameObject))
                {
                    PrefabUtility.RevertPrefabInstance(panel.gameObject, InteractionMode.AutomatedAction);
                    ((RectTransform)panel).localScale = Vector3.one;
                    PrefabUtility.SaveAsPrefabAsset(root, HostPrefabPath);
                    Debug.Log("[CharacterCreatorUiLayoutBuilder] Reverted stale overrides in " + HostPrefabPath);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            RevertSceneOverrides();
        }

        /// <remarks>
        ///     The scene is marked dirty rather than saved: deciding when a scene gets written is not this tool's
        ///     call. This pass only runs when the scene is open - if references come back null at runtime, open
        ///     MainMenu.unity and re-run.
        ///     <para>
        ///         THE PREVIEW'S PLACEMENT IS LIFTED ACROSS THE REVERT. A blanket revert throws away every override,
        ///         and where the character stands is one of them: it is set by eye against the plate, there is no
        ///         prefab value that could stand in for it, and re-running the pipeline used to snap it back to the
        ///         prefab's centred position every single time. The revert is here to drop STALE overrides - values
        ///         left behind by an older layout, which otherwise win over the prefab and make a correct prefab read
        ///         as broken - and this is not one of those. It is carried over by value rather than exempted by name
        ///         inside Unity's override system, so the intent is visible at the point it matters.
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
                    var panel = FindDescendant(go.transform, PanelObjectName);
                    if (panel == null || !PrefabUtility.IsPartOfPrefabInstance(panel.gameObject)) continue;

                    var preview = FindDescendant(panel, PreviewDisplayName) as RectTransform;
                    var placement = new Placement(preview);

                    PrefabUtility.RevertPrefabInstance(panel.gameObject, InteractionMode.AutomatedAction);
                    ((RectTransform)panel).localScale = Vector3.one;
                    placement.Restore(preview);

                    EditorSceneManager.MarkSceneDirty(scene);
                    Debug.Log("[CharacterCreatorUiLayoutBuilder] Reverted stale overrides in scene '" + scene.name
                              + "'" + (placement.HasValue ? ", keeping the preview where it was placed." : "."));
                }
            }
        }

        /// <summary>An anchored rect's placement, so it can be put back after a prefab revert.</summary>
        private readonly struct Placement
        {
            private readonly Vector2 _anchorMin;
            private readonly Vector2 _anchorMax;
            private readonly Vector2 _pivot;
            private readonly Vector2 _anchoredPosition;
            private readonly Vector2 _sizeDelta;

            public Placement(RectTransform rect)
            {
                HasValue = rect != null;

                _anchorMin = rect != null ? rect.anchorMin : Vector2.zero;
                _anchorMax = rect != null ? rect.anchorMax : Vector2.zero;
                _pivot = rect != null ? rect.pivot : Vector2.zero;
                _anchoredPosition = rect != null ? rect.anchoredPosition : Vector2.zero;
                _sizeDelta = rect != null ? rect.sizeDelta : Vector2.zero;
            }

            public bool HasValue { get; }

            public void Restore(RectTransform rect)
            {
                if (!HasValue || rect == null) return;

                rect.anchorMin = _anchorMin;
                rect.anchorMax = _anchorMax;
                rect.pivot = _pivot;
                rect.anchoredPosition = _anchoredPosition;
                rect.sizeDelta = _sizeDelta;
            }
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                    return t;

            return null;
        }
    }
}
