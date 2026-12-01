// ZomberaMain.G53.cs — Zero-conflict ParityHooks binding for Milestone G53
// (Procedural NPC Personalities, Skill-Checked Social Engine, Dynamic Recruitment & CrowdTalk).

using Godot;
using Zombera.GodotSpike.NpcSocial;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotNpcSocialAndRecruitSystem _npcSocial = new();
        private readonly GodotCrowdTalkOverlay _crowdTalkOverlay = new();
        private readonly GodotNpcSocialOverlay _npcSocialOverlay = new();

        public GodotNpcSocialAndRecruitSystem NpcSocial => _npcSocial;
        public GodotCrowdTalkOverlay CrowdTalkOverlay => _crowdTalkOverlay;
        public GodotNpcSocialOverlay NpcSocialOverlay => _npcSocialOverlay;

        partial void InitParityG53()
        {
            _npcSocial.Initialize(this);
            _crowdTalkOverlay.Initialize(this, _npcSocial);
            _npcSocialOverlay.Initialize(this, _npcSocial);
        }

        partial void TickParityG53(float dt)
        {
            _npcSocial.Tick(dt);
            var ptCtrl = _subsystems?.GameplaySystem as GodotPlaytestController;
            var isPlaying = ptCtrl?.IsMenuActive != true;
            var hideHud = HideHud || IsQaHudHidden;
            var playerPos = ResolveG53PlayerPos();
            _crowdTalkOverlay.Update(dt, isPlaying, hideHud);
            _npcSocialOverlay.UpdateHud(playerPos, isPlaying, hideHud);
        }

        partial void InputParityG53(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (handled) return;
            if (_npcSocialOverlay.HandleInput(@event, isPlaying, ResolveG53PlayerPos()))
            {
                handled = true;
                return;
            }

            if (!isPlaying || @event is not InputEventKey key || !key.Pressed || key.Echo)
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
            var res = _npcSocial.RunHeadlessSelfTest(_crowdTalkOverlay, _npcSocialOverlay);
            GD.Print(res.FormatSmokeLine());
            if (!res.Ok) allOk = false;
        }

        partial void DisposeParityG53()
        {
            _npcSocialOverlay.Dispose();
            _crowdTalkOverlay.Dispose();
            _npcSocial.Dispose();
        }

        private Vector3 ResolveG53PlayerPos()
        {
            var p = _lastFrame?.Player;
            var x = p?.X ?? _camera.TargetXZ.X;
            var z = p?.Z ?? _camera.TargetXZ.Y;
            var y = _worldScene?.Terrain != null ? _worldScene.Terrain.Sample(x, z) : 0f;
            return new Vector3(x, y, z);
        }
    }
}
