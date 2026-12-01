// ZomberaMain.G42.cs — Zero-collision G42 ParityHook wiring for GodotBoughtAssetCatalog
// (bought licensed Unity assets GLB catalog & .res mesh cache: Horses, Animals, Weapons, Military Outposts).

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotBoughtAssetCatalog _boughtAssets = new();

        public GodotBoughtAssetCatalog BoughtAssets => _boughtAssets;

        partial void InitParityG42() => _boughtAssets.Initialize(_paths);

        partial void TickParityG42(float dt) { }

        partial void InputParityG42(InputEvent @event, bool isPlaying, ref bool handled) { }

        partial void SmokeParityG42(ref bool allOk)
        {
            var rep = _boughtAssets.RunHeadlessSelfTest();
            GD.Print(rep.FormatSmokeLine());
            allOk &= rep.Ok;
        }

        partial void DisposeParityG42() => _boughtAssets.Dispose();
    }
}
