// ZomberaMain.G51.cs — Zero-collision G51 parity hook wiring for Fence Vaulting,
// Broken-Window & Ladder Traversal, Vehicle Hotwiring, Weld-On Armor Plates, and Rider IK.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotTraversalAndVehicleModsSystem _traversalVehicles = new();

        public GodotTraversalAndVehicleModsSystem TraversalVehicles => _traversalVehicles;

        partial void InitParityG51()
        {
            _traversalVehicles.Initialize(this, _cityCenter);
        }

        partial void TickParityG51(float dt)
        {
            _traversalVehicles.Tick(dt, ResolveG51PlayerPos());
        }

        partial void InputParityG51(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || @event is not InputEventKey { Pressed: true, Echo: false } key)
                return;

            var pos = ResolveG51PlayerPos();
            if (key.Keycode == Key.Space && _traversalVehicles.TryHandleSpaceVaultOrClimb(pos, ResolveG51Forward()))
            {
                handled = true;
            }
            else if (key.Keycode == Key.H && _traversalVehicles.TryHandleHotwireKey(pos, mechanicsSkill: 35))
            {
                handled = true;
            }
            else if (key.Keycode == Key.W && key.AltPressed)
            {
                int scrap = 6;
                if (_traversalVehicles.TryWeldNextArmorOnNearest(pos, ref scrap, smithingSkill: 35))
                    handled = true;
            }
        }

        partial void SmokeParityG51(ref bool allOk)
        {
            var res = _traversalVehicles.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            allOk &= res.Ok;
        }

        partial void DisposeParityG51()
        {
            _traversalVehicles.Dispose();
        }

        private Vector3 ResolveG51PlayerPos()
        {
            var p = _lastFrame?.Player;
            float x = p?.X ?? _camera.TargetXZ.X;
            float z = p?.Z ?? _camera.TargetXZ.Y;
            var terrain = _worldScene?.Terrain;
            var surface = (_subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            float y = surface != null ? surface.SampleGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);
            return new Vector3(x, y, z);
        }

        private Vector3 ResolveG51Forward()
        {
            var p = _lastFrame?.Player;
            if (p != null) return new Vector3(Mathf.Sin(p.Yaw), 0f, Mathf.Cos(p.Yaw));
            return Vector3.Forward;
        }
    }
}
