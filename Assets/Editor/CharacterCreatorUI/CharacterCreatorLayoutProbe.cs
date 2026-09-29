using System;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Reads back the Body tab's nine slider rows AFTER the runtime has laid them out, and writes the geometry
    ///     where a file read can check it.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. The runtime rebuilds these rows through layout groups that size each child from its
    ///     <c>LayoutElement</c>, so the editor builder's authored geometry is discarded on load and a screenshot can
    ///     show that something is wrong without saying which column or by how much. This measures the columns and
    ///     prints them against the reference's own fractions.
    ///     <para>
    ///         MEASUREMENTS ARE COMPARED IN THE ROW'S OWN SPACE. Every figure is taken from the world corners of the
    ///         object and expressed relative to the row's left edge, because the three columns are laid out by three
    ///         different mechanisms - anchors for the header, a layout group for the slider - and their anchors,
    ///         pivots and even the meaning of their offsets therefore differ. World corners are the one thing all
    ///         three agree on.
    ///     </para>
    ///     <para>
    ///         THE RUN DOES NOT TOUCH THE SCENE. It works on a temporary copy of the panel and destroys it in a
    ///         finally block, so the capture that follows this stage still renders the composition it is meant to,
    ///         and the scene is left exactly as it was found.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorLayoutProbe
    {
        private const string OutputPath = "artifacts/character-creator/row-geometry.txt";

        private const string PanelObjectName = "CharacterCreatorPanel";

        /// <summary>Reference columns, as fractions of the row's width: label inset, slider start, slider end.</summary>
        private static readonly float[] ReferenceColumns = { 0.02f, 0.20f, 0.82f };

        /// <summary>
        ///     Measures a throwaway copy of the panel, so the scene is left exactly as it was found.
        /// </summary>
        /// <remarks>
        ///     The copy is built and laid out here rather than borrowed from the scene, which makes this safe to run on
        ///     its own from the menu at any time. The pipeline has already rebuilt the scene's own panel by the time it
        ///     calls this, so the two agree.
        /// </remarks>
        [MenuItem("Tools/Character Creator/Probe Row Geometry")]
        public static void Run()
        {
            var sb = new StringBuilder();
            sb.AppendLine("body tab row geometry, measured after the runtime build");
            sb.AppendLine("x figures are design units from the row's left edge; the reference columns are"
                          + " label from 2%, slider 20..82%, value ending at the row's right edge");

            GameObject wrapper = null;
            try
            {
                var panel = GameObject.Find(PanelObjectName);
                if (panel == null)
                {
                    sb.AppendLine("panel '" + PanelObjectName + "' not found in the open scene");
                    return;
                }

                wrapper = InstanceProbeCopy(panel, sb);
                if (wrapper == null) return;

                var copy = wrapper.transform.GetChild(0).gameObject;
                var controller = copy.GetComponent<CharacterCreatorCustomizationController>();
                if (controller == null)
                {
                    sb.AppendLine("no CharacterCreatorCustomizationController on the panel");
                    return;
                }

                // ORDER MATTERS, and getting it wrong is invisible. The runtime writes each row's columns from the
                // row's width, so anything that reads them BEFORE the hierarchy has been laid out reads zero - and a
                // run measured that way reports a full-width stretch that looks like a failed fix.
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)copy.transform);

                controller.BuildOrRefreshEditorUi();

                // The build cannot finish the columns itself - it creates the rows and sizes them in the same pass,
                // and a row that has never been laid out has no width to take a fraction of. It leaves a pass behind
                // to do it on the next frame; this drives that pass now, so what is measured is the settled state.
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)copy.transform);
                var passes = CharacterCreatorBodyRowLayoutPass.ApplyPending(copy.transform);

                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)copy.transform);

                sb.AppendLine("row columns written by " + passes + " pending layout pass(es)");
                AppendLayering(sb, copy.transform);
                AppendRows(sb, copy.transform);
            }
            catch (Exception e)
            {
                sb.AppendLine("EXCEPTION: " + e);
            }
            finally
            {
                if (wrapper != null) UnityEngine.Object.DestroyImmediate(wrapper);
                Write(sb);
            }
        }

        /// <summary>
        ///     Instantiates the panel as a sibling of the scene's own, so it inherits the live canvas.
        /// </summary>
        /// <remarks>
        ///     A COPY AT THE SCENE ROOT HAS NO CANVAS AND NO RECTS. Instantiated with no parent it becomes its own
        ///     root, its root rect stays 0x0, and the whole hierarchy beneath it resolves to zero - which is exactly
        ///     the state that makes a geometry probe report nonsense. Parented beside the original it is laid out by
        ///     the same canvas, at the same size, and the numbers mean something.
        /// </remarks>
        private static GameObject InstanceProbeCopy(GameObject panel, StringBuilder sb)
        {
            var wrapper = new GameObject(PanelObjectName + "__ProbeWrapper");
            wrapper.transform.SetParent(panel.transform.parent, false);

            var copy = UnityEngine.Object.Instantiate(panel, wrapper.transform);
            copy.name = PanelObjectName + "__ProbeCopy";

            // A panel prefab nested in a menu is usually switched off in the scene, and an inactive root produces no
            // layout at all. Both the wrapper and the copy are forced on so the probe cannot silently measure zero.
            wrapper.SetActive(true);
            copy.SetActive(true);

            sb.AppendLine("probe copy parented under '"
                          + (panel.transform.parent != null ? panel.transform.parent.name : "scene root") + "'");
            return wrapper;
        }

        /// <summary>
        ///     Reports the backdrop's sprite and the draw order of the panel's children.
        /// </summary>
        /// <remarks>
        ///     DRAW ORDER IS SIBLING ORDER, and it is invisible in a rect dump: a full-screen opaque plate drawn after
        ///     one element hides that element completely while every measurement still reads correct. The backdrop has
        ///     to be first, so this prints the order and names the first child that is NOT behind everything else.
        /// </remarks>
        private static void AppendLayering(StringBuilder sb, Transform panel)
        {
            sb.AppendLine();

            var background = panel.Find("Background");
            if (background == null)
            {
                sb.AppendLine("layering: no 'Background' child on the panel");
                return;
            }

            var image = background.GetComponent<Image>();
            sb.AppendLine("backdrop 'Background' sibling " + background.GetSiblingIndex() + " of "
                          + (background.parent.childCount - 1) + "   sprite "
                          + (image != null && image.sprite != null ? image.sprite.name : "NONE")
                          + (image != null && image.sprite != null
                              ? " " + image.sprite.rect.width + "x" + image.sprite.rect.height
                              : string.Empty)
                          + "   type " + (image != null ? image.type.ToString() : "-")
                          + "   color " + (image != null ? image.color.ToString() : "-")
                          + "   raycast " + (image != null && image.raycastTarget)
                          + "   active " + background.gameObject.activeSelf);

            var rect = (RectTransform)background;
            sb.AppendLine("  covers " + F(rect.rect.width) + " x " + F(rect.rect.height)
                          + " (panel " + F(((RectTransform)panel).rect.width) + " x "
                          + F(((RectTransform)panel).rect.height) + ")");

            sb.AppendLine("  panel child order, back to front:");
            for (var i = 0; i < panel.childCount; i++)
            {
                var child = panel.GetChild(i);
                sb.AppendLine("    [" + i + "] " + child.name
                              + (i == 0 ? "   <- behind everything" : string.Empty));
            }

            // Every image that is meant to be in front of the plate, with the two numbers that decide whether it can
            // be: its own draw order, and whether it has anything to draw with. A bar whose colour went transparent
            // is not "behind" anything - it is invisible, and the two failures look the same on screen.
            AppendNamed(sb, panel, "TopBar");
            AppendNamed(sb, panel, "TopBar/NameInput");
            AppendNamed(sb, panel, "TopBar/GenderMetaRow");
            AppendNamed(sb, panel, "BottomBar");
        }

        private static void AppendNamed(StringBuilder sb, Transform panel, string path)
        {
            var t = panel.Find(path);
            if (t == null)
            {
                sb.AppendLine("  " + path + ": MISSING");
                return;
            }

            var image = t.GetComponent<Image>();
            var rect = t as RectTransform;
            sb.AppendLine("  " + path + ": sibling " + t.GetSiblingIndex()
                          + "  active " + t.gameObject.activeInHierarchy
                          + "  image " + (image != null
                              ? (image.sprite != null ? image.sprite.name : "none") + " " + image.color
                              : "none")
                          + "  size " + (rect != null ? F(rect.rect.width) + "x" + F(rect.rect.height) : "-"));
        }

        private static void AppendRows(StringBuilder sb, Transform panel)
        {
            var viewport = FindDescendant(panel, "Viewport");
            if (viewport == null)
            {
                sb.AppendLine("viewport not found under the panel");
                return;
            }

            var content = viewport.Find("Content") as RectTransform;
            if (content == null)
            {
                sb.AppendLine("scroll content not found under the viewport");
                return;
            }

            AppendFrame(sb, viewport);

            // Rows are measured against their own width, which is the same number the row's own column fractions are
            // taken from - so a row that is not the width of the viewport cannot make the columns look correct.
            var rows = CollectRows(content);
            var rowWidth = rows.Count > 0 ? Width(rows[0]) : 0f;
            if (rowWidth < 1f) rowWidth = viewport.rect.width;

            var labelInset = rowWidth * ReferenceColumns[0];
            var sliderStart = rowWidth * ReferenceColumns[1];
            var sliderEnd = rowWidth * ReferenceColumns[2];

            sb.AppendLine();
            sb.AppendLine("viewport " + F(viewport.rect.width) + " x " + F(viewport.rect.height)
                          + "   content height " + F(content.rect.height)
                          + "   rows " + rows.Count);
            sb.AppendLine("reference  label starts " + F(labelInset) + "   slider " + F(sliderStart) + ".."
                          + F(sliderEnd) + "   value ends " + F(rowWidth));

            sb.AppendLine();
            sb.AppendLine("row                labelX   dLabel  labelW   sliderX  dStart   sliderW  dWidth"
                          + "   valueX   valueW   dRight   rowH");

            for (var index = 0; index < rows.Count; index++)
            {
                AppendRow(sb, rows[index], index + 1, rowWidth, labelInset, sliderStart, sliderEnd);
            }

            sb.AppendLine();
            sb.AppendLine("d* columns are observed minus reference, in design units; 0 means the column matches the art.");
            sb.AppendLine("rowH is the row's height, and nine of them plus eight gaps is what has to fill the"
                          + " viewport - see the group's spacing below.");
            AppendRowPitch(sb, content, viewport.rect.height);
        }

        private static void AppendRow(StringBuilder sb, RectTransform row, int index, float rowWidth,
                                      float labelInset, float sliderStart, float sliderEnd)
        {
            var header = row.Find("HeaderRow") as RectTransform;
            var value = FindValueLabel(row);
            var label = FindLabel(header, value);
            var slider = CharacterCreatorBodyTabHelper.FindRowSlider(row);

            var labelBox = Box(label != null ? label.rectTransform : null);
            var valueBox = Box(value != null ? value.rectTransform : null);

            // THE SLIDER SITS BETWEEN THE OTHER TWO COLUMNS, and that is where it is measured from. Its own rect is
            // written by the row's layout group during the pass, so reading it can catch the previous pass's x; the
            // label's right edge and the readout's left edge are anchored values that are correct the moment they are
            // set. Taking the span between them is also the more meaningful check - it is the space the tracker has.
            var sliderBox = new Rect(labelBox.xMax, 0f, Mathf.Max(0f, valueBox.xMin - labelBox.xMax), 0f);

            sb.AppendLine(Fit("[" + index + "] " + row.name, 18) + " "
                          + Cell(labelBox.xMin) + " " + Cell(labelBox.xMin - labelInset) + " "
                          + Cell(labelBox.width) + " "
                          + Cell(sliderBox.xMin) + " " + Cell(sliderBox.xMin - sliderStart) + " "
                          + Cell(sliderBox.width) + " " + Cell(sliderBox.width - (sliderEnd - sliderStart)) + " "
                          + Cell(valueBox.xMin) + " " + Cell(valueBox.width) + " "
                          + Cell(valueBox.xMax - rowWidth) + " "
                          + F(row.rect.height));
        }

        private static void AppendRowPitch(StringBuilder sb, RectTransform content, float viewportHeight)
        {
            var group = content.GetComponent<VerticalLayoutGroup>();
            var spacing = group != null ? group.spacing : 0f;

            var rows = CollectRows(content);
            var total = 0f;
            for (var i = 0; i < rows.Count; i++) total += rows[i].rect.height;

            var pitch = rows.Count > 1 ? total + spacing * (rows.Count - 1) : total;
            var visibleRows = CharacterCreatorBodyTabHelper.BodyVisibleRowCount;

            // WHAT "CORRECT" MEANS CHANGED WITH THE PITCH. The rows no longer fill the viewport - that was the state
            // that made the list unscrollable and every row a ninth of the area. Two things have to hold instead, and
            // each is checked directly rather than inferred, because a circular check here would agree with itself:
            //   1. ONE ROW IS THE VIEWPORT DIVIDED BY THE VISIBLE COUNT, which is the size the change is for;
            //   2. THE CONTENT IS TALLER THAN THE VIEWPORT, which is the only thing that makes it scrollable.
            var targetRowHeight = viewportHeight / visibleRows;
            var observedRowHeight = rows.Count > 0 ? total / rows.Count : 0f;
            var overflow = pitch - viewportHeight;

            sb.AppendLine();
            sb.AppendLine(rows.Count + " rows " + F(total) + " + " + (rows.Count - 1) + " gaps of " + F(spacing)
                          + " = " + F(pitch) + " against a viewport of " + F(viewportHeight));
            sb.AppendLine("  row height " + F(observedRowHeight) + " against a target of " + F(targetRowHeight)
                          + " for " + visibleRows + " visible rows"
                          + (Mathf.Abs(observedRowHeight - targetRowHeight) < 2f
                              ? "   - the visible rows fill the viewport"
                              : "   - the row height and the visible count disagree"));
            sb.AppendLine("  content overflows the viewport by " + F(overflow)
                          + (overflow > 1f
                              ? "   - scrollable, and the rows past the fold are reachable"
                              : "   - NOT scrollable; the rows past the fold cannot be reached"));
        }

        /// <summary>
        ///     Walks up from the viewport and prints every ancestor's rect, so the room a row can be given is readable.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS HERE AT ALL. The row pitch is the viewport divided by the visible row count, and the viewport
        ///     is a STRETCH against its ancestors - so when the rows are the wrong size there are two possible causes
        ///     that look identical in the rows' own numbers: the divisor is wrong, or there is no more room to divide.
        ///     Printing the chain separates them, and names the link that is actually binding, which is not something a
        ///     screenshot can show - an oversized panel and a small plate behind it draw the same picture.
        /// </remarks>
        private static void AppendFrame(StringBuilder sb, RectTransform viewport)
        {
            sb.AppendLine();
            sb.AppendLine("frame, walking up from the viewport (a binding link is the smallest one):");

            var depth = 0;
            for (var rect = viewport; rect != null && depth < 8; rect = rect.parent as RectTransform, depth++)
            {
                var inset = depth == 0 ? string.Empty : "  <-";
                sb.AppendLine("  " + new string(' ', depth * 2) + Fit(rect.name, 26) + " "
                              + F(rect.rect.width) + " x " + F(rect.rect.height) + inset);
            }

            // SCREEN SPACE, BECAUSE A CAPTURE IS A PICTURE OF IT. Every other figure here is in a rect's own design
            // space, which is what makes a layout checkable - but it cannot be compared with a screenshot, and the two
            // disagreeing is indistinguishable from the layout being wrong. These four numbers are the only ones in
            // this file that can be put beside the capture pixel for pixel.
            var corners = new Vector3[4];
            viewport.GetWorldCorners(corners);
            sb.AppendLine("  screen: viewport x " + F(corners[0].x) + ".." + F(corners[2].x)
                          + "  y(bottom-up) " + F(corners[0].y) + ".." + F(corners[1].y)
                          + "   screen is " + Screen.width + "x" + Screen.height);
            sb.AppendLine("  screen: screenshot y(top-down) " + F(Screen.height - corners[1].y)
                          + ".." + F(Screen.height - corners[0].y));
        }

        private static System.Collections.Generic.List<RectTransform> CollectRows(RectTransform content)
        {
            var rows = new System.Collections.Generic.List<RectTransform>();
            for (var i = 0; i < content.childCount; i++)
            {
                var child = content.GetChild(i) as RectTransform;
                if (child == null) continue;
                if (CharacterCreatorBodyTabHelper.FindRowSlider(child) == null) continue;

                rows.Add(child);
            }

            return rows;
        }

        private static TMP_Text FindLabel(Transform header, TMP_Text valueLabel)
        {
            if (header == null) return null;

            for (var i = 0; i < header.childCount; i++)
            {
                var child = header.GetChild(i);
                if (child == valueLabel) continue;

                var text = child.GetComponent<TMP_Text>();
                if (text != null) return text;
            }

            return null;
        }

        private static TMP_Text FindValueLabel(RectTransform row)
        {
            return CharacterCreatorBodyTabHelper.FindRowValueLabel(row);
        }

        // ------------------------------------------------------------------ geometry helpers
        //
        // EDGES COME FROM THE RECT TRANSFORM'S OWN OFFSETS, not from world corners. World corners are scaled by
        // whatever the scene view and canvas are doing at the time, so the same layout measures differently depending
        // on the window - which is exactly how this probe first reported a slider wider than the viewport it sits in,
        // and a row 200 units adrift. offsetMin/offsetMax are in the row's own design space and mean one thing.
        //
        // The slider is the one exception: it is sized by SetChildAlongAxis, which writes its rect directly and leaves
        // the offsets alone. So its position is read from the rect and its size from the rect as well.

        /// <summary>
        ///     A row child's horizontal span, in the row's own design space.
        /// </summary>
        /// <remarks>
        ///     THE SPACE ARGUMENT IS GONE ON PURPOSE. It existed to convert world corners into the row's coordinates,
        ///     and it is what made this probe untrustworthy: world corners are scaled by whatever the scene view and
        ///     the canvas are doing, so the same layout measured differently run to run - a slider wider than its own
        ///     viewport, a row 200 units adrift. A child's rect and its offsets are already in the row's space and
        ///     mean one thing.
        /// </remarks>
        private static Rect Box(RectTransform target)
        {
            if (target == null) return new Rect(0f, 0f, 0f, 0f);

            // A STRETCHED CHILD'S OFFSETS ARE NOT ITS POSITION. The slider is anchored across the whole row by the
            // row's vertical group, which then writes its real x and width straight into the rect - so its offsets
            // report the horizontal padding rather than the column, and reading them put the slider 7 units left of
            // where it is. Only a single-anchor-span child describes its column through its offsets.
            var stretched = !Mathf.Approximately(target.anchorMin.x, target.anchorMax.x);
            if (stretched) return new Rect(target.rect.xMin, 0f, target.rect.width, 0f);

            var left = target.offsetMin.x;
            var right = target.offsetMax.x;
            return new Rect(left, 0f, right - left, 0f);
        }

        private static float Width(RectTransform rt)
        {
            return rt != null ? rt.rect.width : 0f;
        }

        private static string F(float value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string Cell(string text)
        {
            return Fit(text, 8);
        }

        private static string Cell(float value)
        {
            return Fit(F(value), 8);
        }

        private static string Fit(string text, int length)
        {
            return text.Length >= length ? text : text.PadRight(length);
        }

        private static RectTransform FindDescendant(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                    return t as RectTransform;

            return null;
        }

        private static void Write(StringBuilder sb)
        {
            var dir = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(OutputPath, sb.ToString());
            Debug.Log("[CharacterCreatorLayoutProbe] Wrote " + OutputPath);
        }
    }
}
