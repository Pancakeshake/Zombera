// ZomberaMain.G40.cs — zero-conflict parity hooks for the G40 weather/water/boats lane.
using Godot;
using Zombera.GodotSpike.WeatherWater;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotWeatherAndBoatsSystem WeatherWater { get; private set; }

        Vector2 G40Focus => _camera?.TargetXZ ?? _cityCenter;

        partial void InitParityG40()
        {
            WeatherWater = new GodotWeatherAndBoatsSystem();
            WeatherWater.Initialize(this, _worldScene?.Terrain);
            WeatherWater.BindFrameGovernor(EnsureFrameGovernor());
        }

        partial void TickParityG40(float dt) => WeatherWater?.Tick(G40Focus, CurrentWeather, dt);

        partial void InputParityG40(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || WeatherWater == null || @event is not InputEventKey { Pressed: true, Echo: false } key) return;
            switch (key.Keycode)
            {
                case Key.U: handled = WeatherWater.ToggleBoard(G40Focus); break;
                case Key.Up: WeatherWater.Steer(0.25f, 0f); handled = WeatherWater.AnyBoarded; break;
                case Key.Down: WeatherWater.Steer(-0.25f, 0f); handled = WeatherWater.AnyBoarded; break;
                case Key.Left: WeatherWater.Steer(0f, -0.15f); handled = WeatherWater.AnyBoarded; break;
                case Key.Right: WeatherWater.Steer(0f, 0.15f); handled = WeatherWater.AnyBoarded; break;
            }
        }

        partial void SmokeParityG40(ref bool allOk)
        {
            var r = WeatherWater.RunHeadlessSelfTest();
            allOk &= r.Pass;
            GD.Print($"[WeatherWater] SelfTest={(r.Pass ? "PASS" : "FAIL")} SwimOk={r.SwimOk} RipplesOk={r.RipplesOk} Boats={WeatherWater.Boats} BoatNavOk={r.BoatNavOk} LightningOk={r.LightningOk} Seasons={r.Seasons}");
        }

        partial void DisposeParityG40() => WeatherWater?.Dispose();
    }
}
