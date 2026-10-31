#if UNITY_EDITOR
// HouseStampSlot.cs - slot glue for overlay-31, run from OUTSIDE Assets after the overlay has compiled:
//   unity command run_script --file AgentScripts/HouseStampSlot.cs --entry HouseStampSlot.Check
//   unity command run_script --file AgentScripts/HouseStampSlot.cs --entry HouseStampSlot.StampPlans
//   unity command run_script --file AgentScripts/HouseStampSlot.cs --entry HouseStampSlot.StampProxies
// Check is read-only: CheckFreshness is the same call HouseChunkBuildCheck makes. Stamp plans before proxies, because a
// proxy stamp includes its plan's hash.

using System;
using System.Reflection;
using System.Text;
using Zombera.World.City.Editor.Interiors;

public static class HouseStampSlot
{
    private const int MaxReported = 10;

    public static string Check()
    {
        var stale = HousePlanBaker.CheckFreshness();
        var builder = new StringBuilder("planStale=" + stale.Count);
        for (var i = 0; i < stale.Count && i < MaxReported; i++)
            builder.Append('\n').Append(stale[i].Key).Append(": ").Append(stale[i].Value);
        return builder.ToString();
    }

    public static string StampPlans() => HousePlanBaker.StampFreshnessOnly();

    /// <summary>By reflection: BuildingProxyBaker is internal to Zombera.Editor and this file compiles outside it.</summary>
    public static string StampProxies()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) continue;
            var method = assembly.GetType("Zombera.Editor.BuildingProxyBaker", false)?.GetMethod(
                "StampProxiesOnly", BindingFlags.Public | BindingFlags.Static);
            if (method != null) return (string)method.Invoke(null, null);
        }

        return "StampProxiesOnly not found";
    }
}
#endif
