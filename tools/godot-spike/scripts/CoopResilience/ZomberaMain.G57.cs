// ZomberaMain.G57.cs — Zero-collision G57 parity hook wiring for Production Co-op Resilience
// (direct-control leases, resource locks, reconnect grace, AOI filtering, speed/pause voting),
// Crimson Co-op Status HUD Pill, and 25-action Remappable Keybinds UI panel ([Shift+K]).
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotCoopResilienceSystem _coopResilience = new();
        private readonly GodotKeybindRemappingService _keybinds = new();
        private GodotCoopStatusHudPill _coopStatusPill;
        private GodotKeybindsUiPanel _keybindsPanel;

        public GodotCoopResilienceSystem CoopResilience => _coopResilience;
        public GodotKeybindRemappingService Keybinds => _keybinds;
        public GodotCoopStatusHudPill CoopStatusPill => _coopStatusPill;
        public GodotKeybindsUiPanel KeybindsPanel => _keybindsPanel;

        partial void InitParityG57()
        {
            _coopResilience.Initialize();
            _keybinds.LoadFromDisk();

            _coopStatusPill = new GodotCoopStatusHudPill();
            _coopStatusPill.Initialize(this, _coopResilience);

            _keybindsPanel = new GodotKeybindsUiPanel();
            _keybindsPanel.Initialize(this, _keybinds);
            _coopStatusPill.ToggleKeybindsRequested += () => _keybindsPanel?.Toggle();
        }

        partial void TickParityG57(float dt)
        {
            var p = _lastFrame?.Player;
            var centerXZ = p != null ? new Vector2(p.X, p.Z) : _camera.TargetXZ;
            _coopResilience.UpdatePeerAoiCenter(1, centerXZ);
            _coopResilience.Tick(dt);
            _coopStatusPill?.Tick(dt);
        }

        partial void InputParityG57(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (@event is not InputEventKey { Pressed: true, Echo: false } key) return;
            if (_keybindsPanel is { IsOpen: true } && _keybindsPanel.HandleKeyEvent(key))
            {
                handled = true;
                return;
            }
            if (!isPlaying || handled) return;
            if (key.Keycode == Key.P && key.CtrlPressed)
            {
                float next = _coopResilience.EffectiveSimScale <= 0.01f ? 1.0f : 0.0f;
                _coopResilience.CastSpeedVote(1, next);
                _coopStatusPill?.RefreshNow();
                handled = true;
            }
            else if (key.Keycode == Key.K && key.ShiftPressed && _keybindsPanel != null)
            {
                _keybindsPanel.Toggle();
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
            if (_coopStatusPill != null && GodotObject.IsInstanceValid(_coopStatusPill)) _coopStatusPill.QueueFree();
            if (_keybindsPanel != null && GodotObject.IsInstanceValid(_keybindsPanel)) _keybindsPanel.QueueFree();
            _coopStatusPill = null;
            _keybindsPanel = null;
        }
    }
}
