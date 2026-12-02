// ZomberaMain.G60.cs — Zero-collision G60 ParityHook wiring for GodotPropPacksCatalog
// (Blender-exported interiors, workbenches, tools, lockers, fire & extra weapons GLB packs).
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotPropPacksCatalog _propPacks = new();
        public GodotPropPacksCatalog PropPacks => _propPacks;

        partial void InitParityG60() => _propPacks.EnsureInitialized(_paths);
        partial void TickParityG60(float dt) { }
        partial void InputParityG60(InputEvent @event, bool isPlaying, ref bool handled) { }
        partial void SmokeParityG60(ref bool allOk)
        {
            var rep = _propPacks.RunHeadlessSelfTest();
            GD.Print(rep.FormatSmokeLine());
            allOk &= rep.Ok;
        }
        partial void DisposeParityG60() => _propPacks.Dispose();
    }
}
