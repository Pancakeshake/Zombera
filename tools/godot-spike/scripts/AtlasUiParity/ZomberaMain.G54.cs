// ZomberaMain.G54.cs — zero-conflict parity hooks for the G54 Atlas UI: fog-of-war, art catalog, portrait studio.
using Godot;
using Zombera.GodotSpike.AtlasUiParity;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotFogOfWarDiscoveryGrid _fogOfWar = new();
        private readonly GodotArtIconsAndPortraitStudio _artAndPortraits = new();

        public GodotFogOfWarDiscoveryGrid FogOfWar => _fogOfWar;
        public GodotArtIconsAndPortraitStudio ArtAndPortraits => _artAndPortraits;

        partial void InitParityG54()
        {
            _artAndPortraits.ScanAndCache();
            _fogOfWar.RevealAround(_cityCenter);
        }

        partial void TickParityG54(float dt)
        {
            _fogOfWar.BeginVisibilityFrame();
            var p = _lastFrame?.Player;
            _fogOfWar.RevealAround(p != null ? new Vector2(p.X, p.Z) : (_camera?.TargetXZ ?? _cityCenter));
        }

        partial void SmokeParityG54(ref bool allOk)
        {
            var r = _artAndPortraits.RunHeadlessSelfTest();
            allOk &= r.Pass;
            GD.Print($"[AtlasUiParity] SelfTest={(r.Pass ? "PASS" : "FAIL")} FogCells={r.FogCells} FogSaveOk={r.FogSaveOk} " +
                     $"BuildingIcons={r.BuildingIcons} UiTextures={r.UiTextures} LoadingScreens={r.LoadingScreens} PortraitStudioOk={r.PortraitStudioOk}");
        }

        partial void DisposeParityG54()
        {
            _artAndPortraits.Dispose();
        }
    }
}
