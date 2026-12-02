// ZomberaMain.G50.cs — Zero-conflict parity hooks for Milestone G50/L13 (owned Modular-Rig UMA-port
// 8-district + 8-role zombie archetypes + Tier-1 infection turning / live progression & corpse reanimation).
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
            ZombieTurning?.Tick(dt, GoreSystem);
        }

        partial void InputParityG50(InputEvent @event, bool isPlaying, ref bool handled)
        {
            // District selection and turning animation are sim-driven; no hotkey binding.
        }

        partial void SmokeParityG50(ref bool allOk)
        {
            if (ZombieTurning == null)
            {
                GD.Print("[ZombieTurning] SelfTest=FAIL (null system)");
                GD.Print("[GoreTurning] SelfTest=FAIL Archetypes=0 FiveZoneSeverOk=False TurningStagesOk=False");
                allOk = false;
                return;
            }
            var result = ZombieTurning.RunHeadlessSelfTest();
            allOk &= result.Pass;
            GD.Print(result.FormatSmokeLine());

            var combined = ZombieTurning.RunGoreTurningSelfTest(GoreSystem);
            allOk &= combined.Ok;
            GD.Print(combined.FormatSmokeLine());
        }

        partial void DisposeParityG50()
        {
            ZombieTurning?.Dispose();
            ZombieTurning = null;
        }
    }
}
