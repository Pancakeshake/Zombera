// ZomberaMain.G31.cs — Zero-collision G31 ParityHook wiring for GodotEnterableBuildingSystem
// (seamless enterable streamed buildings: doors, windows, barricading & on-demand roof cutaway).

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotEnterableBuildingSystem _enterableBuildings = new();

        public GodotEnterableBuildingSystem EnterableBuildings => _enterableBuildings;

        partial void InitParityG31() => _enterableBuildings.Initialize(this);

        partial void TickParityG31(float dt) => _enterableBuildings.Tick(dt);

        partial void InputParityG31(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || @event is not InputEventKey key || !key.Pressed || key.Echo) return;
            var pt = _subsystems?.GameplaySystem as GodotPlaytestController;
            if (pt != null && (pt.IsBuildModeActive || pt.LootPanel.IsOpen || pt.CrimsonUi.ActivePanelIndex >= 0)) return;

            if (key.Keycode == Key.F)
            {
                if (_enterableBuildings.TryHandleInteractKey(key.ShiftPressed, out _))
                    handled = true;
            }
            else if (key.Keycode == Key.G)
            {
                if (_enterableBuildings.TryHandleSmashWindowKey(out _))
                    handled = true;
            }
        }

        partial void SmokeParityG31(ref bool allOk)
        {
            var rep = _enterableBuildings.RunHeadlessSelfTest();
            GD.Print(rep.FormatSmokeLine());
            allOk &= rep.Ok;
        }

        partial void DisposeParityG31() => _enterableBuildings.Dispose();
    }
}
