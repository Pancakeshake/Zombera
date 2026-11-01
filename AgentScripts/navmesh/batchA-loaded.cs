// Batch A: after the recompile, confirm each member's new code is in the loaded assemblies (reflection only).
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var region = typeof(Zombera.World.StreamingNavMeshTileService).GetMethod("RequestRegionRebake", flags) != null;
var spawn = typeof(Zombera.Systems.ZombieManager).GetMethod("IsSpawnPathAcceptable", flags) != null;
var rules = System.Type.GetType("Zombera.Systems.SpawnPathEnclosureRules, Zombera.World") != null;
var perception = typeof(Zombera.AI.ZombieController).GetMethods(flags).Length;
var perceptionTypes = 0;
foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
{
    var name = asm.GetName().Name;
    if (name != "Zombera.Core" && name != "Zombera.AI") continue;
    foreach (var t in asm.GetTypes()) if (t.Namespace != null && t.Namespace.Contains("Perception")) perceptionTypes++;
}
return "loaded regionRebake=" + region + " spawnPathAcceptable=" + spawn + " spawnRules=" + rules +
       " perceptionTypes=" + perceptionTypes + " zombieControllerMethods=" + perception;
