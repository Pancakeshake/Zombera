// StealthEyeMeterHud — the pooled world-space meter widget: one Canvas + background/fill Images + two TMP texts,
// built once in Awake (never in a field initializer) and re-pointed at a different unit every frame.
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.Perception;

namespace Zombera.UI
{
    public sealed partial class StealthEyeMeterHud
    {
        /// <summary>One pooled meter. Plain fields; nothing here is a UnityEngine.Object field initializer.</summary>
        private sealed class Meter
        {
            public Canvas Canvas;
            public RectTransform Rect;
            public Image Fill;
            public TMP_Text Alert;
            public TMP_Text Prompt;
        }

        private Meter CreateMeter(int index)
        {
            var root = new GameObject($"StealthEyeMeter_{index}");
            root.transform.SetParent(transform, false);

            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 210;

            var rect = root.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(140f, 40f);
            rect.localScale = Vector3.one * _meterWorldScale;

            var background = CreateImage("Background", rect, new Color(0f, 0f, 0f, 0.55f));
            SetTopStrip(background.rectTransform, 12f);

            var fill = CreateImage("Fill", background.rectTransform, _calmColor);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 0f;
            if (_eyeIcon != null) fill.sprite = _eyeIcon;

            var alert = CreateText("Alert", rect, 18f, TextAlignmentOptions.Center);
            alert.text = string.Empty;
            alert.rectTransform.anchorMin = new Vector2(1f, 1f);
            alert.rectTransform.anchorMax = new Vector2(1f, 1f);
            alert.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            alert.rectTransform.sizeDelta = new Vector2(20f, 20f);
            alert.rectTransform.anchoredPosition = new Vector2(-10f, -8f);

            // The prompt can carry three lines (Assassinate + Knockout + Pickpocket). Hanging the box below the
            // bar, top-anchored, keeps all three clear of the fill strip instead of spilling over it.
            var prompt = CreateText("Prompt", rect, 9f, TextAlignmentOptions.Center);
            prompt.text = string.Empty;
            prompt.rectTransform.anchorMin = new Vector2(0f, 0f);
            prompt.rectTransform.anchorMax = new Vector2(1f, 0f);
            prompt.rectTransform.pivot = new Vector2(0.5f, 1f);
            prompt.rectTransform.sizeDelta = new Vector2(0f, 34f);
            prompt.rectTransform.anchoredPosition = Vector2.zero;

            return new Meter
            {
                Canvas = canvas,
                Rect = rect,
                Fill = fill,
                Alert = alert,
                Prompt = prompt
            };
        }

        private static Image CreateImage(string name, RectTransform parent, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(1f, 1f);
            rect.offsetMax = new Vector2(-1f, -1f);

            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text CreateText(string name, RectTransform parent, float size, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);

            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var text = go.AddComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.alignment = alignment;
            text.color = Color.white;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private static void SetTopStrip(RectTransform rect, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(0f, height);
            rect.anchoredPosition = Vector2.zero;
        }

        private void PositionMeter(Meter meter, Unit unit)
        {
            meter.Rect.position = unit.transform.position + _worldOffset;

            var cam = _worldCamera != null ? _worldCamera : Zombera.Core.CameraRegistry.Main;
            if (cam == null) return;

            var forward = meter.Rect.position - cam.transform.position;
            if (forward.sqrMagnitude <= 0.0001f) return;
            meter.Rect.rotation = Quaternion.LookRotation(forward.normalized, cam.transform.up);
        }

        private Color ColorFor(AwarenessState state)
        {
            switch (state)
            {
                case AwarenessState.Suspicious: return _suspiciousColor;
                case AwarenessState.Searching: return _searchingColor;
                case AwarenessState.Alerted: return _alertedColor;
                default: return _calmColor;
            }
        }
    }
}
