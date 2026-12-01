// ZomberaMain.G50.cs — Zero-conflict parity hooks for Milestone G50/A11 (owned Modular-Rig UMA-port
// 8-district zombie wardrobes + Tier-1 infection turning / animated corpse reanimation). Zero GPU.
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
            ZombieTurning.Initialize(this, AssetPaths, _worldScene);
        }

        partial void TickParityG50(float dt)
        {
            ZombieTurning?.Tick(dt);
        }

        partial void InputParityG50(InputEvent @event, bool isPlaying, ref bool handled)
        {
            // District selection and turning animation are sim-driven; no hotkey binding.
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
