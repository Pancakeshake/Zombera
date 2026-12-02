// ZomberaMain.G52.cs — Milestone G52 parity-lane hooks for bill-driven workbenches, quality tiers,
// prop salvaging, and base claim/storage. Lives in its own Workbenches/ folder so it never collides
// with ZomberaMain.cs / SmokeTests.cs / ParityHooks.cs.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotWorkbenchesAndSalvageSystem Workbenches { get; private set; }
        private bool _workbenchesAuto = true;

        partial void InitParityG52()
        {
            Workbenches = new GodotWorkbenchesAndSalvageSystem();
            Workbenches.Initialize(this);
            Workbenches.AddCraftBill(WorkbenchStation.AmmoPress, "9mm_ammo", 20, BillMode.DoUntilYouHave);
        }

        partial void TickParityG52(float dt)
        {
            if (Workbenches == null) return;
            var powered = Fortifications?.IsInitialized == true
                ? Fortifications.IsPowered
                : (UtilitiesSystem?.Grid?.PowerGridActive ?? true);
            Workbenches.SetGeneratorPowered(powered);
            if (_workbenchesAuto) Workbenches.Tick(dt);
        }

        partial void InputParityG52(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || Workbenches == null) return;
            if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.J })
            {
                _workbenchesAuto = !_workbenchesAuto;
                GD.Print($"[Workbenches] AutoCraft={(_workbenchesAuto ? "ON" : "OFF")} Crafted={Workbenches.ItemsCrafted} LastQuality={Workbenches.LastQuality}");
                handled = true;
            }
        }

        partial void SmokeParityG52(ref bool allOk)
        {
            var result = (Workbenches ?? new GodotWorkbenchesAndSalvageSystem()).RunHeadlessSelfTest();
            GD.Print(result.FormatSmokeLine());
            allOk = allOk && result.Ok;
        }

        partial void DisposeParityG52() { Workbenches?.Dispose(); Workbenches = null; }
    }
}
