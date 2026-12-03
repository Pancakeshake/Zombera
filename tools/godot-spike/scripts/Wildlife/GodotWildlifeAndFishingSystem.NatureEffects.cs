// Wildlife interaction effects follow the same pause and world lifecycle as their owning system.
using System;
using Godot;

namespace Zombera.GodotSpike.Wildlife;

public sealed partial class GodotWildlifeAndFishingSystem
{
    private GodotFishingCatchVfx _catchVfx;
    private GodotChickenFeatherVfx _feathers;
    private Func<float, float, float> _natureGround;
    private Vector2 _interactionFocus;
    private bool _castInland;
    public bool IsFishing => _fishing;

    private bool TryFishingWater(Vector3 point, out float level, out bool inland)
    {
        level = _seaLevel;
        inland = false;
        if (!point.IsFinite())
            return false;
        if (_host?.WorldScene?.Terrain != null && _host.Subsystems.WorldBuilder is ZomberaSceneBuilder world &&
            !world.TrySampleWaterSurface(point.X, point.Z, out level, out inland))
            return false;
        float depth = level - Ground(point.X, point.Z);
        return depth >= 0f && depth <= 2.5f;
    }

    private void ShowCatch(FishDef fish)
    {
        if (_root == null)
            return;
        var actor = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.PlayerRoot;
        var toward = actor?.GlobalPosition ?? new Vector3(_interactionFocus.X, 0f, _interactionFocus.Y);
        var pull = toward - _fishBobberPos;
        if (new Vector2(pull.X, pull.Z).LengthSquared() < .01f)
            pull = actor?.GlobalBasis.Z ?? Vector3.Forward;
        (_catchVfx ??= new GodotFishingCatchVfx(_root)).SurfaceBreak(_fishBobberPos, pull, fish.Weight, _castInland);
    }

    private void HandleChickenStartle(WildAgent a, WildState before, Vector3 previous, Vector2 focus)
    {
        if (a.Def.Species != WildlifeSpecies.Chicken || before == WildState.Flee || a.State != WildState.Flee ||
            !a.Visible || a.Dead || a.Pos.DistanceSquaredTo(previous) < .000001f || _root == null)
            return;
        if (_visualClock < a.NextFeatherTime || new Vector2(a.Pos.X, a.Pos.Z).DistanceSquaredTo(focus) > 46f * 46f)
            return;
        a.NextFeatherTime = _visualClock + 1.6f;
        (_feathers ??= new GodotChickenFeatherVfx(_root)).Startle(previous, a.Pos - previous, a.Def.Tint);
    }

    private bool NaturePaused()
    {
        var play = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
        if (play?.IsMenuActive == true)
        {
            ClearNatureEffects();
            return true;
        }
        return play?.IsTacticalPaused == true || _host?.IsSimulationPaused == true;
    }

    private void ClearNatureEffects()
    {
        _catchVfx?.Clear();
        _feathers?.Clear();
        _fishing = false;
        _biteReady = false;
        UpdateCoastalFishingVisuals(0);
    }
}
