#region

using UnityEngine;
using UnityEngine.UI;

#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Applies the Body tab's row columns once the rows finally have a measurable width.
    /// </summary>
    /// <remarks>
    ///     WHY A COMPONENT AND NOT JUST A CALL. The runtime builds the nine rows and sizes them in one pass, and the
    ///     columns are a FRACTION of each row's width - but at that moment the rows have never been through a layout
    ///     pass, so their rects are still zero and there is no width to take a fraction of. The first build therefore
    ///     cannot place the columns correctly no matter what it is handed, and the first attempt at this fix proved
    ///     it: the pass ran, took its width guard, and returned without writing anything.
    ///     <para>
    ///         So the same deterministic pass is repeated once the layout exists - one frame in play mode, one editor
    ///         delay call in edit mode - and it is safe to repeat because it only ever writes sizes derived from
    ///         measurements. It removes itself as soon as every row it owns has a real width, so there is no per-frame
    ///         cost and no second component on a rebuild that already went through the deferred path.
    ///     </para>
    ///     <para>
    ///         ROWS ARE MATCHED BY NAME, under the content they were built into, so a controller rebuild that
    ///         replaces a row with a fresh object cannot leave this pass writing to a destroyed one.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class CharacterCreatorBodyRowLayoutPass : MonoBehaviour
    {
        /// <summary>Frames the pass will wait for a layout before giving up, in play mode.</summary>
        private const int MaxPlayModeAttempts = 4;

        private int _attempts;

        /// <summary>
        ///     The controller's slider hit area, carried from the build so the deferred pass can size the rows with
        ///     the same figure the build did rather than a second copy of the constant.
        /// </summary>
        private float _sliderHitAreaHeight = 40f;

        /// <summary>
        ///     The controller's reference track thickness and handle size, carried for the same reason.
        /// </summary>
        /// <remarks>
        ///     BOTH ARE THE REFERENCE FIGURES, NOT THE SCALED ONES. The pass re-resolves the pitch against a viewport
        ///     that has now been laid out, and the scale is a function of that pitch - so carrying the build's already
        ///     scaled sizes would compound the scale on every pass instead of applying it once.
        /// </remarks>
        private float _sliderTrackVisualHeight = 4f;

        private float _sliderHandleVisualSize = 12f;

        /// <summary>
        ///     Whether this pass also re-resolves the rows' pitch, or only places their columns.
        /// </summary>
        /// <remarks>
        ///     THE PITCH IS THE BODY TAB'S OWN. It divides the viewport by <c>BodyVisibleRowCount</c>, which is right
        ///     for a list that has to scroll and wrong everywhere else: pointed at the Skin tab it would stretch three
        ///     tone rows to a fifth of the tab each, so a caller that is not the Body tab asks for columns only.
        ///     Columns are the half that every tab needs and none of them can do at build time, because a row that has
        ///     never been laid out has no width to take a fraction of.
        /// </remarks>
        private bool _applyPitch = true;

        /// <summary>
        ///     Attaches a pass to a scroll content, reusing the existing one if a build is already in flight.
        /// </summary>
        public static void Schedule(RectTransform content, float sliderHitAreaHeight,
            float sliderTrackVisualHeight, float sliderHandleVisualSize, bool applyPitch = true)
        {
            if (content == null) return;

            var pass = content.GetComponent<CharacterCreatorBodyRowLayoutPass>() ??
                       content.gameObject.AddComponent<CharacterCreatorBodyRowLayoutPass>();

            pass.Schedule(sliderHitAreaHeight, sliderTrackVisualHeight, sliderHandleVisualSize, applyPitch);
        }

        private void Schedule(float sliderHitAreaHeight, float sliderTrackVisualHeight, float sliderHandleVisualSize,
            bool applyPitch)
        {
            _sliderHitAreaHeight = sliderHitAreaHeight;
            _sliderTrackVisualHeight = sliderTrackVisualHeight;
            _sliderHandleVisualSize = sliderHandleVisualSize;
            _applyPitch = applyPitch;
            _attempts = 0;
            enabled = true;

            QueueEditorAttempt();
        }

        /// <summary>
        ///     Puts one editor-loop attempt on the queue, because a re-schedule does not re-enable a live component.
        /// </summary>
        /// <remarks>
        ///     <c>enabled = true</c> on a component that is ALREADY enabled does not raise <c>OnEnable</c>, so a tab
        ///     switched to a second time would never be measured in edit mode: the pass would sit there enabled and
        ///     silent, which is the exact failure this class exists to make visible rather than reproduce.
        /// </remarks>
        private void QueueEditorAttempt()
        {
#if UNITY_EDITOR
            if (Application.isPlaying) return;

            EditorApplication.delayCall -= ApplyInEditor;
            EditorApplication.delayCall += ApplyInEditor;
#endif
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            if (ApplyIfMeasurable()) return;

            _attempts++;
            if (_attempts > MaxPlayModeAttempts) Destroy(this);
        }

        /// <summary>
        ///     Applies the columns to every row that now has a width, and reports whether all of them did.
        /// </summary>
        public bool ApplyIfMeasurable()
        {
            var content = transform as RectTransform;
            if (content == null) return false;

            // A HIDDEN HIERARCHY CANNOT BE MEASURED, AND ITS RECT IS NOT ZERO.
            //
            // Until a RectTransform has been through a layout pass, Unity answers with its default 100x100 rather than
            // the zero a caller might expect - so a width check ALONE does not fail on an inactive tab, it passes and
            // hands the column fractions a hundred units to divide. Measured on the Skin tab: a 77.5-unit slider and a
            // 17.5-unit caption column, which is the squat control and the one-letter "S." that were on screen. The
            // body tab escaped it only because the panel is switched on for its build.
            //
            // The refusal is not a failure: the controller re-schedules the pass when the tab is shown, so the layout
            // is applied from the moment there is something real to measure.
            if (!content.gameObject.activeInHierarchy)
            {
                AppendTrace("pass deferred: hierarchy inactive");
                return false;
            }

            // The rows are this group's children and are sized by the group, so it has to have been laid out before
            // any child's width is worth reading.
            if (content.rect.width < 1f)
            {
                AppendTrace("pass skipped: content width " + content.rect.width);
                return false;
            }

            // HEIGHT FIRST, THEN WIDTH - BUT ONLY WHERE THE ROWS ARE THE BODY TAB'S. The build sizes those rows from
            // a viewport that has not been laid out yet, so its pitch comes from a stale height and the stack
            // overflows the panel. A tab whose rows are authored at a fixed height wants none of that, and applying it
            // anyway would overwrite the height it was authored with.
            if (_applyPitch)
                CharacterCreatorBodyTabHelper.ApplyRowPitch(content, _sliderHitAreaHeight, _sliderTrackVisualHeight,
                    _sliderHandleVisualSize);

            var applied = CharacterCreatorBodyTabHelper.ApplyRowColumns(content);

            // The rows have their final heights now, so the content does too - but only once it has been through a
            // layout pass of its own.
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            SyncScrollbar(content);

            AppendTrace("pass applied to " + applied + " row(s) at content width " + content.rect.width
                        + ", height " + content.rect.height);
            return applied > 0;
        }

        /// <summary>
        ///     Makes the scroll view's bar show how much of the list is actually on screen.
        /// </summary>
        /// <remarks>
        ///     THE THUMB IS SIZED ONCE, BEFORE THERE IS ANYTHING TO SIZE IT AGAINST, AND NEVER AGAIN. ScrollRect runs
        ///     <c>UpdateScrollbars</c> from <c>Rebuild</c> in the PostLayout phase, and the only time it is certain to
        ///     be in that phase is when the bar is first assigned to it - at which point the content has not been laid
        ///     out, <c>m_ContentBounds.size.y</c> is still zero, and the code takes its <c>size = 1</c> branch. In play
        ///     mode <c>LateUpdate</c> corrects that a frame later; in the editor <c>LateUpdate</c> never runs at all,
        ///     so the bar kept a full-height thumb and claimed the whole list was on screen while five of its nine rows
        ///     were showing. Measured: a 1104-unit content in a 612-unit viewport drew a thumb at size 1.000 instead of
        ///     0.555.
        ///     <para>
        ///         SO THE FIGURE IS WRITTEN HERE INSTEAD. Driving ScrollRect back into PostLayout was tried first -
        ///         registering it for a layout rebuild and forcing a canvas update - and did not take in edit mode,
        ///         where there is no canvas update to piggyback on. This is the same arithmetic ScrollRect does, with
        ///         the offset term at zero because the view has no padding; writing it directly is both shorter and the
        ///         only version that works in both modes. ScrollRect still owns the value in play mode and will
        ///         recompute the same number the first time its bounds change.
        ///     </para>
        /// </remarks>
        private static void SyncScrollbar(RectTransform content)
        {
            var scrollRect = content != null ? content.GetComponentInParent<ScrollRect>() : null;
            if (scrollRect == null || scrollRect.verticalScrollbar == null) return;

            var viewport = scrollRect.viewport;
            var viewHeight = viewport != null ? viewport.rect.height : 0f;
            var contentHeight = content.rect.height;

            if (viewHeight <= 0f || contentHeight <= 0f) return;

            scrollRect.verticalScrollbar.size = Mathf.Clamp01(viewHeight / contentHeight);
            scrollRect.verticalScrollbar.value = scrollRect.verticalNormalizedPosition;
        }

        /// <summary>
        ///     A one-line record of what the last pass saw, for the editor's geometry probe to read back.
        /// </summary>
        /// <remarks>
        ///     Empty in a build, and never written outside the editor. A pass that runs and does nothing is the
        ///     hardest failure to see here: it leaves no rect behind that differs from the one the build already
        ///     wrote, so the only evidence is what it was handed.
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

        /// <summary>
        ///     Records one line for the editor's geometry probe to read back.
        /// </summary>
        /// <remarks>
        ///     A pass that runs and does nothing is the hardest failure to see here: it leaves no rect behind that
        ///     differs from the one the build already wrote, so the only evidence is what it was handed. Compiled out
        ///     of a player build entirely.
        /// </remarks>
        public static void AppendTrace(string message)
        {
#if UNITY_EDITOR
            _trace = string.IsNullOrEmpty(_trace) ? message : _trace + "\n" + message;
#endif
        }

#if UNITY_EDITOR
        private static string _trace;
#endif

        /// <summary>
        ///     Applies every pending pass under <paramref name="root" /> after one layout rebuild.
        /// </summary>
        /// <remarks>
        ///     The scripted way to reach the pass's end state without waiting for a frame. A caller that has just
        ///     rebuilt the UI, and wants to measure or capture it in the same call, cannot wait - so it forces the
        ///     layout, applies the passes, and gets the same result the frame would have produced.
        /// </remarks>
        public static int ApplyPending(Transform root)
        {
            if (root == null) return 0;

            Canvas.ForceUpdateCanvases();

            var passes = root.GetComponentsInChildren<CharacterCreatorBodyRowLayoutPass>(true);
            if (passes.Length == 0) return 0;

            for (var i = 0; i < passes.Length; i++)
            {
                var content = passes[i].transform as RectTransform;
                if (content != null) LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            }

            for (var i = 0; i < passes.Length; i++)
            {
                var pass = passes[i];
                if (pass == null) continue;
                if (!pass.ApplyIfMeasurable()) continue;

                if (Application.isPlaying) Destroy(pass);
                else DestroyImmediate(pass);
            }

            return passes.Length;
        }

        private void OnDestroy()
        {
            _attempts = 0;
        }

#if UNITY_EDITOR
        /// <summary>
        ///     In edit mode the pass is driven by the editor loop instead, since <c>LateUpdate</c> does not run.
        /// </summary>
        /// <remarks>
        ///     The delay call is what makes the first build correct on screen without entering play mode: by the time
        ///     it fires, the scene's canvas has been through a layout pass, so the rows have widths and the columns
        ///     land where the art puts them. This is also how the pipeline's geometry probe sees a real result rather
        ///     than a full-width stretch.
        /// </remarks>
        private void OnEnable()
        {
            QueueEditorAttempt();
        }

        private void OnDisable()
        {
            if (Application.isPlaying) return;

            EditorApplication.delayCall -= ApplyInEditor;
        }

        private void ApplyInEditor()
        {
            EditorApplication.delayCall -= ApplyInEditor;

            if (this == null || !isActiveAndEnabled) return;
            if (Application.isPlaying) return;

            Canvas.ForceUpdateCanvases();

            var content = transform as RectTransform;
            if (content != null) LayoutRebuilder.ForceRebuildLayoutImmediate(content);

            if (ApplyIfMeasurable()) DestroyImmediate(this);
        }
#endif
    }
}
