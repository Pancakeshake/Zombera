// Run a walking regression on the nearest occupied two-storey house in the player's loaded seed.
using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class BuildingStairCityReview : Node
    {
        public override async void _Process(double delta)
        {
            var main = GetParent<ZomberaMain>();
            if (main.Subsystems?.WorldBuilder is not ZomberaSceneBuilder { BuildingKits: { } kits } ||
                main.EnterableBuildings == null || main.LastFrame?.Player == null) return;
            SetProcess(false);
            try
            {
                var output = OS.GetCmdlineUserArgs()[0];
                int best = -1;
                float nearest = float.PositiveInfinity;
                for (int i=0; i<main.WorldScene.Buildings.Count; i++)
                {
                    var b = main.WorldScene.Buildings[i];
                    float dist = main.CityCenter.DistanceSquaredTo(new Vector2(b.X,b.Z));
                    if (dist >= nearest || !kits.TryGetKitPlan(i, out _, out var name, out _) || name != "house-two-storey") continue;
                    best = i;
                    nearest = dist;
                }
                if (!kits.TryGetArchitecture(best,out var plan,out var xf,out _) || plan.Stairs.Length == 0)
                    throw new InvalidDataException($"No authored stair flight at the seed's two-storey house {best}.");
                var report = ((GodotPlaytestController)main.Subsystems.GameplaySystem).ReviewHouseStairs(best,plan,xf);
                File.WriteAllText(output,JsonSerializer.Serialize(report,new JsonSerializerOptions {WriteIndented=true}));
                if (Array.IndexOf(OS.GetCmdlineUserArgs(),"--sample-frames")>=0)
                    await SampleOccupiedCity(main,best,output);
                if (Array.IndexOf(OS.GetCmdlineUserArgs(),"--inspect-interiors")>=0)
                    File.WriteAllText(output+".interiors.json",JsonSerializer.Serialize(CheckCityInteriors(main,kits),new JsonSerializerOptions {WriteIndented=true}));
                GD.Print("[StairCity] PASS " + JsonSerializer.Serialize(report));
                GetTree().Quit();
            }
            catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
        }
    }
}
