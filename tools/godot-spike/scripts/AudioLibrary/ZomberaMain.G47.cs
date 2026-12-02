// ZomberaMain.G47.cs — Milestone G47 + Lane L18 parity-lane hooks for the 10,275+ sound library,
// semantic SFX router, and spatial audio soundscape self-tests. Lives in its own subsystem folder
// so it never collides with ZomberaMain.cs / SmokeTests.cs / ParityHooks.cs.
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
            var spatialResult = GodotAudioBridge.RunHeadlessSelfTest(_soundLibrary);
            GD.Print(spatialResult.FormatSmokeLine());
            allOk = allOk && result.Ok && spatialResult.Ok;
        }

        partial void DisposeParityG47() => _soundLibrary?.Shutdown();
    }
}
