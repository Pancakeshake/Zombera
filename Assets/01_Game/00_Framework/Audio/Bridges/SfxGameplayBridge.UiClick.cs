// Scope: UI.Click for in-game uGUI Buttons. The detector is a plain C# object; the bridge owns cue resolution and
// 2D playback, so a click is exactly one sound. MainMenu/CharacterCreator are outside GameplayActive().

namespace Zombera.Audio
{
    public sealed partial class SfxGameplayBridge
    {
        private const string TagUiClick = "ui.click";

        private readonly SfxUiClickDetector _uiClick = new();

        private void TickUiClick()
        {
            if (!_uiClick.Tick(GameplayActive())) return;
            var cue = Resolve(SfxCueKind.UiClick);
            if (cue == null) return;
            var service = ResolveService();
            if (service != null) service.Play2D(cue, TagUiClick);
        }
    }
}
