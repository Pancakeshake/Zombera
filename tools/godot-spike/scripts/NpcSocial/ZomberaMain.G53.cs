// ZomberaMain.G53.cs — Zero-conflict ParityHooks binding for Milestone G53
// (Procedural NPC Personalities, Skill-Checked Social Engine, Dynamic Recruitment & CrowdTalk).

using Godot;
using Zombera.GodotSpike.NpcSocial;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotNpcSocialAndRecruitSystem _npcSocial = new();

        public GodotNpcSocialAndRecruitSystem NpcSocial => _npcSocial;

        partial void InitParityG53()
        {
            _npcSocial.Initialize(this);
        }

        partial void TickParityG53(float dt)
        {
            _npcSocial.Tick(dt);
        }

        partial void InputParityG53(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || @event is not InputEventKey key || !key.Pressed || key.Echo)
                return;

            if (key.ShiftPressed && key.Keycode == Key.G)
            {
                var bubble = _npcSocial.EmitContextualCrowdTalk();
                if (bubble != null)
                    GD.Print($"[CrowdTalk] {bubble.SpeakerName} ({bubble.Topic}): \"{bubble.Text}\"");
                handled = true;
            }
        }

        partial void SmokeParityG53(ref bool allOk)
        {
            var res = _npcSocial.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            if (!res.Ok) allOk = false;
        }

        partial void DisposeParityG53()
        {
            _npcSocial.Dispose();
        }
    }
}
