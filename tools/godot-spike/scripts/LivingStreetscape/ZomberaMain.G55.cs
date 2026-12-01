// ZomberaMain.G55.cs — Parity hook binding for Milestone G55 (WorldBuilder 55-Stage Living Streetscape).
// Zero shared-file edits: binds exclusively to ZomberaMain.ParityHooks.cs partial hooks.

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotLivingStreetscapeSystem LivingStreetscape { get; private set; }

        partial void InitParityG55()
        {
            LivingStreetscape = new GodotLivingStreetscapeSystem();
            LivingStreetscape.Initialize(this, this);
        }

        partial void TickParityG55(float dt)
        {
            LivingStreetscape?.Tick(dt);
        }

        partial void InputParityG55(InputEvent @event, bool isPlaying, ref bool handled)
        {
            // No extra hotkey binding needed; queries exposed via LivingStreetscape API.
        }

        partial void SmokeParityG55(ref bool allOk)
        {
            if (LivingStreetscape == null)
            {
                GD.Print("[LivingStreetscape] SelfTest=FAIL Reason=NullSystem");
                allOk = false;
                return;
            }

            var r = LivingStreetscape.RunHeadlessSelfTest();
            GD.Print(
                $"[LivingStreetscape] SelfTest={(r.Pass ? "PASS" : "FAIL")} " +
                $"Signals={r.Signals} SignalLenses={r.SignalLenses} SignalFsmOk={r.SignalFsmOk} PowerOutageOk={r.PowerOutageOk} " +
                $"Signs={r.Signs} ReadableSigns={r.ReadableSigns} Pois={r.Pois} PowerSpans={r.PowerSpans}");
            if (!r.Pass) allOk = false;
        }

        partial void DisposeParityG55()
        {
            LivingStreetscape?.Dispose();
            LivingStreetscape = null;
        }
    }
}
