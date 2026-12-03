// Presentation of the live mounted car's two trailing contact patches.
using System;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotTraversalAndVehicleModsSystem
{
    private GodotVehicleTrackVfx _tireTracks;
    private SampleTireGround _sampleTireGround;
    private bool _tireSession;
    private GodotBumperContactVfx _bumperVfx;

    private void TickTireContacts(float dt)
    {
        if (_host?.Subsystems?.GameplaySystem is not GodotPlaytestController play || _root == null) return;
        var drive = play.DriveController;
        var impact = default(GodotMountedDrivingController.BumperContact);
        bool hit = drive != null && drive.TryTakeBumperContact(out impact);
        if (play.IsMenuActive)
        {
            if (_tireSession) { _tireTracks?.Clear(); _bumperVfx?.Clear(); }
            _tireSession = false;
            return;
        }
        if (_host.IsSimulationPaused || play.IsTacticalPaused) { _tireTracks?.ResetMotion(); return; }
        if (hit && drive.IsActive && !drive.IsHorse)
        {
            _tireSession = true;
            _bumperVfx ??= new GodotBumperContactVfx(_root);
            var outside = impact.Position + impact.Normal * 0.22f;
            _bumperVfx.Emit(impact, SampleWalkableGroundY(outside.X, outside.Z));
        }
        _bumperVfx?.Tick(dt);
        if (drive is { IsActive: true, IsHorse: false } && MathF.Abs(drive.SpeedMps) > 1.65f)
        {
            _tireSession = true;
            _tireTracks ??= new GodotVehicleTrackVfx(_root);
            _sampleTireGround ??= SampleTireContact;
            var size = drive.ActiveVehicleLocalAabb.Size;
            _tireTracks.Observe(dt, drive.Position, drive.YawRad, drive.SpeedMps, drive.IsBraking,
                Math.Clamp(size.X * 0.43f, 0.62f, 1.26f), Math.Clamp(size.Z * 0.355f, 0.86f, 2.6f), _sampleTireGround);
        }
        else _tireTracks?.ResetMotion();
        _tireTracks?.Tick(dt);
    }

    private TireSurface SampleTireContact(ref Vector3 point)
    {
        float x = point.X, z = point.Z;
        var scene = _host.WorldScene;
        if (scene?.Terrain == null) return TireSurface.None;
        point.Y = SampleWalkableGroundY(x, z);
        if (_host.Subsystems.WorldBuilder is ZomberaSceneBuilder world &&
            world.TrySampleWaterSurface(x, z, out var water, out _) && water - point.Y > 0.025f)
        {
            if (water - point.Y > 0.20f) return TireSurface.None;
            point.Y = water;
            return TireSurface.ShallowWater;
        }
        var support = (_host.Subsystems.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
        if (support?.IsPavedFootSupport(x, z, point.Y) == true) return PavedContact(x, z);
        var surface = GodotFootstepAcoustics.ClassifyDrySurface(scene, x, z);
        if (surface == FootstepSurface.Asphalt) return PavedContact(x, z);
        if (_host.CurrentWeather == WeatherPreset.Storm) return TireSurface.None;
        return surface == FootstepSurface.Gravel ? TireSurface.Gravel : TireSurface.Dirt;
    }

    private TireSurface PavedContact(float x, float z)
    {
        if (_host.CurrentWeather != WeatherPreset.Storm || _host.WeatherWater?.Season.Snow > 0.35f)
            return TireSurface.Paved;
        if (_host.EnterableBuildings?.TryGetActiveBuildingFloorY(x, z, out _) == true ||
            _host.Subsystems.InteriorSystem is GodotInteriorDresser room && room.TryGetActiveInteriorFloorY(x, z, out _))
            return TireSurface.Paved;
        return TireSurface.WetPaved;
    }
}
