// Click-to-move test, step 2: where did the controlled unit end up relative to the target written by move-start.cs?
// PASS = within 2 m of the target on the far side of the seam.
var parts = System.IO.File.ReadAllText(System.IO.Path.Combine("artifacts", "navmesh-fix", "movetest-target.txt")).Split(' ');
var tx = float.Parse(parts[1]); var tz = float.Parse(parts[2]); var t0 = float.Parse(parts[3]);
var spawner = UnityEngine.Object.FindAnyObjectByType<Zombera.Characters.PlayerSpawner>();
var unit = spawner.ActiveControlledUnit.GetComponent<Zombera.Characters.UnitController>();
var agent = spawner.ActiveControlledUnit.GetComponent<UnityEngine.AI.NavMeshAgent>();
var p = agent.transform.position;
var d = new UnityEngine.Vector2(p.x - tx, p.z - tz).magnitude;
var line = "case " + parts[0] + " t=" + (UnityEngine.Time.time - t0).ToString("F1") + "s pos=" + p + " distToTarget=" + d.ToString("F2") +
           " hasMoveTarget=" + unit.HasMoveTarget + " pathStatus=" + agent.pathStatus + " onLink=" + agent.isOnOffMeshLink +
           " verdict=" + (d <= 2f ? "PASS" : "FAIL");
System.IO.File.AppendAllText(System.IO.Path.Combine("artifacts", "navmesh-fix", "movetest-results.txt"), line + "\n");
return line;
