// Scope: pure click decision for SfxUiClickDetector. No Unity types, so every branch is unit-testable offline.

namespace Zombera.Audio
{
    /// <summary>
    ///     The one-click rule: a press is recorded only on a live, interactable Button during gameplay, and a
    ///     release plays only when it lands on that same Button, still live and interactable. A press that starts
    ///     on A and ends on B, a release with no press, a disabled Button and a non-gameplay frame all play nothing.
    /// </summary>
    public static class SfxUiClickRules
    {
        public static bool ShouldRecordPress(bool gameplayActive, bool buttonActive, bool interactable)
        {
            return gameplayActive && buttonActive && interactable;
        }

        public static bool ShouldPlayOnRelease(bool hasPress, int pressedButtonId, int releasedButtonId,
            bool buttonActive, bool interactable, bool gameplayActive)
        {
            if (!gameplayActive || !hasPress || pressedButtonId == 0) return false;
            if (releasedButtonId == 0 || releasedButtonId != pressedButtonId) return false;
            return buttonActive && interactable;
        }
    }
}
