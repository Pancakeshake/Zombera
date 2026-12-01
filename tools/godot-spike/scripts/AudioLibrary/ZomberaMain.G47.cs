// ZomberaMain.G47.cs — Milestone G47 parity-lane hooks for the ThirdParty sound library +
// semantic SFX router. Lives in its own subsystem folder so it never collides with
// ZomberaMain.cs / SmokeTests.cs / ParityHooks.cs.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private GodotSoundLibraryRouter _soundLibrary;
        public GodotSoundLibraryRouter SoundLibrary => _soundLibrary;

        partial void InitParityG47()
        {
            _soundLibrary = new GodotSoundLibraryRouter();
            _soundLibrary.Initialize(this);
        }

        partial void TickParityG47(float dt) { }

        partial void InputParityG47(InputEvent @event, bool isPlaying, ref bool handled) { }

        partial void SmokeParityG47(ref bool allOk)
        {
            if (_soundLibrary == null)
            {
                _soundLibrary = new GodotSoundLibraryRouter();
                _soundLibrary.Initialize(this);
            }
            var result = _soundLibrary.RunHeadlessSelfTest();
            GD.Print(result.FormatSmokeLine());
            allOk = allOk && result.Ok;
        }

        partial void DisposeParityG47() => _soundLibrary?.Shutdown();
    }
}
