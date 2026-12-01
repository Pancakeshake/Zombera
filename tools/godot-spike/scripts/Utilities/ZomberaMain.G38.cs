using Godot;

namespace Zombera.GodotSpike
{
    // G38 parity lane: 3D power grid, multi-stage farming, Day-X utility shutoffs. Zero-conflict partial hooks only.
    public partial class ZomberaMain
    {
        public GodotPowerAndFarmingSystem UtilitiesSystem { get; private set; }

        partial void InitParityG38()
        {
            UtilitiesSystem = new GodotPowerAndFarmingSystem();
            UtilitiesSystem.Initialize(this, new Vector3((float)_cityCenter.X, 0f, (float)_cityCenter.Y));
        }

        partial void TickParityG38(float dt)
        {
            UtilitiesSystem?.Tick(dt, _lastFrame?.SimHours ?? 0f, _lastFrame?.DayNumber ?? 1, _weather);
        }

        partial void InputParityG38(InputEvent @event, bool isPlaying, ref bool handled) { }

        partial void SmokeParityG38(ref bool allOk)
        {
            var r = UtilitiesSystem?.RunHeadlessSelfTest() ?? default;
            GD.Print($"[Utilities] SelfTest={(r.Pass ? "PASS" : "FAIL")} PowerNodes={r.PowerNodes} " +
                     $"SolarOk={r.SolarOk} CropHarvestOk={r.CropHarvestOk} RainWaterOk={r.RainWaterOk} ShutoffOk={r.ShutoffOk}");
            allOk &= r.Pass;
        }

        partial void DisposeParityG38()
        {
            UtilitiesSystem?.Dispose();
            UtilitiesSystem = null;
        }
    }
}
