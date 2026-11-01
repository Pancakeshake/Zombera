// Batch A, spawn-island fix check, step 1 (play mode, world joined, player still in the house spawn).
// Records where the player is and whether a registered house contains them, the active zombie count and the
// Editor.log length, then opens the outbreak (OutbreakStartDay=1; restored in the batch's final step) so waves run.
// Read with spawn-check-read.cs after ~60 s. Touches no scene or asset.
if (!UnityEngine.Application.isPlaying) return "not in play mode";
var units = Zombera.Systems.UnitManager.Instance != null
    ? Zombera.Systems.UnitManager.Instance.GetUnitsByRole(Zombera.Characters.UnitRole.Player)
    : null;
if (units == null || units.Count == 0 || units[0] == null) return "no player unit";
var player = units[0].transform.position;
Zombera.Interiors.HouseHandle house;
var inHouse = Zombera.Interiors.HouseRegistry.TryGetHouseAt(player, out house);
var zm = Zombera.Systems.ZombieManager.Instance;
var active = zm != null ? zm.ActiveZombieCount : -1;
var logPath = System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), "Unity", "Editor", "Editor.log");
long offset;
using (var fs = new System.IO.FileStream(logPath, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
    offset = fs.Length;
var startDayBefore = Zombera.Systems.OutbreakGate.OutbreakStartDay;
Zombera.Systems.OutbreakGate.OutbreakStartDay = 1;
var inv = System.Globalization.CultureInfo.InvariantCulture;
var dir = System.IO.Path.Combine("artifacts", "navmesh-fix", "batchA");
System.IO.Directory.CreateDirectory(dir);
System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "spawn-check-state.txt"),
    "logOffset=" + offset + "\nplayerX=" + player.x.ToString("R", inv) + "\nplayerZ=" + player.z.ToString("R", inv) +
    "\ninHouseAtStart=" + inHouse + "\nactiveAtStart=" + active + "\nstartDayBefore=" + startDayBefore + "\n");
return "spawn-check started player=" + player + " inHouse=" + inHouse + " active=" + active +
       " outbreakStartDay " + startDayBefore + "->1 logOffset=" + offset;
