// ZomberaMain.G39.cs — Milestone G39 parity-lane hooks for stealth vision cones,
// the noise-ring HUD, surface footsteps and adaptive music. Lives in its own subsystem
// folder so it never collides with ZomberaMain.cs / SmokeTests.cs / ParityHooks.cs.
using Godot;

namespace Zombera.GodotSpike;

public partial class ZomberaMain
{
    public GodotStealthAndAdaptiveAudioSystem StealthAudio { get; private set; }

    partial void InitParityG39()
    {
        StealthAudio = new GodotStealthAndAdaptiveAudioSystem();
        StealthAudio.Initialize(this);
    }

    partial void TickParityG39(float dt) => StealthAudio?.Tick(dt);

    partial void InputParityG39(InputEvent @event, bool isPlaying, ref bool handled)
    {
        if (!isPlaying || handled || StealthAudio == null) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.C })
        {
            StealthAudio.ToggleCrouch();
            handled = true;
        }
    }

    partial void SmokeParityG39(ref bool allOk)
    {
        var result = new GodotStealthAndAdaptiveAudioSystem().RunHeadlessSelfTest();
        GD.Print(result.FormatSmokeLine());
        allOk = allOk && result.Ok;
    }

    partial void DisposeParityG39() => StealthAudio?.Dispose();
}
