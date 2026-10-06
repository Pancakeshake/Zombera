#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Zombera.UI
{
    public sealed partial class WorldHUDController
    {
        private bool _editorPreviewRefreshQueued;
        private bool _editorPreviewRefreshing;

        /// <summary>
        ///     Queues the layout preview instead of applying it inline.
        /// </summary>
        /// <remarks>
        ///     THE PREVIEW MUST NOT RUN INSIDE OnValidate. It calls <c>SetActive</c>, which dispatches
        ///     <c>OnEnable</c>/<c>OnDisable</c> and <c>OnCanvasGroupChanged</c> as SendMessage, and Unity
        ///     refuses that during validation — "SendMessage cannot be called during Awake, CheckConsistency,
        ///     or OnValidate", once per affected object.
        ///     <para>
        ///         That is not cosmetic here, because <c>OnValidate</c> fires on EVERY
        ///         <c>SerializedObject.ApplyModifiedProperties</c>. Any loop that reverts or applies overrides
        ///         one property at a time — the obvious way to clear stale prefab-instance overrides — turns
        ///         each property into a full HUD <c>SetActive</c> cascade. Measured: this took the editor down
        ///         twice, the second time from an override sweep over the squad panel alone.
        ///     </para>
        ///     <para>
        ///         Deferring to the next editor tick keeps the preview behaviour identical while making
        ///         validation itself a no-op. The flag also coalesces a burst of validations into one refresh,
        ///         which is what a multi-property apply actually wants.
        ///     </para>
        /// </remarks>
        private void OnValidate()
        {
            if (!UILayoutPreviewUtility.IsEditorLayoutContext || !showEditorLayoutPreviews) return;

            ScheduleEditorLayoutPreviewRefresh();
        }

        /// <summary>
        ///     OnEnable is a legal context for SetActive, so this path stays direct.
        /// </summary>
        private void TryRefreshEditorLayoutPreviewOnEnable()
        {
            if (!UILayoutPreviewUtility.IsEditorLayoutContext || !showEditorLayoutPreviews) return;

            EnsureEditorLayoutPreviewVisibility();
        }

        private void ScheduleEditorLayoutPreviewRefresh()
        {
            // Also bail while a refresh is RUNNING. The refresh calls SetActive, which re-enters OnValidate,
            // so without this second guard it re-queues itself every editor tick and spins forever. That is
            // not theoretical: it logs nothing at all, so the only symptom is an editor that slowly stops
            // answering MCP calls and then dies with an empty log.
            if (_editorPreviewRefreshQueued || _editorPreviewRefreshing) return;

            _editorPreviewRefreshQueued = true;

            EditorApplication.delayCall += RunQueuedEditorLayoutPreviewRefresh;
        }

        private void RunQueuedEditorLayoutPreviewRefresh()
        {
            _editorPreviewRefreshQueued = false;

            if (this == null) return;
            if (!UILayoutPreviewUtility.IsEditorLayoutContext || !showEditorLayoutPreviews) return;

            _editorPreviewRefreshing = true;
            try
            {
                EnsureEditorLayoutPreviewVisibility();
            }
            finally
            {
                _editorPreviewRefreshing = false;
            }
        }

        private void EnsureEditorLayoutPreviewVisibility()
        {
            if (this == null || !UILayoutPreviewUtility.IsEditorLayoutContext || !showEditorLayoutPreviews)
                return;

            if (editorPreviewExpandBottomBar)
                _bottomBarExpanded = true;

            if (editorPreviewShowCraftingPanel && craftingPanel != null)
                craftingPanel.SetActive(true);

            if (editorPreviewShowBuildItemsStrip)
                ApplyEditorBuildStripPreview();
            else
                ApplyEditorSquadStripPreview();
        }

        private void ApplyEditorBuildStripPreview()
        {
            _showingBuildItems = true;
            TryResolveExistingBuildItemStrips();
            if (_bottomBuildItemsRoot == null)
                EnsureBottomBuildItemsStrip();

            SetAllBuildItemStripsActive(true);

            if (portraitStrip != null)
                portraitStrip.gameObject.SetActive(false);
        }

        private void ApplyEditorSquadStripPreview()
        {
            _showingBuildItems = false;
            SetAllBuildItemStripsActive(false);

            if (portraitStrip != null)
                portraitStrip.gameObject.SetActive(editorPreviewExpandBottomBar);
        }

    }
}
#endif
