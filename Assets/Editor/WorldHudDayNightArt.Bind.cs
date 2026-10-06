using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Binds a day/night plate behind the clock, and insets the clock's text into the plate's own text area.
    /// </summary>
    /// <remarks>
    ///     THE TEXT CANNOT MOVE TO A CHILD, WHICH IS WHAT MAKES THIS AWKWARD. The runtime's
    ///     <c>EnsureBottomDayTimeLayout</c> finds the label with a <c>GetComponent&lt;TextMeshProUGUI&gt;</c> on this
    ///     very node and rewrites its rect every time the bar lays out, so the text has to stay on the same
    ///     GameObject as the plate's Image and can only be inset FROM INSIDE - which TMP's margin does.
    /// </remarks>
    public static partial class WorldHudDayNightArt
    {
        private const string ReadoutName = "DayTimeBottomRight";

        /// <summary>
        ///     The plate's own node, and it MUST be a sibling rather than a component on the readout.
        /// </summary>
        /// <remarks>
        ///     A GAMEOBJECT MAY HOST ONLY ONE GRAPHIC. The readout's is its label, so adding an Image there is
        ///     refused outright - "Can't add 'Image' to DayTimeBottomRight because a 'TextMeshProUGUI' is already
        ///     added to the game object" - which is how the first cut of this failed. The plate therefore sits
        ///     immediately BEFORE the readout, and uGUI's sibling order draws it behind.
        /// </remarks>
        private const string PlateName = "DayTimePlate";

        /// <summary>Where the plate's text area starts and ends, as a fraction of its width.</summary>
        /// <remarks>
        ///     MEASURED OFF THE ART, not guessed, and these two numbers are the whole of "the text must fit with the
        ///     artwork". The plate is 880x161; its divider is a solid 86-px line at x=254 (28.9%), and the right rim
        ///     begins around x=820 (93.2%). So the face the text may use runs from about 33% to 93% of the width, and
        ///     the margins below land the text exactly there.
        /// </remarks>
        private const float TextLeftFraction = 0.33f;

        private const float TextRightFraction = 0.93f;

        /// <summary>
        ///     Vertical margins, deliberately UNEQUAL so the text sits below the plate's centre line.
        /// </summary>
        /// <remarks>
        ///     THE LABEL IS VERTICALLY CENTRED, so it centres between these two, and shifting it down means growing
        ///     the top margin and shrinking the bottom one - by twice as much as the shift wanted, because the
        ///     midpoint only moves half of whatever the difference becomes. Unequal margins read as a mistake, so
        ///     this is why they are not the same number.
        /// </remarks>
        private const float TextTopMargin = 9f;

        private const float TextBottomMargin = 3f;

        /// <summary>How much wider than its own art the plate is drawn, to give the clock's text room.</summary>
        /// <remarks>
        ///     THE ONLY DELIBERATE STRETCH IN THIS HUD. Everywhere else the drawn width follows the art's aspect so
        ///     nothing distorts; here the plate is lengthened past it, which is written into the prefab as
        ///     <c>dayTimePlateAspect</c> so the runtime draws the same shape. The sun icon stretches with the plate,
        ///     so this is the dial that trades the icon's proportions for the text's legibility - raise it and the
        ///     clock gains room while the icon grows wider.
        /// </remarks>
        private const float PlateStretch = 1.2f;

        [MenuItem("Tools/World/HUD — Bind Day/Night Plate", priority = -493)]
        public static void BindFromMenu()
        {
            var report = Bind(out var ok);
            if (ok) Debug.Log("[WorldHudDayNightArt] " + report);
            else Debug.LogError("[WorldHudDayNightArt] " + report);
        }

        /// <summary>MCP entry point, queued: it loads, edits and re-saves the 2.8 MB prefab.</summary>
        public static string QueueBind()
        {
            return EditorJobQueue.TryBegin(
                "hud-day-night-art-bind",
                () =>
                {
                    var report = Bind(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("day/night plate binding or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Bind(out bool ok)
        {
            ok = false;

            var plate = Sprite(DefaultPlate);
            if (plate == null)
                return "no sub-sprite named '" + DefaultPlate + "' on " + SheetPath
                       + " - run Tools > World > HUD - Slice Day/Night Plates first.";

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var bottomBar = prefabRoot.transform.Find("BottomBar");
                if (bottomBar == null) return "no BottomBar in " + WorldHudPrefabAsset.Path;

                var readout = bottomBar.Find(ReadoutName) as RectTransform;
                if (readout == null) return "no BottomBar/" + ReadoutName + " in " + WorldHudPrefabAsset.Path;

                if (!TrySetDrawnAspect(prefabRoot, DrawnAspect(plate), out var aspectError)) return aspectError;

                // The readout is resized FIRST so the plate copies the stretched rect rather than the old one.
                var height = readout.sizeDelta.y;
                var width = height * DrawnAspect(plate);
                readout.sizeDelta = new Vector2(width, height);

                var plateNode = EnsurePlateNode(bottomBar, readout);
                var image = plateNode.GetComponent<Image>();
                image.sprite = plate;
                image.type = Image.Type.Simple;
                image.preserveAspect = false;
                image.color = Color.white;
                // The clock is read, never clicked, and a plate over the bar's corner would otherwise swallow clicks
                // meant for whatever sits behind it.
                image.raycastTarget = false;

                var label = readout.GetComponent<TextMeshProUGUI>();
                if (label == null) return ReadoutName + " has no TextMeshProUGUI to inset";

                label.margin = TextMargin(DrawnAspect(plate), height);
                // AUTOSIZING IS WHAT ACTUALLY GUARANTEES THE FIT. The margin puts the text in the plate's empty
                // area; autosizing then shrinks it until it also fits there, whatever the clock reads.
                label.enableAutoSizing = true;
                label.fontSizeMin = 12f;
                label.fontSizeMax = 22f;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.overflowMode = TextOverflowModes.Truncate;

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                return "bound '" + plate.name + "' behind " + ReadoutName + "\n" + Verify(out ok);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Finds or builds the plate node, pinned to the readout's rect and placed immediately before it.
        /// </summary>
        /// <remarks>
        ///     THE SIBLING INDEX IS THE LAYERING. uGUI draws siblings in order, so the plate has to sit BEFORE the
        ///     readout; anywhere later and it would paint over the clock it exists to frame. The rect is copied from
        ///     the readout so the two stay registered until the runtime re-applies both.
        ///     <para>
        ///         THE MOVE IS CONDITIONAL, AND THAT IS NOT AN OPTIMISATION. Setting the index unconditionally works
        ///         on a first run and BREAKS ON EVERY RE-RUN: once the plate already sits at index-1, moving it to
        ///         the readout's own index pushes the readout back one place, and the two swap. The plate then covers
        ///         the clock, which reads as a missing readout rather than as a layering mistake - and running the
        ///         tool twice is the normal case, so this had to be idempotent.
        ///     </para>
        /// </remarks>
        private static RectTransform EnsurePlateNode(Transform bottomBar, RectTransform readout)
        {
            var plateNode = bottomBar.Find(PlateName) as RectTransform;
            if (plateNode == null)
            {
                var created = new GameObject(PlateName, typeof(RectTransform), typeof(Image));
                plateNode = (RectTransform)created.transform;
                plateNode.SetParent(bottomBar, false);
            }

            plateNode.anchorMin = readout.anchorMin;
            plateNode.anchorMax = readout.anchorMax;
            plateNode.pivot = readout.pivot;
            plateNode.anchoredPosition = readout.anchoredPosition;
            plateNode.sizeDelta = readout.sizeDelta;

            var readoutIndex = readout.GetSiblingIndex();
            if (plateNode.GetSiblingIndex() != readoutIndex - 1)
                plateNode.SetSiblingIndex(Mathf.Max(0, readoutIndex));

            return plateNode;
        }

        /// <summary>Reads the drawn aspect back off the prefab, falling back to the art's own when it is unset.</summary>
        private static float ReadDrawnAspect(GameObject prefabRoot, float spriteAspect)
        {
            var controller = prefabRoot.GetComponentInChildren<WorldHUDController>(true);
            if (controller == null) return spriteAspect;

            var property = new SerializedObject(controller).FindProperty("dayTimePlateAspect");
            if (property == null || property.floatValue <= 0f) return spriteAspect;

            return property.floatValue;
        }

        /// <summary>The aspect the plate is DRAWN at: its own, times the deliberate stretch.</summary>
        private static float DrawnAspect(Sprite plate)
        {
            return plate.rect.width / plate.rect.height * PlateStretch;
        }

        /// <summary>
        ///     Writes the drawn aspect into the prefab, because the RUNTIME owns this node's width.
        /// </summary>
        /// <remarks>
        ///     The runtime derives the readout's width from the plate every time the bar lays out, so a stretch that
        ///     lived only in this tool would be undone on the first frame of play - and set from two places it would
        ///     disagree with itself. The prefab's field is the single owner; this only seeds it.
        /// </remarks>
        private static bool TrySetDrawnAspect(GameObject prefabRoot, float aspect, out string error)
        {
            error = null;

            var controller = prefabRoot.GetComponentInChildren<WorldHUDController>(true);
            if (controller == null)
            {
                error = "no WorldHUDController in " + WorldHudPrefabAsset.Path;
                return false;
            }

            var so = new SerializedObject(controller);
            var property = so.FindProperty("dayTimePlateAspect");
            if (property == null)
            {
                error = "WorldHUDController has no dayTimePlateAspect field - has it been renamed?";
                return false;
            }

            property.floatValue = aspect;
            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        /// <summary>
        ///     The TMP margin that lands the text on the plate's face.
        /// </summary>
        /// <remarks>
        ///     IN CANVAS UNITS OF THE RECT, NOT OF THE SPRITE - which is the trap here. The plate is 880 px wide in
        ///     the sheet, but the readout is only about 210 units across, so a margin derived from the sprite's own
        ///     pixel width would push the text clean off the right-hand edge of its own label.
        /// </remarks>
        private static Vector4 TextMargin(float drawnAspect, float rectHeight)
        {
            var rectWidth = rectHeight * drawnAspect;

            return new Vector4(rectWidth * TextLeftFraction, TextTopMargin,
                rectWidth * (1f - TextRightFraction), TextBottomMargin);
        }

        /// <summary>Re-reads the saved prefab and reports the plate, its layering, and the width the text may use.</summary>
        private static string Verify(out bool ok)
        {
            ok = false;
            var builder = new StringBuilder();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            if (asset == null) return "verify: prefab not found after save";

            var bottomBar = asset.transform.Find("BottomBar");
            if (bottomBar == null) return "verify: no BottomBar after save";

            var readout = bottomBar.Find(ReadoutName) as RectTransform;
            var plateNode = bottomBar.Find(PlateName) as RectTransform;

            var problems = 0;

            if (readout == null)
            {
                builder.AppendLine("verify FAIL: no " + ReadoutName);
                problems++;
            }

            if (plateNode == null)
            {
                builder.AppendLine("verify FAIL: no " + PlateName + " behind the clock");
                problems++;
            }

            var image = plateNode != null ? plateNode.GetComponent<Image>() : null;
            if (plateNode != null && (image == null || image.sprite == null))
            {
                builder.AppendLine("verify FAIL: " + PlateName + " has no plate sprite");
                problems++;
            }

            if (plateNode != null && readout != null && plateNode.GetSiblingIndex() != readout.GetSiblingIndex() - 1)
            {
                builder.AppendLine("  " + PlateName + " is not immediately before " + ReadoutName
                                   + ", so uGUI will draw it over the clock instead of behind it");
                problems++;
            }

            var label = readout != null ? readout.GetComponent<TextMeshProUGUI>() : null;
            if (label == null)
            {
                builder.AppendLine("verify FAIL: " + ReadoutName + " has no label");
                builder.AppendLine("verify result: " + problems + " problem(s)");
                return builder.ToString().TrimEnd();
            }

            if (image != null && image.sprite != null && readout != null)
            {
                var spriteAspect = image.sprite.rect.width / image.sprite.rect.height;
                var drawn = ReadDrawnAspect(asset, spriteAspect);
                var rectWidth = readout.sizeDelta.y * drawn;
                var usable = rectWidth * (TextRightFraction - TextLeftFraction);

                builder.AppendLine("verify plate: '" + image.sprite.name + "' " + (int)image.sprite.rect.width + "x"
                                   + (int)image.sprite.rect.height + "  art aspect " + spriteAspect.ToString("0.00")
                                   + " drawn at " + drawn.ToString("0.00")
                                   + "  sibling " + plateNode.GetSiblingIndex() + " of " + bottomBar.childCount);
                builder.AppendLine(string.Format(
                    "verify text : inset {0:0} left / {1:0} right of {2:0}, usable width {3:0} units",
                    label.margin.x, label.margin.z, rectWidth, usable));
            }

            if (!label.enableAutoSizing)
            {
                builder.AppendLine("  the label is not autosizing, so a longer clock reading would overflow the plate");
                problems++;
            }

            ok = problems == 0;
            builder.AppendLine("verify result: " + (ok ? "OK" : problems + " problem(s)"));
            return builder.ToString().TrimEnd();
        }
    }
}
