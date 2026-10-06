using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>
    ///     Binds a sliced sheet's art onto a row of buttons: one sprite each, one lit overlay each, and a size for
    ///     each taken from the art it carries.
    /// </summary>
    /// <remarks>
    ///     THE WIDTH COMES FROM THE SPRITE, NOT FROM A TABLE, and that is the reason this exists. The tab row used
    ///     to be sized by eight fixed widths in one file and labelled in another with nothing comparing the two:
    ///     the widths summed to 1600 px inside a 1382 px region, the row overflowed, and the pause button painted
    ///     over "F8 FACTIONS". A later sheet was drawn portrait for a landscape row, and again nothing compared the
    ///     art's shape against the slot's. Measuring the sprite retires the first class of drift; the slicer's
    ///     proportion report covers the second.
    ///     <para>
    ///         ONE IMPLEMENTATION FOR EVERY ROW, because the tab row and the speed group want exactly the same
    ///         thing done to them - the differences are the spec's, not the code's. What they do NOT share is how
    ///         much room they get, and that is the bar patch's problem, not this file's.
    ///     </para>
    /// </remarks>
    public static class WorldHudPrefabButtonArtBinder
    {
        /// <summary>
        ///     Binds a sheet's art onto every button in a row, and sizes each from its own sprite.
        /// </summary>
        /// <remarks>
        ///     VALIDATES BEFORE IT WRITES. Every sprite the row needs is resolved first, so a sheet that has not been
        ///     sliced fails without having half-edited the prefab - the caller discards the in-memory tree either
        ///     way, but a partial write that reported success would be worse than a clean refusal.
        /// </remarks>
        public static bool TryApply(UiSheetSpec spec, Transform rowRoot, out string report, out string error)
        {
            report = string.Empty;
            error = null;

            if (!TryMeasureButtonWidth(spec, out var width, out error)) return false;

            var notes = new StringBuilder();
            for (var column = 0; column < spec.Columns.Length; column++)
            {
                var button = rowRoot.Find(spec.Name(column));
                if (button == null)
                {
                    error = "missing button node '" + spec.Name(column) + "' under " + rowRoot.name;
                    return false;
                }

                ApplyButton(spec, button, column, width, notes);
            }

            report = rowRoot.name + ": " + spec.Columns.Length + " buttons at " + width.ToString("0") + "x"
                     + spec.SlotHeight.ToString("0") + " (width from the art's own aspect)";
            if (notes.Length > 0) report += "\n" + notes.ToString().TrimEnd();

            return true;
        }

        /// <summary>
        ///     The width every button takes: the mean aspect of the resting tiles, at the row's fixed height.
        /// </summary>
        /// <remarks>
        ///     MEAN, NOT ONE TILE. The slicer tightens each tile to its own ink, so a sheet's rects differ by a few
        ///     pixels - the tabs run 208..213 wide, the pause buttons 508..522. Picking one would make the whole row
        ///     inherit that tile's ragged edge, and rounding differently per button would make them visibly uneven;
        ///     the mean gives every button the same size and leaves the variation inside the sprite, where it is.
        /// </remarks>
        public static bool TryMeasureButtonWidth(UiSheetSpec spec, out float width, out string error)
        {
            width = 0f;
            error = null;

            var aspect = spec.MeanRestingAspect();
            if (aspect <= 0f)
            {
                error = "no resting tiles published on " + spec.SheetPath + " - run the slice for it first.";
                return false;
            }

            width = spec.SlotHeight * aspect;
            return true;
        }

        /// <summary>Binds one button: its resting art, its lit overlay, its size, and the label it no longer needs.</summary>
        private static void ApplyButton(UiSheetSpec spec, Transform button, int column, float width, StringBuilder notes)
        {
            var lit = spec.Sprite(spec.SelectedName(column));
            if (lit == null) notes.AppendLine("  no lit sub-sprite '" + spec.SelectedName(column) + "'");

            ApplySize(spec, button, width, notes);

            var image = button.GetComponent<Image>();
            if (image != null) ApplySprite(image, spec.Sprite(spec.Name(column)), true);

            // THE LABEL IS RETIRED, NOT HIDDEN, and it goes BEFORE the overlay is added so the overlay ends up last
            // and therefore painted on top. The label's text is baked into the art now; a disabled copy would keep
            // a stale string in the prefab that disagrees with the picture beside it.
            var label = button.Find("Label");
            if (label != null) Object.DestroyImmediate(label.gameObject);

            ApplySelectedOverlay(spec, button, lit);
        }

        /// <summary>Sizes a button, with no flex in either axis.</summary>
        /// <remarks>
        ///     NO FLEX, EITHER AXIS. The art carries the label, so widths no longer differ by text length and there
        ///     is nothing for slack to even out - and a button that grew with the window would stretch its own baked
        ///     lettering out of proportion, which is the exact failure this whole exercise is undoing.
        /// </remarks>
        private static void ApplySize(UiSheetSpec spec, Transform button, float width, StringBuilder notes)
        {
            var element = button.GetComponent<LayoutElement>();
            if (element == null)
            {
                element = button.gameObject.AddComponent<LayoutElement>();
                notes.AppendLine("  added a LayoutElement to " + button.name);
            }

            element.minWidth = width;
            element.preferredWidth = width;
            element.flexibleWidth = 0f;
            element.minHeight = spec.SlotHeight;
            element.preferredHeight = spec.SlotHeight;
            element.flexibleHeight = 0f;
        }

        /// <summary>Puts a sprite on an image, WHITE, so nothing tints the art on its way to the screen.</summary>
        /// <remarks>
        ///     The colour matters more than it looks. Both rows used to signal the live control by TINTING its Image
        ///     - the tabs green, and the speed buttons the same green - which read fine over a flat fill and would
        ///     have multiplied every sprite into mud. White here, and the state is the overlay instead.
        /// </remarks>
        private static void ApplySprite(Image image, Sprite sprite, bool raycast)
        {
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = raycast;
        }

        /// <summary>Finds or builds the lit-state overlay: stretched to the button, and off in the prefab.</summary>
        private static void ApplySelectedOverlay(UiSheetSpec spec, Transform button, Sprite lit)
        {
            var overlay = button.Find(spec.SelectedOverlayName) as RectTransform;
            if (overlay == null)
            {
                var created = new GameObject(spec.SelectedOverlayName, typeof(RectTransform));
                overlay = (RectTransform)created.transform;
                overlay.SetParent(button, false);
            }

            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.pivot = new Vector2(0.5f, 0.5f);
            overlay.anchoredPosition = Vector2.zero;
            overlay.sizeDelta = Vector2.zero;
            overlay.SetAsLastSibling();

            var image = overlay.GetComponent<Image>();
            if (image == null) image = overlay.gameObject.AddComponent<Image>();
            // NOT A RAYCAST TARGET: the button's own Image is the clickable area, and an overlay that also took
            // raycasts would sit between the pointer and it to no purpose.
            ApplySprite(image, lit, false);

            overlay.gameObject.SetActive(false);
        }

        // ── Verification ──────────────────────────────────────────────────────

        /// <summary>
        ///     Re-reads every button from the SAVED prefab and returns the number of things wrong with it.
        /// </summary>
        /// <remarks>
        ///     Compares against the asset rather than the tree that was just edited, because a save that quietly
        ///     dropped a sprite reference is exactly the failure this exists to catch - and it is silent otherwise,
        ///     since a button with no art still renders as a flat rectangle and still clicks.
        /// </remarks>
        public static int Verify(UiSheetSpec spec, Transform rowRoot, StringBuilder builder)
        {
            var problems = 0;
            var widths = new List<float>(spec.Columns.Length);

            for (var column = 0; column < spec.Columns.Length; column++)
            {
                var name = spec.Name(column);
                var button = rowRoot.Find(name);
                if (button == null)
                {
                    builder.AppendLine("  MISSING   " + name);
                    problems++;
                    continue;
                }

                var faults = Faults(spec, button, column, out var width);
                widths.Add(width);
                problems += faults.Count;

                builder.AppendLine(string.Format("  {0,-26} w {1,5:0.0}  {2}", name, width,
                    faults.Count == 0 ? "ok" : string.Join("; ", faults)));
            }

            problems += VerifyUniformWidth(widths, builder);
            return problems;
        }

        /// <summary>Everything wrong with one button, as readable phrases.</summary>
        private static List<string> Faults(UiSheetSpec spec, Transform button, int column, out float width)
        {
            var faults = new List<string>();
            var name = spec.Name(column);

            var element = button.GetComponent<LayoutElement>();
            width = element != null ? element.minWidth : 0f;
            if (element == null) faults.Add("no LayoutElement, so it is not in the row budget");
            else if (element.flexibleWidth > 0f) faults.Add("flexibleWidth is not 0, so its art would stretch");

            var image = button.GetComponent<Image>();
            if (image == null) faults.Add("no Image");
            else if (image.sprite == null) faults.Add("no art");
            else if (image.sprite.name != name) faults.Add("shows '" + image.sprite.name + "', expected '" + name + "'");

            var overlay = button.Find(spec.SelectedOverlayName);
            if (overlay == null) faults.Add("no '" + spec.SelectedOverlayName + "' overlay");
            else VerifyOverlay(spec, overlay, column, faults);

            var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null) faults.Add("still carries a TMP label ('" + label.text + "')");

            return faults;
        }

        private static void VerifyOverlay(UiSheetSpec spec, Transform overlay, int column, List<string> faults)
        {
            if (overlay.gameObject.activeSelf) faults.Add("its lit overlay is ON in the prefab");

            var expected = spec.SelectedName(column);
            var image = overlay.GetComponent<Image>();
            if (image == null) faults.Add("the overlay has no Image");
            else if (image.sprite == null) faults.Add("the overlay has no art");
            else if (image.sprite.name != expected) faults.Add("the overlay shows '" + image.sprite.name + "'");
            else if (image.raycastTarget) faults.Add("the overlay takes raycasts, so it shadows the button");
        }

        /// <summary>
        ///     Every button in the row must be the same width, or the row reads as ragged.
        /// </summary>
        /// <remarks>
        ///     The mean width is applied to all of them, so a spread here means one was missed or edited by hand -
        ///     and a few pixels between neighbouring buttons is the kind of thing that is hard to name and easy to
        ///     see.
        /// </remarks>
        private static int VerifyUniformWidth(List<float> widths, StringBuilder builder)
        {
            if (widths.Count < 2) return 0;

            var min = widths[0];
            var max = widths[0];
            foreach (var width in widths)
            {
                if (width < min) min = width;
                if (width > max) max = width;
            }

            if (max - min <= 0.01f) return 0;

            builder.AppendLine("  widths are not uniform: " + min.ToString("0.0") + ".." + max.ToString("0.0"));
            return 1;
        }
    }
}
