// ZomberaMain.G45.cs — Milestone G45 parity-lane hooks for the [F7] automated squad-job scheduler
// and Kenshi skills/perks. Lives in its own SquadJobs/ folder so it never collides with
// ZomberaMain.cs / SmokeTests.cs / ParityHooks.cs.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotSquadJobsAndSkillsSystem SquadJobs { get; private set; }
        private bool _squadJobsAuto = true;

        partial void InitParityG45()
        {
            SquadJobs = new GodotSquadJobsAndSkillsSystem();
            SquadJobs.Initialize(this);
            SquadJobs.AddMember("squad_0"); SquadJobs.AddMember("squad_1");
            SquadJobs.AddMember("squad_2"); SquadJobs.AddMember("squad_3");
            SquadJobs.SetPriority("squad_0", SquadJobType.GuardGate, 1);
            SquadJobs.SetPriority("squad_1", SquadJobType.HealWounded, 1);
            SquadJobs.SetPriority("squad_2", SquadJobType.RefuelGenerator, 1);
            SquadJobs.SetPriority("squad_3", SquadJobType.FarmCrops, 1);
            SquadJobs.AwardSkillXp("squad_0", SquadSkill.Firearms, 280f);
            SquadJobs.AwardSkillXp("squad_1", SquadSkill.Medical, 340f);
            SquadJobs.AwardSkillXp("squad_2", SquadSkill.Mechanics, 260f);
            SquadJobs.AwardSkillXp("squad_3", SquadSkill.Athletics, 220f);
            SquadJobs.SetCamp(fuel: 0.3f, crops: 6, wounded: 1, loot: 3);
        }

        partial void TickParityG45(float dt) { if (_squadJobsAuto) SquadJobs?.Tick(dt); }

        partial void InputParityG45(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || SquadJobs == null) return;
            if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F7 })
            {
                _squadJobsAuto = !_squadJobsAuto;
                GD.Print($"[SquadJobs] AutoScheduler={(_squadJobsAuto ? "ON" : "OFF")} Completed={SquadJobs.CompletedJobs}");
                handled = true;
            }
        }

        partial void SmokeParityG45(ref bool allOk)
        {
            var result = new GodotSquadJobsAndSkillsSystem().RunHeadlessSelfTest();
            GD.Print(result.FormatSmokeLine());
            allOk = allOk && result.Ok;
        }

        partial void DisposeParityG45() => SquadJobs = null;
    }
}
