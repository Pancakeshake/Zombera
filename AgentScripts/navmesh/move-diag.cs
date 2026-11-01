// Why did move case 0 stop short? Path from the unit's current position to the case-0 target, the feedback API, and what is at the target.
var spawner = UnityEngine.Object.FindAnyObjectByType<Zombera.Characters.PlayerSpawner>();
var unit = spawner.ActiveControlledUnit.GetComponent<Zombera.Characters.UnitController>();
var agent = spawner.ActiveControlledUnit.GetComponent<UnityEngine.AI.NavMeshAgent>();
var target = new UnityEngine.Vector3(10015f, 30.6f, 7500f);
UnityEngine.AI.NavMeshHit th;
var onMesh = UnityEngine.AI.NavMesh.SamplePosition(target + UnityEngine.Vector3.up * 2f, out th, 15f, UnityEngine.AI.NavMesh.AllAreas);
var path = new UnityEngine.AI.NavMeshPath();
var from = new UnityEngine.Vector3(10007.81f, 30.69f, 7506.94f);
UnityEngine.AI.NavMesh.CalculatePath(from, onMesh ? th.position : target, UnityEngine.AI.NavMesh.AllAreas, path);
var hits = UnityEngine.Physics.OverlapSphere(target, 3f);
var names = new System.Text.StringBuilder();
foreach (var h in hits) names.Append(h.name + "(L" + h.gameObject.layer + ") ");
return "targetSnap=" + onMesh + " snapPos=" + th.position + " snapDist=" + th.distance.ToString("F2") + " pathFromStop=" + path.status + " corners=" + path.corners.Length +
       " lastFeedback=" + unit.LastMovePathStatus + " reachableEnd=" + unit.LastMoveReachableEnd + " collidersNearTarget=" + names;
