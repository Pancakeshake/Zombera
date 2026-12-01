// ZomberaMain.G43.cs — zero-conflict parity hooks for the G43 wildlife / hunting / fishing lane.
using Godot;
using Zombera.GodotSpike.Wildlife;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotWildlifeAndFishingSystem WildlifeSystem { get; private set; }

        private Vector2 G43Focus => _camera?.TargetXZ ?? _cityCenter;

        partial void InitParityG43()
        {
            WildlifeSystem = new GodotWildlifeAndFishingSystem();
            WildlifeSystem.Initialize(this, _worldScene?.Terrain, _paths);
        }

        partial void TickParityG43(float dt) => WildlifeSystem?.Tick(G43Focus, dt);

        partial void InputParityG43(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || WildlifeSystem == null || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.O }) return;
            var focus = G43Focus;
            var carcass = WildlifeSystem.NearestCarcass(focus);
            if (carcass >= 0) WildlifeSystem.ButcherCarcass(carcass);
            else if (WildlifeSystem.CastFishingLine(new Vector3(focus.X, 0f, focus.Y))) { /* line cast; reel on next press */ }
            else WildlifeSystem.ReelFish();
            handled = true;
        }

        partial void SmokeParityG43(ref bool allOk)
        {
            var r = WildlifeSystem.RunHeadlessSelfTest();
            allOk &= r.Pass;
            GD.Print($"[Wildlife] SelfTest={(r.Pass ? "PASS" : "FAIL")} Species=10 Spawned={r.Spawned} " +
                     $"PreyFleeOk={r.PreyFleeOk} PredatorOk={r.PredatorOk} ButcherOk={r.ButcherOk} FishingOk={r.FishingOk}");
        }

        partial void DisposeParityG43() => WildlifeSystem?.Dispose();
    }
}
