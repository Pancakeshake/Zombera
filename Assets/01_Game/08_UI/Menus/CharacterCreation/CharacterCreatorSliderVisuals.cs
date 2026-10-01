using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Keeps one Body row's slider drawn at the size its row can carry, and keeps its handle square.
    /// </summary>
    /// <remarks>
    ///     WHY THIS HAS TO BE A COMPONENT AND NOT A ONE-SHOT CALL. <c>Slider.UpdateVisuals</c> is called on EVERY value
    ///     change, and it re-derives the handle and the fill from the slider's own <c>RectTransform</c>:
    ///     <list type="bullet">
    ///         <item>
    ///             the handle is anchored <c>(value, 0)..(value, 1)</c> - stretched the full height of the handle slide
    ///             area - with its <c>sizeDelta</c> kept as the inset. A handle configured square at 12 units therefore
    ///             comes out <b>108.4 tall</b> in a 96.4-unit row (96.4 + 12), which is measured, not predicted.
    ///         </item>
    ///         <item>
    ///             the fill area is re-anchored vertically too, so a track height written once is discarded the first
    ///             time the value moves.
    ///         </item>
    ///     </list>
    ///     <para>
    ///         Setting anchors and sizes once when the slider is built cannot survive that, and neither can doing it
    ///         from the layout pass - the pass runs, and then the controller's own refresh writes every slider value
    ///         and takes it all back. That ordering is what the previous revision got wrong: the geometry looked
    ///         correct in the builder and was undone a frame later by the first value refresh.
    ///     </para>
    ///     <para>
    ///         So the correction is re-applied AFTER the slider has had its say, from <c>LateUpdate</c>, which runs
    ///         once a frame and after every callback in it. It is idempotent, and it only writes when a value actually
    ///         differs - so a settled row costs nothing.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    [ExecuteAlways]
    public sealed class CharacterCreatorSliderVisuals : MonoBehaviour
    {
        /// <summary>The row this slider belongs to; its height is what the control scales against.</summary>
        private RectTransform _row;

        private Slider _slider;

        private RectTransform _handle;

        private RectTransform _fillArea;

        /// <summary>
        ///     Reference track thickness and handle size, in design units.
        /// </summary>
        /// <remarks>
        ///     THESE ARE THE UNSCALED FIGURES, AND THE COMPONENT OWNS THEM RATHER THAN BEING HANDED THEM.
        ///     It is re-attached on every layout pass, and an earlier revision took the sizes as arguments and stored
        ///     them each time - so the second pass stored the FIRST PASS'S SCALED OUTPUT as its new base and scaled it
        ///     again. Measured: a 1.29 scale compounded to 2.36 over successive passes, giving a 28.3-unit handle where
        ///     15.4 was intended and ignoring every later change to the row height. A figure that is only ever read
        ///     cannot drift, so the reference values live here and the caller does not supply them.
        /// </remarks>
        private const float ReferenceTrackHeight = 4f;

        private const float ReferenceHandleSize = 12f;

        /// <summary>
        ///     Attaches (or reuses) the component on a slider and records the row it belongs to.
        /// </summary>
        /// <remarks>
        ///     Reused rather than replaced: the rows are looked up by name across rebuilds and their sliders survive,
        ///     so adding a second component on a rebuild would leave two of them fighting over the same anchors.
        /// </remarks>
        public static CharacterCreatorSliderVisuals Attach(Slider slider, RectTransform row)
        {
            if (slider == null || row == null) return null;

            var visuals = slider.GetComponent<CharacterCreatorSliderVisuals>() ??
                          slider.gameObject.AddComponent<CharacterCreatorSliderVisuals>();

            visuals._slider = slider;
            visuals._row = row;

            return visuals;
        }

        private void LateUpdate()
        {
            Apply();
        }

#if UNITY_EDITOR
        /// <summary>
        ///     In edit mode there is no <c>LateUpdate</c>, so the editor loop drives the same correction instead.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE CONTROL IS ONLY CORRECT IN PLAY MODE, which matters here because the character creator
        ///     is built and captured in edit mode by its own pipeline - so a fix that only ran while playing would
        ///     look broken in every capture and every edit-mode session, which is the state the layout work is
        ///     inspected in. One delay call is enough: by the time it fires the panel has been through a layout and the
        ///     controller's value refresh, which is the ordering that undoes a one-shot write.
        /// </remarks>
        private void OnEnable()
        {
            if (Application.isPlaying) return;

            UnityEditor.EditorApplication.delayCall -= ApplyInEditor;
            UnityEditor.EditorApplication.delayCall += ApplyInEditor;
        }

        private void OnDisable()
        {
            if (Application.isPlaying) return;

            UnityEditor.EditorApplication.delayCall -= ApplyInEditor;
        }

        private void ApplyInEditor()
        {
            UnityEditor.EditorApplication.delayCall -= ApplyInEditor;

            if (this == null || !isActiveAndEnabled) return;
            if (Application.isPlaying) return;

            Apply();
        }
#endif

        /// <summary>Writes the scaled track and a square handle, and reports whether anything moved.</summary>
        public void Apply()
        {
            if (_slider == null || _row == null)
            {
                AppendTrace("skipped: slider=" + (_slider != null) + " row=" + (_row != null));
                return;
            }

            var scale = CharacterCreatorBodyTabHelper.SliderScaleForRowHeight(_row.rect.height);
            var trackHeight = Mathf.Max(1f, ReferenceTrackHeight * scale);
            var handleSize = Mathf.Max(1f, ReferenceHandleSize * scale);

            AppendTrace("applied rowH=" + _row.rect.height.ToString("0.0") + " scale=" + scale.ToString("0.000")
                        + " handle=" + handleSize.ToString("0.0") + " track=" + trackHeight.ToString("0.0"));

            SquareHandle(handleSize);
            SetTrackHeight(trackHeight);
        }

        /// <summary>
        ///     One line per apply, for the editor probe; empty in a build.
        /// </summary>
        /// <remarks>
        ///     A component that is present, enabled and doing nothing is the hardest failure to see here: the rects it
        ///     would have written are exactly the ones the previous pass left, so its absence and its silence look the
        ///     same. This is what tells the two apart.
        /// </remarks>
        public static string TakeTrace()
        {
#if UNITY_EDITOR
            var trace = _trace;
            _trace = null;
            return trace;
#else
            // NOTHING IS RECORDED IN A PLAYER, so there is nothing to hand back - the same empty answer a build
            // already gets from AppendTrace, whose body is compiled out for the same reason.
            return null;
#endif
        }

        private static void AppendTrace(string message)
        {
#if UNITY_EDITOR
            _trace = string.IsNullOrEmpty(_trace) ? message : _trace + "\n" + message;
#endif
        }

#if UNITY_EDITOR
        private static string _trace;
#endif

        /// <summary>
        ///     Forces the handle back to a square centred on the track.
        /// </summary>
        /// <remarks>
        ///     BOTH ANCHOR AXES, because the vertical one is what <c>UpdateVisuals</c> stretches. The horizontal
        ///     anchors are left as the slider wrote them - that is where the handle sits along the track - so the
        ///     position is preserved while the height is corrected.
        /// </remarks>
        private void SquareHandle(float handleSize)
        {
            if (_handle == null) _handle = _slider.handleRect;
            if (_handle == null) return;

            var target = new Vector2(handleSize, handleSize);

            if (_handle.anchorMin.y != 0.5f || _handle.anchorMax.y != 0.5f)
            {
                _handle.anchorMin = new Vector2(_handle.anchorMin.x, 0.5f);
                _handle.anchorMax = new Vector2(_handle.anchorMax.x, 0.5f);
            }

            if (_handle.sizeDelta != target) _handle.sizeDelta = target;
        }

        /// <summary>
        ///     Puts the track back to the scaled thickness, vertically centred on the slider.
        /// </summary>
        /// <remarks>
        ///     The fill area is re-derived by the slider on every value change, so it is re-anchored here rather than
        ///     trusted. The horizontal insets are the ones the interaction presentation established and are left alone.
        /// </remarks>
        private void SetTrackHeight(float trackHeight)
        {
            if (_fillArea == null) _fillArea = _slider.transform.Find("Fill Area") as RectTransform;
            if (_fillArea == null) return;

            var half = trackHeight * 0.5f;
            var min = new Vector2(_fillArea.offsetMin.x, -half);
            var max = new Vector2(_fillArea.offsetMax.x, half);

            if (_fillArea.offsetMin != min) _fillArea.offsetMin = min;
            if (_fillArea.offsetMax != max) _fillArea.offsetMax = max;
        }
    }
}
