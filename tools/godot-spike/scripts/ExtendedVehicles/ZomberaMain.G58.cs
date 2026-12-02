// ZomberaMain.G58.cs — Milestone G58 parity-lane hooks for extended bought vehicles and military armor:
// helicopter flight, motorcycle lean, towable trailers, tram, construction truck, police interceptor and
// tank/APC combat. Own ExtendedVehicles/ folder so it never collides with ZomberaMain.cs/SmokeTests/ParityHooks.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotExtendedVehiclesSystem ExtendedVehicles { get; private set; }

        partial void InitParityG58()
        {
            ExtendedVehicles = new GodotExtendedVehiclesSystem();
            ExtendedVehicles.Initialize(this);
        }

        partial void TickParityG58(float dt) => ExtendedVehicles?.Tick(dt);

        partial void InputParityG58(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || ExtendedVehicles == null) return;
            if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.N })
            {
                ExtendedVehicles.ToggleSiren();
                GD.Print($"[ExtendedVehicles] Police siren {(ExtendedVehicles.SirenOn ? "ON" : "OFF")}");
                handled = true;
                return;
            }
            if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F })
            {
                ExtendedVehicles.FireCannon();
                GD.Print($"[ExtendedVehicles] Cannon fired Shells={ExtendedVehicles.ShellsFired} Roadblocks={ExtendedVehicles.RoadblockCount}");
                handled = true;
            }
        }

        partial void SmokeParityG58(ref bool allOk)
        {
            var result = (ExtendedVehicles ?? new GodotExtendedVehiclesSystem()).RunHeadlessSelfTest();
            GD.Print(result.FormatSmokeLine());
            allOk = allOk && result.Ok;
        }

        partial void DisposeParityG58()
        {
            ExtendedVehicles?.Dispose();
            ExtendedVehicles = null;
        }
    }
}
