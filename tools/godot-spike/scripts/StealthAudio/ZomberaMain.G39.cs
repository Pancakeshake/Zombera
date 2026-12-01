// ZomberaMain.G39.cs — Milestone G39 (Lane A15) parity-lane hooks for 3D stealth crouch
// noise-ring, zombie '?'/'!' awareness pips, 6-surface G47 footstep routing, smooth dB
// adaptive music crossfader, and compact Crimson Stealth HUD pill.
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

    partial void TickParityG39(float dt)
    {
        if (StealthAudio == null) return;
        var ptCtrl = _subsystems?.GameplaySystem as GodotPlaytestController;
        bool isPlaying = ptCtrl?.IsMenuActive != true;
        StealthAudio.Tick(dt, isPlaying, HideHud || IsQaHudHidden);
    }

    partial void InputParityG39(InputEvent @event, bool isPlaying, ref bool handled)
    {
        if (!isPlaying || handled || StealthAudio == null) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.C, CtrlPressed: false, AltPressed: false })
        {
            StealthAudio.ToggleCrouch();
            handled = true;
        }
    }

    partial void SmokeParityG39(ref bool allOk)
    {
        var sys = StealthAudio ?? new GodotStealthAndAdaptiveAudioSystem();
        var result = sys.RunSelfTest();
        GD.Print(result.FormatSmokeLine());
        allOk = allOk && result.Ok;
    }

    partial void DisposeParityG39() => StealthAudio?.Dispose();
}
