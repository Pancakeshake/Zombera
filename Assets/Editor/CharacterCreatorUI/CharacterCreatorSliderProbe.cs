using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Dumps the internals of one Body-tab slider row - every child of the slider, with the four numbers that decide
    ///     what it looks like and the two that decide where it is.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS SEPARATELY FROM THE ROW PROBE. The row probe reports the columns of all nine rows, which is
    ///     the right shape for "are the columns in the right place" and the wrong shape for "what is the tracker made
    ///     of". A slider is a small hierarchy of its own - a hit area, a fill area and its fill, a handle slide area
    ///     and its handle - and every one of them is a candidate for the bar that shows up on screen. Printing the
    ///     hierarchy is what turns "there is a pale bar" into "the bar is this child, with this sprite, this colour and
    ///     this height".
    ///     <para>
    ///         THE HANDLE IS CALLED OUT SPECIALLY. A uGUI Slider drives its handle's ANCHORS through a
    ///         DrivenRectTransformTracker, forcing a stretch along the cross axis on every visual update, so the
    ///         handle's own anchors are not the author's to set and reading them is the only way to see that. Its
    ///         drawn height is the slide area's height plus sizeDelta.y, and both are printed so that sum is checkable.
    ///     </para>
    ///     <para>
    ///         ONE ROW ONLY, ON PURPOSE. Nine rows of this would be nine copies of the same numbers, and the cost of
    ///         the probe is what makes it safe to run from inside the editor.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorSliderProbe
    {
        private const string OutputPath = "artifacts/character-creator/slider.txt";
        private const string PanelObjectName = "CharacterCreatorPanel";

        [MenuItem("Tools/Character Creator/Probe Slider Row")]
        public static void Run()
        {
            var sb = new StringBuilder();
            sb.AppendLine("one Body-tab slider row, dumped after the runtime build");
            sb.AppendLine("rect figures are design units in the ROW's own space; a child's own anchors are what decides");
            sb.AppendLine("whether those figures are the author's or the slider's");
            sb.AppendLine();

            try
            {
                var panel = GameObject.Find(PanelObjectName);
                if (panel == null)
                {
                    sb.AppendLine("panel '" + PanelObjectName + "' not found in the open scene");
                    return;
                }

                var row = FindFirstRow(panel.transform);
                if (row == null)
                {
                    sb.AppendLine("no row with a slider found under the panel");
                    return;
                }

                var slider = CharacterCreatorBodyTabHelper.FindRowSlider(row);
                var handle = slider != null ? slider.handleRect : null;

                sb.AppendLine("row '" + row.name + "'  " + Size(row) + "   anchors " + Anchors(row));
                sb.AppendLine("slider '" + (slider != null ? slider.name : "MISSING") + "'"
                              + (slider != null ? "  value " + slider.value.ToString("0.###", CultureInfo.InvariantCulture)
                                                  + "  direction " + slider.direction : string.Empty));
                sb.AppendLine();

                AppendRow(sb, "row", row, row);
                if (slider != null)
                {
                    AppendRow(sb, "slider", slider.transform as RectTransform, row);
                    AppendChildren(sb, slider.transform, row, slider.transform);
                }

                sb.AppendLine();
                AppendHandleVerdict(sb, handle, row);
            }
            catch (System.Exception e)
            {
                sb.AppendLine("EXCEPTION: " + e);
            }
            finally
            {
                Write(sb);
            }
        }

        /// <summary>
        ///     The handle's drawn size, against the side it is meant to be.
        /// </summary>
        /// <remarks>
        ///     THE SUM IS PRINTED, NOT JUST THE ANSWER. The handle's height is its slide area's height plus its own
        ///     sizeDelta.y, and when that comes out wrong there are two different repairs - change the size, or change
        ///     the area - which the final number alone cannot tell apart.
        /// </remarks>
        private static void AppendHandleVerdict(StringBuilder sb, RectTransform handle, RectTransform row)
        {
            if (handle == null)
            {
                sb.AppendLine("VERDICT: the slider has no handleRect");
                return;
            }

            var area = handle.parent as RectTransform;
            var areaHeight = area != null ? area.rect.height : 0f;
            var drawn = InRowSpace(row, handle);

            sb.AppendLine("handle verdict");
            sb.AppendLine("  slide area '" + (area != null ? area.name : "-") + "' height " + F(areaHeight));
            sb.AppendLine("  handle sizeDelta " + V(handle.sizeDelta) + "   drawn " + F(drawn.width) + " x "
                          + F(drawn.height));
            sb.AppendLine("  expected drawn height = area height + sizeDelta.y = " + F(areaHeight) + " + "
                          + F(handle.sizeDelta.y) + " = " + F(areaHeight + handle.sizeDelta.y));

            var square = Mathf.Abs(drawn.width - drawn.height) < 1f;
            sb.AppendLine(square
                ? "  SQUARE - the handle draws at the size it was given"
                : "  NOT SQUARE - the anchors are driven to a vertical stretch, so the handle is the slide area's"
                  + " height plus sizeDelta.y; setting the anchors cannot fix it and sizeDelta.y must be"
                  + " (side - area height) = " + F(handle.sizeDelta.x - areaHeight));
        }

        private static void AppendChildren(StringBuilder sb, Transform parent, RectTransform row, Transform sliderRoot)
        {
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i) as RectTransform;
                if (child == null) continue;

                AppendRow(sb, "  " + i + " " + child.name, child, row);
                AppendChildren(sb, child, row, sliderRoot);
            }
        }

        private static void AppendRow(StringBuilder sb, string label, RectTransform target, RectTransform row)
        {
            if (target == null) return;

            var box = InRowSpace(row, target);
            var image = target.GetComponent<Image>();
            var canvasRenderer = target.GetComponent<CanvasRenderer>();

            sb.AppendLine(Fit(label, 30) + " x " + Fit(F(box.xMin), 8) + " w " + Fit(F(box.width), 8)
                          + " h " + Fit(F(box.height), 8)
                          + "  sprite " + Fit(image != null && image.sprite != null ? image.sprite.name : "none", 20)
                          + " type " + Fit(image != null ? image.type.ToString() : "-", 8)
                          + " color " + (image != null ? C(image.color) : "-")
                          + (canvasRenderer != null ? " drawn " + C(canvasRenderer.GetColor()) : string.Empty));

            if (!Mathf.Approximately(target.anchorMin.x, target.anchorMax.x)
                || !Mathf.Approximately(target.anchorMin.y, target.anchorMax.y))
            {
                sb.AppendLine(Fit(string.Empty, 30) + " anchors " + V(target.anchorMin) + " .. " + V(target.anchorMax)
                              + "  sizeDelta " + V(target.sizeDelta) + "  pivot " + V(target.pivot));
            }
            else
            {
                sb.AppendLine(Fit(string.Empty, 30) + " anchors " + V(target.anchorMin) + " (point)  sizeDelta "
                              + V(target.sizeDelta) + "  pivot " + V(target.pivot));
            }
        }

        private static RectTransform FindFirstRow(Transform panel)
        {
            foreach (var t in panel.GetComponentsInChildren<Transform>(true))
            {
                var rect = t as RectTransform;
                if (rect == null) continue;
                if (CharacterCreatorBodyTabHelper.FindRowSlider(rect) == null) continue;

                // The outermost match: a row's own children also resolve a slider through the same lookup, and the
                // first match in a depth-first walk is the row itself.
                return rect;
            }

            return null;
        }

        /// <summary>
        ///     A rect's box in the row's own design space, at any nesting depth.
        /// </summary>
        /// <remarks>
        ///     WORLD CORNERS PUT THROUGH THE ROW'S INVERSE TRANSFORM, which is exact at any depth and cancels the
        ///     canvas scale because both ends are under it. The alternative - reading offsetMin/offsetMax - is only
        ///     meaningful against a child's IMMEDIATE parent, which is how a previous probe managed to compare a
        ///     label's offsets inside the header against a value label's offsets inside the row and report a column
        ///     that was 40 units out while the screenshot showed it in the right place.
        /// </remarks>
        private static Rect InRowSpace(RectTransform row, RectTransform target)
        {
            if (row == null || target == null) return new Rect(0f, 0f, 0f, 0f);

            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var min = row.InverseTransformPoint(corners[0]);
            var max = row.InverseTransformPoint(corners[2]);
            return new Rect(min.x, min.y, max.x - min.x, max.y - min.y);
        }

        private static string Size(RectTransform rt)
        {
            return rt != null ? F(rt.rect.width) + " x " + F(rt.rect.height) : "-";
        }

        private static string Anchors(RectTransform rt)
        {
            return rt != null ? V(rt.anchorMin) + " .. " + V(rt.anchorMax) : "-";
        }

        private static string V(Vector2 v)
        {
            return "(" + F(v.x) + ", " + F(v.y) + ")";
        }

        private static string C(Color c)
        {
            return "RGBA(" + F(c.r) + ", " + F(c.g) + ", " + F(c.b) + ", " + F(c.a) + ")";
        }

        private static string F(float value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static string Fit(string text, int length)
        {
            return text.Length >= length ? text : text.PadRight(length);
        }

        private static void Write(StringBuilder sb)
        {
            var dir = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(OutputPath, sb.ToString());
            Debug.Log("[CharacterCreatorSliderProbe] Wrote " + OutputPath);
        }
    }
}
