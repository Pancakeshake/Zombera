// ZomberaMain.G36.cs — Parity lane G36 hook implementation wiring Faction Outposts,
// Roaming Patrols, Branching NPC Dialogue Overlay, and Wanted/Prison/Bail escalation
// into ZomberaMain without touching any shared core files.

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotFactionPatrolAndWantedSystem _factionsWanted = new();
        private readonly GodotNpcDialogueOverlay _npcDialogueOverlay = new();

        public GodotFactionPatrolAndWantedSystem FactionsWanted => _factionsWanted;
        public GodotNpcDialogueOverlay NpcDialogueOverlay => _npcDialogueOverlay;

        partial void InitParityG36()
        {
            _factionsWanted.Initialize(this, _worldScene, _simHost, _cityCenter);
            _npcDialogueOverlay.Initialize(
                this,
                _factionsWanted,
                _paths?.RepoRoot ?? @"A:\Zombera",
                factionId => NpcSocialOverlay?.OpenForFaction(factionId));
        }

        partial void TickParityG36(float dt)
        {
            var playerPos = ResolveG36PlayerPos();
            var ptCtrl = _subsystems?.GameplaySystem as GodotPlaytestController;
            var isPlaying = ptCtrl?.IsMenuActive != true;
            _factionsWanted.Tick(dt, playerPos, _worldLoot);
            _npcDialogueOverlay.UpdateHud(dt, playerPos, isPlaying, HideHud || IsQaHudHidden);
        }

        partial void InputParityG36(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (handled) return;
            if (_npcDialogueOverlay.HandleInput(@event, isPlaying, ResolveG36PlayerPos()))
                handled = true;
        }

        partial void SmokeParityG36(ref bool allOk)
        {
            var report = _factionsWanted.RunHeadlessSelfTest(_npcDialogueOverlay);
            GD.Print(report.FormatSmokeLine());
            if (!report.Ok) allOk = false;
        }

        partial void DisposeParityG36()
        {
            _npcDialogueOverlay.Dispose();
            _factionsWanted.Dispose();
        }

        private Vector3 ResolveG36PlayerPos()
        {
            var p = _lastFrame?.Player;
            var x = p?.X ?? _camera.TargetXZ.X;
            var z = p?.Z ?? _camera.TargetXZ.Y;
            var y = _worldScene?.Terrain != null ? _worldScene.Terrain.Sample(x, z) : 0f;
            return new Vector3(x, y, z);
        }
    }
}
