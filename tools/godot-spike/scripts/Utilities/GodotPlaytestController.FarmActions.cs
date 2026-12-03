// Present successful farm commands after their authoritative inventory and plot snapshots are applied.
using System.Collections.Generic;
using System.Text.Json;
using Zombera.Farming;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike;

public sealed partial class GodotPlaytestController
{
    private void PresentFarmAction(string action, PlaytestActionResult result, Dictionary<string, JsonElement> args)
    {
        if (result?.Ok != true) return;
        switch (action)
        {
            case "farm.plant":
            case "plant_crop":
                _worldRenderer.PresentSowing(ReadLongArg(args, "plotId", 2));
                break;
            case "farm.water":
                _worldRenderer.PresentWatering(ReadLongArg(args, "plotId", 1));
                break;
            case "farm.harvest" when result.Detail is HarvestResult harvest:
                _worldRenderer.PresentHarvest(ReadLongArg(args, "plotId", 1), harvest.CropItemId);
                break;
        }
    }
}

