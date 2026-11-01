// Batch A diagnostic (play mode, reads only): is there still a player unit, and where / in what state?
if (!UnityEngine.Application.isPlaying) return "not in play mode";
var um = Zombera.Systems.UnitManager.Instance;
if (um == null) return "no UnitManager";
var players = um.GetUnitsByRole(Zombera.Characters.UnitRole.Player);
var sb = new System.Text.StringBuilder("players=" + (players == null ? -1 : players.Count));
if (players != null)
    foreach (var u in players)
    {
        if (u == null) { sb.Append(" [null]"); continue; }
        sb.Append(" [" + u.name + " pos=" + u.transform.position + " active=" + u.gameObject.activeInHierarchy + " alive=" + u.IsAlive + "]");
    }
var all = UnityEngine.Object.FindObjectsByType<Zombera.Characters.UnitController>(UnityEngine.FindObjectsSortMode.None);
var named = 0;
foreach (var c in all) if (c != null && c.name == "Benjamin") named++;
return sb + " unitControllers=" + all.Length + " benjamin=" + named;
