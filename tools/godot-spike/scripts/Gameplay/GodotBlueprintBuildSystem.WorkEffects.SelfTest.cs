// Exercises hauling, construction, final placement and cancellation against the real particle pools.
using System;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotBlueprintBuildSystem
{
    internal static bool RunWorkEffectsSelfTest(Node3D parent)
    {
        var system = new GodotBlueprintBuildSystem();
        var gameplay = system.RunHeadlessSelfTest();
        GD.Print(gameplay.FormatSmokeLine());
        var site = new Node3D { Name = "ConstructionSmokeSite", Visible = false };
        parent.AddChild(site);
        try
        {
            var sampled = Vector2.Zero;
            system.Initialize(site, (x, z) => { sampled = new Vector2(x, z); return 2f + 0.08f * x; }, null, null);
            var timber = system.PlaceBlueprint("wall", new Vector3(4f, 0f, 7f), 90f);
            var player = timber.Position + Vector3.Right * 3f;
            bool hauling = system._workEffects == null;
            for (int i = 0; i < 240 && !timber.AreMaterialsComplete(); ++i)
            {
                system.Tick(0.025f, player);
                hauling &= system._workEffects == null;
            }
            hauling &= timber.AreMaterialsComplete();
            system._forcedFailRoll = 0.99;
            var (stages, completion, paused) = system.CheckTimberWork(timber, player);
            // At yaw 90 the player's side is the +X face, with the foundation dust at its midpoint.
            var baseEdge = new Vector2(timber.Position.X + timber.Recipe.Size.Z * 0.5f, timber.Position.Z);
            bool rotated = sampled.DistanceTo(baseEdge) < 0.005f;
            system.ClearWorkEffects();
            system.Tick(0.05f, player);
            bool resultFlashSilent = system.ReadWorkPools() == default;
            var (metal, failure, cancel, catchUp) = system.CheckMetalWork(player);
            bool ok = gameplay.Ok && hauling && stages && completion && paused && rotated && resultFlashSilent
                && metal && failure && cancel && catchUp;
            GD.Print($"[ConstructionVfx] SelfTest={(ok ? "PASS" : "FAIL")} HaulQuiet={hauling} FourWoodStrikes={stages} " +
                $"SuccessDust={completion} Pause={paused} RotatedEdge={rotated} ResultQuiet={resultFlashSilent} " +
                $"Metal={metal} FailQuiet={failure} CancelFade={cancel} NoCatchUp={catchUp}");
            return ok;
        }
        finally { site.Free(); }
    }

    private (bool Stages, bool Completion, bool Paused) CheckTimberWork(ActiveBuildBlueprint model, Vector3 player)
    {
        int covered = 0, strikes = 0, settles = 0;
        bool correct = true, paused = false;
        for (int i = 0; i < 240 && model.State != BlueprintState.Completed; ++i)
        {
            ClearWorkEffects();
            Tick(0.025f, player);
            var pools = ReadWorkPools();
            if (pools.Sparks > 0) correct = false;
            if (pools.Wood > 0)
            {
                strikes++;
                covered |= 1 << (int)(model.WorkProgress * WorkIntervals);
                float progress = model.WorkProgress;
                Tick(0f, player);
                paused = model.WorkProgress == progress && ReadWorkPools() == pools;
            }
            else if (pools.Dust > 0 && model.State == BlueprintState.Completed) settles++;
            else if (pools.Dust > 0) correct = false;
        }
        return (correct && strikes == 4 && covered == 0b11110, settles == 1, paused);
    }

    private (bool Metal, bool Failure, bool Cancel, bool CatchUp) CheckMetalWork(Vector3 player)
    {
        var model = PlaceBlueprint("barricade", player, 0f);
        _forcedFailRoll = 0;
        for (int i = 0; i < 180 && ReadWorkPools().Sparks == 0; ++i) Tick(0.025f, player);
        var first = ReadWorkPools();
        bool metal = first.Sparks > 0 && first.Wood == 0 && first.Dust == 0;
        for (int i = 0; i < 200 && model.State != BlueprintState.Failed; ++i)
        {
            ClearWorkEffects();
            Tick(0.025f, player);
        }
        bool failure = model.State == BlueprintState.Failed && ReadWorkPools() == default;
        var resumed = PlaceBlueprint("barricade", player, 0f);
        resumed.State = BlueprintState.Constructing;
        resumed.WorkProgress = 0.83f;
        ShowProgressStrike(resumed, 0.05f, player);
        _workEffects?.Tick(0.025f);
        bool catchUp = ReadWorkPools() == first;
        bool cancelled = CancelNearestBlueprint(player, out _);
        for (int i = 0; i < 60; ++i) Tick(0.025f, player);
        return (metal, failure, cancelled && CompletedCount == 1 && ReadWorkPools() == default, catchUp);
    }

    private (int Wood, int Sparks, int Dust) ReadWorkPools()
    {
        var root = _root.GetNodeOrNull<Node3D>("ConstructionVfx");
        if (root == null) return default;
        int Count(string name) => root.GetNode<MultiMeshInstance3D>(name).Multimesh.VisibleInstanceCount;
        return (Count("ConstructionWoodChips"), Count("ConstructionMetalSparks"), Count("ConstructionDust"));
    }
}
