// ZomberaMain.G37.cs — Zero-collision Milestone G37 parity hook implementation (Horses & K9 Companion).
// Wires GodotHorseRidingSystem (Tier-1 Zombera.Riding) and GodotK9CompanionSystem into ZomberaMain.ParityHooks.

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotHorseRidingSystem _horseRiding = new();
        private readonly GodotK9CompanionSystem _k9Companion = new();

        public GodotHorseRidingSystem HorseRiding => _horseRiding;
        public GodotK9CompanionSystem K9Companion => _k9Companion;

        partial void InitParityG37()
        {
            _horseRiding.Initialize(this);
            _k9Companion.Initialize(this);
        }

        partial void TickParityG37(float dt)
        {
            if (_paused) return;
            _horseRiding.Update(dt);
            _k9Companion.Update(dt);
        }

        partial void InputParityG37(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (handled || !isPlaying) return;
            if (_horseRiding.HandleInput(@event, isPlaying)) { handled = true; return; }
            if (_k9Companion.HandleInput(@event, isPlaying)) handled = true;
        }

        partial void SmokeParityG37(ref bool allOk)
        {
            _horseRiding.RunSelfTest(out var gaitsOk, out var saddlebagOk, out var mountedBonus, out var trampleOk);
            _k9Companion.RunSelfTest(out var k9OrdersOk, out var scentTrackOk);
            var ok = gaitsOk && saddlebagOk && trampleOk && k9OrdersOk && scentTrackOk && mountedBonus >= 1.44f;
            var report = new CompanionsSelfTestReport(ok, gaitsOk, saddlebagOk, mountedBonus, trampleOk, k9OrdersOk, scentTrackOk);
            GD.Print(report.FormatSmokeLine());
            if (!ok) allOk = false;
        }

        partial void DisposeParityG37()
        {
            _horseRiding.Dispose();
            _k9Companion.Dispose();
        }
    }
}
