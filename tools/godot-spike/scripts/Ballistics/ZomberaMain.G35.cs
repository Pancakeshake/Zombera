// ZomberaMain.G35.cs — Parity hook integration for Milestone G35 (Ranged Firearms,
// Ballistics, Tracers, Reloads, Cover Penetration & Horde Noise Aggro).

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private GodotFirearmsBallisticsSystem _ballistics;

        public GodotFirearmsBallisticsSystem Ballistics => _ballistics;

        partial void InitParityG35()
        {
            _ballistics = new GodotFirearmsBallisticsSystem();
            _ballistics.Initialize(this);
        }

        partial void TickParityG35(float dt) => _ballistics?.Tick(dt);

        partial void InputParityG35(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || _ballistics == null) return;
            if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
            if (key.Keycode == Key.R)
            {
                _ballistics.TryReload();
                handled = true;
            }
        }

        partial void SmokeParityG35(ref bool allOk)
        {
            if (_ballistics == null) { allOk = false; return; }
            var report = _ballistics.RunHeadlessSelfTest();
            GD.Print(report.FormatSmokeLine());
            allOk = allOk && report.Ok;
        }

        partial void DisposeParityG35()
        {
            _ballistics?.Dispose();
            _ballistics = null;
        }
    }
}
