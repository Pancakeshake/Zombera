// ZomberaMain.G59.cs — Zero-conflict ParityHooks binding for Milestone G59
// (Urban Buildings, Doors, Road Props, Shipping Containers, Ladders & Scaffolds GLB Catalog).

using Godot;
using Zombera.GodotSpike.UrbanAssetBatch;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotUrbanPacksCatalog _urbanPacks = new();

        public GodotUrbanPacksCatalog UrbanPacks => _urbanPacks;

        partial void InitParityG59()
        {
            _urbanPacks.EnsureInitialized(_paths);
        }

        partial void TickParityG59(float dt) { }

        partial void InputParityG59(InputEvent @event, bool isPlaying, ref bool handled) { }

        partial void SmokeParityG59(ref bool allOk)
        {
            var res = _urbanPacks.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            if (!res.Ok) allOk = false;
        }

        partial void DisposeParityG59()
        {
            _urbanPacks.Dispose();
            GodotPackGlbCache.ClearCache();
        }
    }
}
