// ZomberaMain.G50.cs — Zero-conflict parity hooks for Milestone G50 (owned Modular-Rig UMA-port
// district zombie archetypes + Tier-1 infection turning / corpse reanimation). Zero GPU.
using Godot;
using Zombera.GodotSpike.ZombieTurning;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotZombieTurningAndArchetypesSystem ZombieTurning { get; private set; }

        partial void InitParityG50()
        {
            ZombieTurning = new GodotZombieTurningAndArchetypesSystem();
            ZombieTurning.Initialize(AssetPaths);
        }

        partial void TickParityG50(float dt)
        {
            // Turning lifecycle is event/sim-time driven (ScheduleTurn + CollectReanimated); no per-frame work.
        }

        partial void InputParityG50(InputEvent @event, bool isPlaying, ref bool handled)
        {
            // No hotkey; district selection and turning are sim-driven.
        }

        partial void SmokeParityG50(ref bool allOk)
        {
            if (ZombieTurning == null) { GD.Print("[ZombieTurning] SelfTest=FAIL (null system)"); allOk = false; return; }
            var result = ZombieTurning.RunHeadlessSelfTest();
            allOk &= result.Pass;
            GD.Print(result.FormatSmokeLine());
        }

        partial void DisposeParityG50()
        {
            ZombieTurning?.Dispose();
            ZombieTurning = null;
        }
    }
}
