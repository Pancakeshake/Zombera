// Scope: world-space hotwire progress bar and label, owned and created once by VehicleDrivingService.
using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.World.Vehicles
{
    /// <summary>
    ///     The "Hotwiring… 4.2s" bar above the unit holding E. Built once at runtime from plain Unity UI, and the
    ///     label is only re-formatted when the displayed tenth of a second changes (no per-frame string).
    /// </summary>
    public sealed class HotwireProgressWorldUI : MonoBehaviour
    {
        private const string DefaultVerb = "Hotwiring";
        private const string LabelFormat = "{0}… {1:0.0}s";
        private const float LabelFontSize = 9f;
        private const float CanvasWorldScale = 0.01f;
        private static readonly Vector3 _worldOffset = new(0f, 2.35f, 0f);

        private Canvas _canvas;
        private RectTransform _canvasRect;
        private RectTransform _fillRect;
        private TMP_Text _label;
        private Transform _target;
        private Camera _worldCamera;
        private string _verb = DefaultVerb;
        private string _message;
        private int _lastTenths = int.MinValue;

        /// <summary>Idempotent; the service calls it once after adding this component.</summary>
        public void EnsureCreated()
        {
            if (_canvas != null) return;

            var canvasObject = new GameObject("HotwireProgressCanvas");
            canvasObject.transform.SetParent(transform, false);

            _canvas = canvasObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.sortingOrder = 206;
            canvasObject.AddComponent<GraphicRaycaster>();

            _canvasRect = canvasObject.GetComponent<RectTransform>();
            _canvasRect.sizeDelta = new Vector2(160f, 22f);
            _canvasRect.localScale = Vector3.one * CanvasWorldScale;

            CreateBackground(canvasObject.transform);
            CreateFill(canvasObject.transform);
            CreateLabel(canvasObject.transform);
            _canvas.enabled = false;
        }

        /// <summary>Follows this transform while visible; a null target parks the canvas.</summary>
        public void SetTarget(Transform target)
        {
            _target = target;
            if (target == null || _canvasRect == null) return;

            _canvasRect.position = target.position + _worldOffset;
        }

        public void SetVisible(bool visible)
        {
            if (_canvas == null) return;
            _canvas.enabled = visible;
        }

        /// <summary>Chooses the progress verb ("Hotwiring", "Repairing"); only the next tenth re-formats.</summary>
        public void SetVerb(string verb)
        {
            if (string.IsNullOrEmpty(verb) || string.Equals(verb, _verb, StringComparison.Ordinal)) return;

            _verb = verb;
            _lastTenths = int.MinValue;
        }

        /// <summary>Holds a plain message in the label; <see cref="ClearMessage" /> resumes progress text.</summary>
        public void ShowMessage(string message)
        {
            _message = message ?? string.Empty;
            _lastTenths = int.MinValue;
            if (_label != null) _label.text = _message;
        }

        public void ClearMessage()
        {
            if (_message == null) return;

            _message = null;
            _lastTenths = int.MinValue;
        }

        /// <summary>Updates the fill and the remaining-seconds label; the caller ticks this every frame.</summary>
        public void SetProgress(float remainingSeconds, float progress01)
        {
            if (_fillRect != null)
            {
                var scale = _fillRect.localScale;
                scale.x = Mathf.Clamp01(progress01);
                scale.y = 1f;
                scale.z = 1f;
                _fillRect.localScale = scale;
            }

            RefreshLabel(remainingSeconds);
        }

        private void LateUpdate()
        {
            if (_canvas == null || _target == null) return;

            var position = _target.position + _worldOffset;
            _canvasRect.position = position;

            if (_worldCamera == null) _worldCamera = Zombera.Core.CameraRegistry.Main;
            if (_worldCamera == null) return;

            var forward = position - _worldCamera.transform.position;
            if (forward.sqrMagnitude <= 0.0001f) return;

            _canvasRect.rotation = Quaternion.LookRotation(forward.normalized, _worldCamera.transform.up);
        }

        private void RefreshLabel(float remainingSeconds)
        {
            if (_message != null) return;

            var tenths = Mathf.CeilToInt(remainingSeconds * 10f);
            if (tenths < 0) tenths = 0;
            if (tenths == _lastTenths) return;

            _lastTenths = tenths;
            if (_label != null)
                _label.text = string.Format(CultureInfo.InvariantCulture, LabelFormat, _verb, tenths * 0.1f);
        }

        private static void CreateBackground(Transform parent)
        {
            var background = new GameObject("Background");
            background.transform.SetParent(parent, false);

            var rect = background.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var image = background.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0.6f);
            image.raycastTarget = false;
        }

        private void CreateFill(Transform parent)
        {
            var fill = new GameObject("Fill");
            fill.transform.SetParent(parent, false);

            _fillRect = fill.AddComponent<RectTransform>();
            _fillRect.anchorMin = Vector2.zero;
            _fillRect.anchorMax = Vector2.one;
            _fillRect.pivot = new Vector2(0f, 0.5f);
            _fillRect.offsetMin = new Vector2(2f, 2f);
            _fillRect.offsetMax = new Vector2(-2f, -2f);
            _fillRect.localScale = Vector3.one;

            var image = fill.AddComponent<Image>();
            image.color = new Color(0.92f, 0.70f, 0.22f, 0.95f);
            image.raycastTarget = false;
        }

        private void CreateLabel(Transform parent)
        {
            var labelObject = new GameObject("Label");
            labelObject.transform.SetParent(parent, false);

            var rect = labelObject.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var label = labelObject.AddComponent<TextMeshProUGUI>();
            label.fontSize = LabelFontSize;
            label.alignment = TextAlignmentOptions.Center;
            label.color = Color.white;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            _label = label;
        }
    }
}
