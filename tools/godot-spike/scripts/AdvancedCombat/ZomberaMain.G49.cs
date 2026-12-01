// ZomberaMain.G49.cs — Zero-collision G49 ParityHook wiring for GodotAdvancedCombatSystem
// (bows/crossbows + mounted bow, grenades/RPG explosives, deployed base traps, shield parry & shell casings).

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotAdvancedCombatSystem _advancedCombat = new();

        public GodotAdvancedCombatSystem AdvancedCombat => _advancedCombat;

        partial void InitParityG49() => _advancedCombat.Initialize(this);

        partial void TickParityG49(float dt) => _advancedCombat.Tick(dt);

        partial void InputParityG49(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || @event is not InputEventKey key || !key.Pressed || key.Echo || !key.AltPressed) return;
            var p = _lastFrame?.Player;
            var origin = new Vector3(p?.X ?? _cityCenter.X, (_worldScene?.Terrain?.Sample(p?.X ?? _cityCenter.X, p?.Z ?? _cityCenter.Y) ?? 0f) + 1.4f, p?.Z ?? _cityCenter.Y);
            var fwd = _camera.Camera != null ? -_camera.Camera.GlobalBasis.Z : Vector3.Forward;

            if (key.Keycode == Key.C) { _advancedCombat.DrawAndFireBow(origin, fwd, 1f, false, isCrossbow: true); handled = true; }
            else if (key.Keycode == Key.R) { _advancedCombat.LaunchExplosive(origin, fwd, isRpg: true); handled = true; }
            else if (key.Keycode == Key.B) { _advancedCombat.DeployTrap(origin + fwd * 2f, DeployedTrapKind.BearTrap); handled = true; }
            else if (key.Keycode == Key.S)
            {
                if (_advancedCombat.ShieldState.ShieldActive) _advancedCombat.EndShieldBlock();
                else _advancedCombat.BeginShieldBlock();
                handled = true;
            }
        }

        partial void SmokeParityG49(ref bool allOk)
        {
            var rep = _advancedCombat.RunHeadlessSelfTest();
            GD.Print(rep.FormatSmokeLine());
            allOk &= rep.Ok;
        }

        partial void DisposeParityG49() => _advancedCombat.Dispose();
    }
}
