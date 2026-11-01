// Batch A, spawn-island fix check, step 2 (~60 s after spawn-check-start.cs). Reads the Editor.log lines written since
// step 1: sums the ZombieManager wave lines (spawned / path rejections) and looks for the one-time
// "accepted a partial spawn path" line. PASS = the player was in a house at the start and still is, at least one
// wave spawned a zombie, and the enclosure acceptance fired. Writes artifacts/navmesh-fix/batchA/spawn-check.txt.
if (!UnityEngine.Application.isPlaying) return "not in play mode";
var dir = System.IO.Path.Combine("artifacts", "navmesh-fix", "batchA");
var statePath = System.IO.Path.Combine(dir, "spawn-check-state.txt");
if (!System.IO.File.Exists(statePath)) return "run spawn-check-start.cs first";
var state = new System.Collections.Generic.Dictionary<string, string>();
foreach (var line in System.IO.File.ReadAllLines(statePath))
{
    var kv = line.Split(new[] { '=' }, 2);
    if (kv.Length == 2) state[kv[0]] = kv[1];
}
var offset = long.Parse(state["logOffset"]);
var logPath = System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), "Unity", "Editor", "Editor.log");
string text;
using (var fs = new System.IO.FileStream(logPath, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
{
    if (fs.Length < offset) offset = 0;
    fs.Seek(offset, System.IO.SeekOrigin.Begin);
    using (var reader = new System.IO.StreamReader(fs)) text = reader.ReadToEnd();
}
int waves = 0, spawned = 0, pathRejects = 0;
var accepted = false;
foreach (var raw in text.Split('\n'))
{
    if (raw.Contains("accepted a partial spawn path")) accepted = true;
    if (!raw.Contains("[ZombieManager] wave requested=")) continue;
    waves++;
    foreach (var token in raw.Replace("(", " ").Replace(")", " ").Split(' '))
    {
        if (token.StartsWith("spawned=")) spawned += int.Parse(token.Substring(8));
        else if (token.StartsWith("path=")) pathRejects += int.Parse(token.Substring(5));
    }
}
var units = Zombera.Systems.UnitManager.Instance != null
    ? Zombera.Systems.UnitManager.Instance.GetUnitsByRole(Zombera.Characters.UnitRole.Player)
    : null;
var stillInHouse = false;
if (units != null && units.Count > 0 && units[0] != null)
{
    Zombera.Interiors.HouseHandle house;
    stillInHouse = Zombera.Interiors.HouseRegistry.TryGetHouseAt(units[0].transform.position, out house);
}
var zm = Zombera.Systems.ZombieManager.Instance;
var active = zm != null ? zm.ActiveZombieCount : -1;
var inHouseAtStart = state.ContainsKey("inHouseAtStart") && state["inHouseAtStart"] == "True";
var pass = inHouseAtStart && stillInHouse && spawned > 0 && accepted;
var result = "spawn-check " + (pass ? "PASS" : "FAIL") + " waves=" + waves + " spawned=" + spawned + " pathRejects=" + pathRejects +
             " enclosureAccepted=" + accepted + " inHouseAtStart=" + inHouseAtStart + " stillInHouse=" + stillInHouse +
             " activeAtStart=" + state["activeAtStart"] + " activeNow=" + active;
System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "spawn-check.txt"), result + "\n");
return result;
