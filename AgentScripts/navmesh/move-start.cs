// Click-to-move test across a 1 km tile seam, step 1: warp the controlled unit 15 m before seam N and issue the same
// UnitController.MoveTo a ground click issues, to a point 15 m past the seam. N = artifacts/navmesh-fix/movetest-index.txt (0-3).
// Read the result ~12 s later with move-read.cs. Test-only teleport; play mode only.
var cases = new[] {
    new[] { 9985f, 7500f, 10015f, 7500f },   // x=10000 (tile 9_7 -> 10_7)
    new[] { 8985f, 7500f, 9015f, 7500f },    // x=9000  (tile 8_7 -> 9_7)
    new[] { 9500f, 7985f, 9500f, 8015f },    // z=8000  (tile 9_7 -> 9_8)
    new[] { 9500f, 6985f, 9500f, 7015f } };  // z=7000  (tile 9_6 -> 9_7)
var indexPath = System.IO.Path.Combine("artifacts", "navmesh-fix", "movetest-index.txt");
var n = System.IO.File.Exists(indexPath) ? int.Parse(System.IO.File.ReadAllText(indexPath).Trim()) : 0;
var c = cases[n];
var spawner = UnityEngine.Object.FindAnyObjectByType<Zombera.Characters.PlayerSpawner>();
if (spawner == null || spawner.ActiveControlledUnit == null) return "no controlled unit";
var unit = spawner.ActiveControlledUnit.GetComponent<Zombera.Characters.UnitController>();
var agent = spawner.ActiveControlledUnit.GetComponent<UnityEngine.AI.NavMeshAgent>();
if (unit == null || agent == null) return "unit has no UnitController/NavMeshAgent";
UnityEngine.AI.NavMeshHit hit;
if (!UnityEngine.AI.NavMesh.SamplePosition(new UnityEngine.Vector3(c[0], 200f, c[1]), out hit, 400f, UnityEngine.AI.NavMesh.AllAreas)) return "no navmesh at start";
unit.Stop();
agent.Warp(hit.position);
var target = new UnityEngine.Vector3(c[2], hit.position.y, c[3]);
unit.MoveTo(target);
System.IO.File.WriteAllText(System.IO.Path.Combine("artifacts", "navmesh-fix", "movetest-target.txt"), n + " " + c[2] + " " + c[3] + " " + UnityEngine.Time.time);
return "case " + n + " start=" + hit.position + " target=(" + c[2] + "," + c[3] + ") onNavMesh=" + agent.isOnNavMesh;
