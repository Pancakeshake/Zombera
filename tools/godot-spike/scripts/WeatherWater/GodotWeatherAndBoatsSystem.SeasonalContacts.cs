using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.WeatherWater;

// Seasonal effects use the live rendered actor and the world streamer's real deciduous crowns.
public sealed partial class GodotWeatherAndBoatsSystem
{
    private GodotColdBreathVfx _coldBreath;
    private GodotAutumnLeafVfx _autumnLeaves;
    private LoadedWorldSimScene _seasonWorld;
    private bool _hasAutumnCanopy;
    private Vector2 _lastCanopyFocus;
    private Vector3 _autumnCanopy;
    private float _canopyRefresh;

    private void UpdateSeasonalContacts(Vector2 focus, WeatherPreset weather, float dt, bool menu)
    {
        if (menu || !ReferenceEquals(_seasonWorld, _host?.WorldScene))
        {
            ClearSeasonalContacts();
            _seasonWorld = _host?.WorldScene;
            if (menu)
                return;
        }
        if (dt <= 0f)
            return;
        bool storm = weather == WeatherPreset.Storm;
        var wind = new Vector3(.9f, 0f, .32f) * (storm ? 2.5f : weather == WeatherPreset.Overcast ? 1.32f : .78f);
        UpdateColdBreath(focus, wind, dt);
        bool shedding = Season.Current == WeatherWater.Season.Autumn && !storm && Season.Snow < .1f;
        if (!shedding)
        {
            _hasAutumnCanopy = false;
            _canopyRefresh = 0f;
        }
        else if ((_canopyRefresh -= dt) <= 0f || _lastCanopyFocus.DistanceSquaredTo(focus) > 36f)
        {
            _canopyRefresh = .8f;
            _lastCanopyFocus = focus;
            _hasAutumnCanopy = _host?.Subsystems?.WorldBuilder is ZomberaSceneBuilder world && world.TryNearbyAutumnCanopy(focus, out _autumnCanopy);
        }
        _autumnLeaves.Tick(dt, _hasAutumnCanopy, _autumnCanopy, wind, _groundSampler);
    }

    private void ClearSeasonalContacts()
    {
        _coldBreath?.Clear();
        _autumnLeaves?.Clear();
        _hasAutumnCanopy = false;
        _canopyRefresh = 0f;
    }

    private void UpdateColdBreath(Vector2 focus, Vector3 wind, float dt)
    {
        if (Season.TempC >= 5f || AnyBoarded || Immersion == ImmersionState.Swimming ||
            _host?.Subsystems?.ActorSystem is not GodotRealActorSystem actors ||
            !actors.Characters.TryGetBreathMouth(out var mouth, out var facing) || !IsVfxVisible(mouth, .6f, focus))
        {
            _coldBreath.Clear();
            return;
        }
        bool indoors = _host.EnterableBuildings?.TryGetActiveBuildingFloorY(mouth.X, mouth.Z, out _) == true ||
            _host.Subsystems.InteriorSystem is GodotInteriorDresser dresser && dresser.TryGetActiveInteriorFloorY(mouth.X, mouth.Z, out _);
        _coldBreath.Tick(dt, Season.TempC, !indoors, mouth, facing, wind, _host.LastFrame?.Player?.Moving == true);
    }
}
