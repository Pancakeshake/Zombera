using System.Collections;
using UnityEngine;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     Open and close animation for the settings page.
    /// </summary>
    /// <remarks>
    ///     Split out of the controller because it is a self-contained concern: it touches the canvas group, the main
    ///     frame and the navigation buttons, and nothing about settings data. All of it runs on
    ///     <c>unscaledDeltaTime</c>, so a paused or time-scaled game cannot leave the page frozen half-way open.
    /// </remarks>
    public partial class SettingsPageController
    {
        [Header("Animation")]
        [SerializeField] private CanvasGroup _canvasGroup;
        [SerializeField] private RectTransform _mainFrame;

        private Coroutine _animationRoutine;
        private Vector2 _mainFrameDefaultPos;

        /// <summary>Vertical offset the frame starts from as it slides up into place.</summary>
        private const float OpenSlideOffset = 12f;

        private const float OpenDurationSeconds = 0.22f;
        private const float OpenFadeDurationSeconds = 0.2f;
        private const float CloseDurationSeconds = 0.15f;

        public void OpenSettings()
        {
            if (!gameObject.activeInHierarchy)
                gameObject.SetActive(true);

            if (_animationRoutine != null) StopCoroutine(_animationRoutine);
            _animationRoutine = StartCoroutine(OpenRoutine());
        }

        public void CloseSettings()
        {
            if (!gameObject.activeInHierarchy)
            {
                gameObject.SetActive(false);
                return;
            }

            if (_animationRoutine != null) StopCoroutine(_animationRoutine);
            _animationRoutine = StartCoroutine(CloseRoutine());
        }

        /// <summary>Captures the authored position once, so the slide always ends where the designer put it.</summary>
        private void CacheAnimationRestState()
        {
            if (_mainFrame != null) _mainFrameDefaultPos = _mainFrame.anchoredPosition;
        }

        private IEnumerator OpenRoutine()
        {
            if (_canvasGroup != null) _canvasGroup.alpha = 0;
            if (_mainFrame != null)
                _mainFrame.anchoredPosition = _mainFrameDefaultPos - new Vector2(0f, OpenSlideOffset);

            StartCoroutine(StaggeredNavFade());

            float elapsed = 0;
            while (elapsed < OpenDurationSeconds)
            {
                elapsed += Time.unscaledDeltaTime;

                if (_canvasGroup != null)
                    _canvasGroup.alpha = Mathf.Clamp01(elapsed / OpenFadeDurationSeconds);

                if (_mainFrame != null)
                {
                    var slideT = Mathf.Clamp01(elapsed / OpenDurationSeconds);
                    // Ease-out quad: fast into place, settling gently, which reads as intentional rather than stiff.
                    var easedT = 1f - (1f - slideT) * (1f - slideT);
                    _mainFrame.anchoredPosition = Vector2.Lerp(
                        _mainFrameDefaultPos - new Vector2(0f, OpenSlideOffset), _mainFrameDefaultPos, easedT);
                }

                yield return null;
            }

            if (_canvasGroup != null) _canvasGroup.alpha = 1;
            if (_mainFrame != null) _mainFrame.anchoredPosition = _mainFrameDefaultPos;
            _animationRoutine = null;
        }

        private IEnumerator CloseRoutine()
        {
            var startAlpha = _canvasGroup != null ? _canvasGroup.alpha : 1f;
            float elapsed = 0;

            while (elapsed < CloseDurationSeconds)
            {
                elapsed += Time.unscaledDeltaTime;

                if (_canvasGroup != null)
                    _canvasGroup.alpha = Mathf.Lerp(startAlpha, 0f, elapsed / CloseDurationSeconds);

                yield return null;
            }

            if (_canvasGroup != null) _canvasGroup.alpha = 0;
            gameObject.SetActive(false);
            _animationRoutine = null;
            OnHide?.Invoke();
        }

        /// <summary>Fades the category buttons in one after another, so the page assembles rather than appearing.</summary>
        private IEnumerator StaggeredNavFade()
        {
            if (_leftPanel == null) yield break;

            var navButtons = _leftPanel.GetComponentsInChildren<SettingsNavigationButton>(true);
            for (var i = 0; i < navButtons.Length; i++)
            {
                var group = EnsureCanvasGroup(navButtons[i].gameObject);
                if (group != null) group.alpha = 0;
            }

            for (var i = 0; i < navButtons.Length; i++)
            {
                StartCoroutine(FadeInCanvasGroup(EnsureCanvasGroup(navButtons[i].gameObject), 0.15f));
                yield return new WaitForSecondsRealtime(0.02f);
            }
        }

        private static CanvasGroup EnsureCanvasGroup(GameObject target)
        {
            if (target == null) return null;

            var group = target.GetComponent<CanvasGroup>();
            return group != null ? group : target.AddComponent<CanvasGroup>();
        }

        private static IEnumerator FadeInCanvasGroup(CanvasGroup group, float duration)
        {
            if (group == null) yield break;
            if (duration <= 0f) { group.alpha = 1f; yield break; }

            float elapsed = 0;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                group.alpha = Mathf.Clamp01(elapsed / duration);
                yield return null;
            }

            group.alpha = 1f;
        }
    }
}
