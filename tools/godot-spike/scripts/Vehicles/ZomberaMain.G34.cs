// ZomberaMain.G34.cs — Zero-collision Milestone G34 parity hook wiring 4-wheel Jolt vehicle physics,
// trunk storage/maintenance (Tier-1 Zombera.Driving), and autonomous road traffic AI into ZomberaMain.

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotVehiclePhysicsController _vehiclePhysics = new();
        private readonly GodotAutonomousTrafficSystem _autonomousTraffic = new();

        public GodotVehiclePhysicsController VehiclePhysics => _vehiclePhysics;
        public GodotAutonomousTrafficSystem AutonomousTraffic => _autonomousTraffic;

        partial void InitParityG34()
        {
            _vehiclePhysics.Initialize(this, this);
            _autonomousTraffic.Initialize(this, this);
        }

        partial void TickParityG34(float dt)
        {
            var ptCtrl = _subsystems?.GameplaySystem as GodotPlaytestController;
            var isPlaying = ptCtrl?.IsMenuActive != true;
            _vehiclePhysics.Update(dt, isPlaying, _paused);
            if (!_paused)
                _autonomousTraffic.Update(dt, _camera.TargetXZ, _worldScene?.Terrain, _lastFrame, _vehiclePhysics);
        }

        partial void InputParityG34(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (handled) return;
            if (_vehiclePhysics.HandleInput(@event, isPlaying))
                handled = true;
        }

        partial void SmokeParityG34(ref bool allOk)
        {
            var terrain = _worldScene?.Terrain;
            var veh = _vehiclePhysics.RunSelfTest(terrain);
            var traf = _autonomousTraffic.RunSelfTest(terrain);
            var report = new VehiclesTrafficSelfTestReport(
                ok: veh.Ok && traf.Ok,
                wheels: veh.Wheels,
                speedMps: veh.SpeedMps,
                driftOk: veh.DriftOk,
                repairFuelOk: veh.RepairFuelOk,
                trunkOk: veh.TrunkOk,
                rammingOk: veh.RammingOk,
                trafficAgents: traf.AgentsCount,
                yieldOk: traf.YieldOk,
                error: (veh.Ok && traf.Ok) ? "" : $"veh={veh.Ok},traf={traf.Ok}");
            GD.Print(report.FormatSmokeLine());
            allOk &= report.Ok;
        }

        partial void DisposeParityG34()
        {
            _vehiclePhysics.Dispose();
            _autonomousTraffic.Dispose();
        }
    }
}
