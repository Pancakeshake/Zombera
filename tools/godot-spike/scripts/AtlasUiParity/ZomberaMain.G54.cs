// ZomberaMain.G54.cs — zero-conflict parity hooks for the G54 Atlas UI: fog-of-war, art catalog, portrait studio.
using Godot;
using Zombera.GodotSpike.AtlasUiParity;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotFogOfWarDiscoveryGrid FogOfWar { get; private set; }
        public GodotArtIconsAndPortraitStudio ArtAndPortraits { get; private set; }

        partial void InitParityG54()
        {
            FogOfWar = new GodotFogOfWarDiscoveryGrid();
            ArtAndPortraits = new GodotArtIconsAndPortraitStudio();
            ArtAndPortraits.ScanAndCache();
        }

        partial void TickParityG54(float dt)
        {
            if (FogOfWar == null) return;
            FogOfWar.BeginVisibilityFrame();
            // Player sight; squadmates/safehouse/waypoints feed the same RevealAround as those systems report positions.
            FogOfWar.RevealAround(_camera?.TargetXZ ?? _cityCenter);
        }

        partial void SmokeParityG54(ref bool allOk)
        {
            var r = (ArtAndPortraits ?? new GodotArtIconsAndPortraitStudio()).RunHeadlessSelfTest();
            allOk &= r.Pass;
            GD.Print($"[AtlasUiParity] SelfTest={(r.Pass ? "PASS" : "FAIL")} FogCells={r.FogCells} FogSaveOk={r.FogSaveOk} " +
                     $"BuildingIcons={r.BuildingIcons} UiTextures={r.UiTextures} LoadingScreens={r.LoadingScreens} PortraitStudioOk={r.PortraitStudioOk}");
        }

        partial void DisposeParityG54()
        {
            ArtAndPortraits?.Dispose();
            ArtAndPortraits = null;
            FogOfWar = null;
        }
    }
}
