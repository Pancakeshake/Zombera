// ZomberaMain.G57.cs — Zero-collision G57 parity hook wiring for Production Co-op Resilience
// (direct-control leases, resource locks, reconnect grace, AOI filtering, speed/pause voting)
// and customizable keybind remapping persistence.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotCoopResilienceSystem _coopResilience = new();
        private readonly GodotKeybindRemappingService _keybinds = new();

        public GodotCoopResilienceSystem CoopResilience => _coopResilience;
        public GodotKeybindRemappingService Keybinds => _keybinds;

        partial void InitParityG57()
        {
            _coopResilience.Initialize();
            _keybinds.LoadFromDisk();
        }

        partial void TickParityG57(float dt)
        {
            var p = _lastFrame?.Player;
            var centerXZ = p != null ? new Vector2(p.X, p.Z) : _camera.TargetXZ;
            _coopResilience.UpdatePeerAoiCenter(1, centerXZ);
            _coopResilience.Tick(dt);
        }

        partial void InputParityG57(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || @event is not InputEventKey { Pressed: true, Echo: false } key)
                return;
            if (key.Keycode == Key.P && key.CtrlPressed)
            {
                float next = _coopResilience.EffectiveSimScale <= 0.01f ? 1.0f : 0.0f;
                _coopResilience.CastSpeedVote(1, next);
                handled = true;
            }
        }

        partial void SmokeParityG57(ref bool allOk)
        {
            var res = _coopResilience.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            allOk &= res.Ok;
        }

        partial void DisposeParityG57()
        {
            _coopResilience.Clear();
        }
    }
}
