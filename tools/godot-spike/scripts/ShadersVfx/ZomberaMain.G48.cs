// ZomberaMain.G48.cs — Zero-conflict parity hooks for Milestone G48 (MicroSplat-grade Forward+ Shader Suite & Vefects Flipbook VFX)
// plus Lane L12 GodotFrameBudgetGovernor lifecycle, scene wiring, and deterministic headless self-test.
using Godot;
using Zombera.GodotSpike.ShadersVfx;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotShaderVfxSuite ShadersVfx { get; private set; }
        public GodotFrameBudgetGovernor FrameGovernor { get; private set; }

        internal GodotFrameBudgetGovernor EnsureFrameGovernor()
        {
            if (FrameGovernor != null && GodotObject.IsInstanceValid(FrameGovernor)) return FrameGovernor;
            FrameGovernor = new GodotFrameBudgetGovernor { Name = "FrameBudgetGovernor" };
            AddChild(FrameGovernor);
            return FrameGovernor;
        }

        partial void InitParityG48()
        {
            var governor = EnsureFrameGovernor();
            governor.AttachHost(this);

            ShadersVfx = new GodotShaderVfxSuite();
            ShadersVfx.BindFrameGovernor(governor);
            ShadersVfx.Initialize(AssetPaths);
            ShadersVfx.AttachDecalPool(this);
            ShadersVfx.UpdateFromWorld(0f, CurrentWeather, WeatherWater, ResolveActiveSimHour());
            WeatherWater?.BindFrameGovernor(governor);
            WeatherWater?.BindShaderVfxSuite(ShadersVfx);
            FireSystem?.VfxPool?.BindShaderVfxSuite(ShadersVfx);
            Ballistics?.Vfx?.BindShaderVfxSuite(ShadersVfx);
        }

        partial void TickParityG48(float dt)
        {
            if (ShadersVfx == null) return;
            ShadersVfx.UpdateFromWorld(dt, CurrentWeather, WeatherWater, ResolveActiveSimHour());
        }

        partial void InputParityG48(InputEvent @event, bool isPlaying, ref bool handled)
        {
            // No hotkey override required for shader uniform sync; handled cleanly by weather/season state.
        }

        partial void SmokeParityG48(ref bool allOk)
        {
            var govResult = GodotFrameBudgetGovernor.RunHeadlessSelfTest();
            allOk &= govResult.Pass;
            GD.Print(govResult.FormatSmokeLine());

            if (ShadersVfx == null)
            {
                allOk = false;
                GD.Print("[ShadersVfx] SelfTest=FAIL Shaders=0 AllLoadedOk=False VefectsTextures=0 WarFxTextureCount=0 UniformSyncOk=False");
                return;
            }
            var result = ShadersVfx.RunHeadlessSelfTest();
            allOk &= result.Pass;
            GD.Print(result.FormatSmokeLine());
        }

        partial void DisposeParityG48()
        {
            ShadersVfx?.Dispose();
            ShadersVfx = null;
            if (FrameGovernor != null && GodotObject.IsInstanceValid(FrameGovernor))
                FrameGovernor.QueueFree();
            FrameGovernor = null;
        }

        private float ResolveActiveSimHour() => _lastFrame != null ? (float)_lastFrame.SimHours : _simHourOverride;
    }
}
