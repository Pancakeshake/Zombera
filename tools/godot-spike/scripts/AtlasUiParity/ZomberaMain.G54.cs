// ZomberaMain.G54.cs — zero-conflict parity hooks for the G54 Atlas UI: fog-of-war, art catalog, portrait studio.
using Godot;
using Zombera.GodotSpike.AtlasUiParity;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotFogOfWarDiscoveryGrid _fogOfWar = new();
        private readonly GodotArtIconsAndPortraitStudio _artAndPortraits = new();
        private readonly GodotTacticalLineOfSightSystem _tacticalVision = new();

        public GodotFogOfWarDiscoveryGrid FogOfWar => _fogOfWar;
        public GodotArtIconsAndPortraitStudio ArtAndPortraits => _artAndPortraits;
        public GodotTacticalLineOfSightSystem TacticalVision => _tacticalVision;

        partial void InitParityG54()
        {
            _artAndPortraits.ScanAndCache();
            _fogOfWar.RevealAround(_cityCenter);
            _tacticalVision.Initialize(this);
        }

        partial void TickParityG54(float dt)
        {
            _tacticalVision.Update(dt, _lastFrame);
            _fogOfWar.BeginVisibilityFrame();
            var obs = _tacticalVision.IsVisionFilterActive
                ? _tacticalVision.ActiveObserverXZ
                : (_lastFrame?.Player != null ? new Vector2(_lastFrame.Player.X, _lastFrame.Player.Z) : (_camera?.TargetXZ ?? _cityCenter));
            _fogOfWar.RevealAround(obs);
        }

        partial void SmokeParityG54(ref bool allOk)
        {
            var los = _tacticalVision.RunHeadlessSelfTest();
            allOk &= los.Pass;
            GD.Print(los.FormatSmokeLine());

            var r = _artAndPortraits.RunHeadlessSelfTest();
            allOk &= r.Pass;
            GD.Print($"[AtlasUiParity] SelfTest={(r.Pass ? "PASS" : "FAIL")} FogCells={r.FogCells} FogSaveOk={r.FogSaveOk} " +
                     $"BuildingIcons={r.BuildingIcons} UiTextures={r.UiTextures} LoadingScreens={r.LoadingScreens} PortraitStudioOk={r.PortraitStudioOk}");
        }

        partial void DisposeParityG54()
        {
            _tacticalVision.Dispose();
            _artAndPortraits.Dispose();
        }
    }
}
