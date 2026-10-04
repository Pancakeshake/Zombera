#region

using System;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.UI.SquadManagement;

#endregion

namespace Zombera.UI
{
    /// <summary>
    ///     Live full-body character preview for the equipment panel.
    /// </summary>
    /// <remarks>
    ///     The middle of the equipment panel is a bare <see cref="RawImage" /> named <c>PreviewDisplay</c>. This
    ///     partial fills it from the squad portrait studio's own off-screen avatar, so the unit being edited is
    ///     seen wearing the item that was just equipped, without standing up a second UMA rig for the HUD.
    ///     <para>
    ///     IT IS A LIVE RENDER TARGET, NOT A CACHED SPRITE. The studio bakes a headshot sprite per squad member
    ///     for the thumbnails, and that sprite is a face - reusing it here would put a head in a panel whose
    ///     whole purpose is showing a garment and boots. That is why the studio gained
    ///     <c>RenderTo(target, StudioFraming.FullBody)</c>.
    ///     </para>
    ///     <para>
    ///     THE DISPLAY IS DISABLED WHENEVER THERE IS NOTHING TO SHOW. <c>RawImage.mainTexture</c> falls back to
    ///     <c>Texture2D.whiteTexture</c> when <c>texture</c> is null, so a null-texture RawImage is not
    ///     invisible - it draws a solid white quad over the panel.
    ///     </para>
    /// </remarks>
    public sealed partial class InventoryPanelController
    {
        /// <summary>Path to the preview image, relative to this controller's own transform.</summary>
        private const string PreviewDisplayPath = "EquipmentPanel/EquipmentLayoutArea/PreviewDisplay";

        /// <summary>
        ///     LONGEST edge of the preview render target, in pixels. The short edge follows the display rect's
        ///     own aspect, so the target can never end up a different shape from the rect it is drawn into.
        /// </summary>
        /// <remarks>
        ///     THE ASPECT IS NOT COSMETIC, AND A SQUARE TARGET WAS A BUG. This began as a fixed 512x512 square
        ///     against a display rect that measured 343 x 724 - an aspect of 0.474 - so every frame was drawn
        ///     2.1x taller than it should have been and the character read as thin and squashed. The framing
        ///     helper solves the camera from THIS texture's aspect
        ///     (<c>CharacterCreatorCameraHelper.ResolveCameraAspect</c> reads <c>targetTexture</c> first), so
        ///     matching the two is what actually removes the distortion; widening the rect alone would not.
        ///     Measured after the fix: display 443.05 x 724.20 (0.6118) against a 443 x 724 target.
        /// </remarks>
        [SerializeField] [Min(128)] private int previewTextureSize = 1024;

        private RawImage _previewDisplay;
        private RenderTexture _previewTexture;
        private PortraitStudioManager _subscribedPortraitStudio;
        private bool _previewDisplayMissingReported;

        /// <summary>Unit whose frame is on screen right now; empty while the display is hidden.</summary>
        private string _lastRenderedUnitKey = string.Empty;

        /// <summary>Unit and loadout the studio was last asked for, so UI noise cannot re-render it.</summary>
        private string _lastRequestedPreviewKey = string.Empty;

        /// <summary>
        ///     Shows the unit being edited in the equipment panel. Safe to call from any UI reaction: it does
        ///     nothing when neither the unit nor its loadout has changed.
        /// </summary>
        public void RefreshEquipmentPreview()
        {
            if (!TryResolvePreviewDisplay()) return;

            var studio = PortraitStudioManager.Instance;
            if (studio == null || _currentUnit == null)
            {
                HideEquipmentPreview();
                return;
            }

            // Both idempotent. They cover a studio created after this panel was enabled, and a call made
            // before OnEnable has run - which is where the render target is normally created.
            // A rebuild means a NEW render target, so the cached request key must not be allowed to answer for
            // it: the frame that was rendered into the old target went with it.
            if (EnsurePreviewTexture()) _lastRequestedPreviewKey = string.Empty;

            HookPortraitStudio();

            var requestKey = BuildPreviewRequestKey(_currentUnit);
            if (string.Equals(requestKey, _lastRequestedPreviewKey, StringComparison.Ordinal)) return;

            _lastRequestedPreviewKey = requestKey;

            // A frame of the PREVIOUS unit must not sit under the new unit's name while the new render is in
            // flight. The same unit keeps its frame, so an equipment change does not blink the panel empty.
            if (!IsPreviewShowingUnit(_currentUnit)) HideEquipmentPreview();

            studio.RefreshPortraitFromUnit(_currentUnit, forceRefresh: true);
        }

        /// <summary>
        ///     Creates the render target, blanks the display and subscribes to the studio. Called from the
        ///     panel's OnEnable beside HookUi/HookEditTarget; symmetric with
        ///     <see cref="TeardownEquipmentPreview" />.
        /// </summary>
        private void PrepareEquipmentPreview()
        {
            // The display is resolved BEFORE the render target, because the target's shape is taken from the
            // display's rect. This is the one place that ordering is load-bearing.
            TryResolvePreviewDisplay();
            EnsurePreviewTexture();
            HideEquipmentPreview();
            HookPortraitStudio();
        }

        /// <summary>
        ///     Releases everything <see cref="PrepareEquipmentPreview" /> took. Called from the panel's OnDisable
        ///     and OnDestroy.
        /// </summary>
        private void TeardownEquipmentPreview()
        {
            UnhookPortraitStudio();
            HideEquipmentPreview();
            ReleasePreviewTexture();

            // The next enable has to ask for a fresh frame even when the unit and loadout are unchanged.
            // Otherwise the request key would still match and the preview would stay hidden with nothing in
            // flight to fill it.
            _lastRequestedPreviewKey = string.Empty;
        }

        private void OnDestroy()
        {
            TeardownEquipmentPreview();
        }

        private void HookPortraitStudio()
        {
            if (_subscribedPortraitStudio != null) return;

            var studio = PortraitStudioManager.Instance;
            if (studio == null) return;

            _subscribedPortraitStudio = studio;
            studio.PortraitRendered += HandlePortraitRendered;
        }

        private void UnhookPortraitStudio()
        {
            if (_subscribedPortraitStudio == null) return;

            _subscribedPortraitStudio.PortraitRendered -= HandlePortraitRendered;
            _subscribedPortraitStudio = null;
        }

        private void HandlePortraitRendered(PortraitStudioRenderResult result)
        {
            if (result == null || !result.Success) return;
            if (!IsPortraitResultForCurrentUnit(result)) return;
            if (_previewDisplay == null || _previewTexture == null) return;

            var studio = _subscribedPortraitStudio;
            if (studio == null) return;

            if (!studio.RenderTo(_previewTexture, StudioFraming.FullBody))
            {
                HideEquipmentPreview();
                return;
            }

            _previewDisplay.texture = _previewTexture;
            _previewDisplay.enabled = true;
            _lastRenderedUnitKey = result.UnitKey;
        }

        /// <summary>
        ///     The studio renders for the whole squad, so most results are another unit's thumbnail being baked
        ///     for a card and must not be drawn here.
        /// </summary>
        private bool IsPortraitResultForCurrentUnit(PortraitStudioRenderResult result)
        {
            if (_currentUnit == null) return false;

            var currentUnitKey = PortraitStudioManager.ResolveUnitKeyFor(_currentUnit.gameObject);
            return !string.IsNullOrWhiteSpace(currentUnitKey)
                   && string.Equals(result.UnitKey, currentUnitKey, StringComparison.Ordinal);
        }

        private bool IsPreviewShowingUnit(Unit unit)
        {
            if (unit == null || string.IsNullOrWhiteSpace(_lastRenderedUnitKey)) return false;

            var unitKey = PortraitStudioManager.ResolveUnitKeyFor(unit.gameObject);
            return !string.IsNullOrWhiteSpace(unitKey)
                   && string.Equals(unitKey, _lastRenderedUnitKey, StringComparison.Ordinal);
        }

        /// <summary>
        ///     Identity of everything a preview frame depends on: which unit, and what it is wearing.
        /// </summary>
        /// <remarks>
        ///     WHY A KEY AND NOT JUST A CALL. The panel reaches the preview from every RefreshSlots - a search
        ///     keystroke, a filter click, an inventory change, a unit rebind - and a forced studio refresh is
        ///     not cheap: it re-applies the whole UMA appearance profile to the studio avatar and waits for the
        ///     avatar to regenerate before rendering. The key collapses all of that to one render per
        ///     unit-and-loadout instead of one per UI callback.
        /// </remarks>
        private string BuildPreviewRequestKey(Unit unit)
        {
            var unitKey = unit != null ? PortraitStudioManager.ResolveUnitKeyFor(unit.gameObject) : string.Empty;
            return unitKey + "#" + ResolveEquippedItemsFingerprint();
        }

        private int ResolveEquippedItemsFingerprint()
        {
            var equippedItems = _currentEquipmentSystem != null ? _currentEquipmentSystem.EquippedItems : null;
            if (equippedItems == null || equippedItems.Count == 0) return 0;

            var fingerprint = equippedItems.Count;
            for (var i = 0; i < equippedItems.Count; i++)
            {
                var binding = equippedItems[i];
                var itemId = binding.item != null ? binding.item.itemId : null;

                fingerprint = (fingerprint * 397) ^ (int)binding.slot;
                if (!string.IsNullOrWhiteSpace(itemId))
                    fingerprint = (fingerprint * 397) ^ itemId.GetHashCode();
            }

            return fingerprint;
        }

        private bool TryResolvePreviewDisplay()
        {
            if (_previewDisplay != null) return true;
            if (_previewDisplayMissingReported) return false;

            var displayTransform = transform.Find(PreviewDisplayPath);
            _previewDisplay = displayTransform != null ? displayTransform.GetComponent<RawImage>() : null;
            if (_previewDisplay != null) return true;

            // Missing wiring is a fact about the prefab that cannot change between two calls, so it is
            // reported once and the path is not walked again (AGENTS.md section 3, "log once").
            _previewDisplayMissingReported = true;
            InventoryPanelDiagnostics.LogError(
                this,
                "No RawImage at '" + PreviewDisplayPath + "', so the live equipment preview is unavailable. " +
                "Reported once; run the World HUD prefab equipment patch to restore it.");

            return false;
        }

        /// <summary>
        ///     Creates the render target, sized to the display rect. Returns true only when it built a NEW
        ///     target, which is the caller's signal that any frame cached against the old one is void.
        /// </summary>
        /// <remarks>
        ///     Rebuilt rather than created once, because "once" was the bug: the target was a fixed square and
        ///     the display rect is a tall portrait, so the shape mismatch survived every layout change. Sizing
        ///     from the rect means a resolution change or a panel reshape re-derives it instead of distorting.
        ///     The rebuild is a no-op on all but the first call and the calls that follow a real change, so the
        ///     per-refresh cost is two int comparisons.
        /// </remarks>
        private bool EnsurePreviewTexture()
        {
            if (_previewDisplay == null) return false;

            var displaySize = ResolvePreviewDisplaySize();
            if (displaySize.x < 1f || displaySize.y < 1f) return false;

            var maxEdge = Mathf.Max(128, previewTextureSize);
            var height = Mathf.Clamp(Mathf.RoundToInt(displaySize.y), 128, maxEdge);
            var width = Mathf.Clamp(Mathf.RoundToInt(height * (displaySize.x / displaySize.y)), 128, maxEdge);

            if (_previewTexture != null && _previewTexture.width == width && _previewTexture.height == height)
                return false;

            ReleasePreviewTexture();

            _previewTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "InventoryEquipmentPreview",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp
            };
            _previewTexture.Create();
            return true;
        }

        /// <summary>
        ///     Pixel size of the preview display, or zero when it cannot be measured yet.
        /// </summary>
        /// <remarks>
        ///     THE ANCHOR FALLBACK IS THE POINT. On the frame a tab is switched, OnEnable reaches the preview
        ///     before UGUI has laid the newly activated panel out, so <c>rect.size</c> can still be zero - and
        ///     a zero here silently leaves the preview hidden until something else happens to refresh it. The
        ///     anchors describe the same stretch without needing a layout pass, so the aspect survives that
        ///     frame. Both are derived from the parent chain, which resolves from the canvas rect the moment
        ///     the canvas exists.
        /// </remarks>
        private Vector2 ResolvePreviewDisplaySize()
        {
            var rectTransform = _previewDisplay != null ? _previewDisplay.rectTransform : null;
            if (rectTransform == null) return Vector2.zero;

            var size = rectTransform.rect.size;
            if (size.x >= 1f && size.y >= 1f) return size;

            var parent = rectTransform.parent as RectTransform;
            if (parent == null) return Vector2.zero;

            var parentSize = parent.rect.size;
            if (parentSize.x < 1f || parentSize.y < 1f) return Vector2.zero;

            return new Vector2(
                (rectTransform.anchorMax.x - rectTransform.anchorMin.x) * parentSize.x,
                (rectTransform.anchorMax.y - rectTransform.anchorMin.y) * parentSize.y);
        }

        private void ReleasePreviewTexture()
        {
            if (_previewTexture == null) return;

            _previewTexture.Release();

            if (Application.isPlaying) Destroy(_previewTexture);
            else DestroyImmediate(_previewTexture);

            _previewTexture = null;
        }

        private void HideEquipmentPreview()
        {
            _lastRenderedUnitKey = string.Empty;

            if (_previewDisplay == null) return;

            _previewDisplay.texture = null;
            _previewDisplay.enabled = false;
        }
    }
}
