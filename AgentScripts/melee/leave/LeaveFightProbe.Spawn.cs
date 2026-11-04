// LeaveFightProbe.Spawn.cs - the p6 spawn path and the arena/placement helpers, kept out of the scenario
// driver so every authored partial stays under 500 lines. The zombie is spawned by the same manager path
// p6 used (ZombieSpawner fallback only when the wave produced nothing). A squad subject is built only
// when the world has none: a probe-owned clone of Assets/Player.prefab, wired with the same public calls
// as StartupSquadSpawner/TestScenePopulationBootstrap, destroyed on every exit path.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.Characters;

public static partial class LeaveFightProbe
{
    /// <summary>
    ///     StartupSquadSpawner recipe (Deferred.cs:120-197,240-271) / TestScenePopulationBootstrap
    ///     (SpawnSquad/WireSquadMember): clone Assets/Player.prefab (NOT the live player, which already
    ///     carries the player's SquadMember id), sanitize, set role, new unit id, SquadMember +
    ///     FollowController join the roster in OnEnable. Effects are in-memory only; Destroy reverses them.
    /// </summary>
    private static Unit CreateProbeSquadMember(out string why)
    {
        why = null;
        _squadCreated = false;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player.prefab");
        if (prefab == null) { why = "Assets/Player.prefab is not loadable"; return null; }
        var go = UnityEngine.Object.Instantiate(prefab, _player.transform.position + _player.transform.right * 1.5f,
            _player.transform.rotation);
        go.name = "~LeaveFightProbeSquad";
        SpawnAppearanceStylingService.SanitizeRuntimeUnitHierarchy(go, null);
        var unit = go.GetComponent<Unit>();
        if (unit == null) { UnityEngine.Object.Destroy(go); why = "the cloned player prefab has no Unit"; return null; }
        unit.SetRole(UnitRole.SquadMember);
        unit.RegenerateUnitId();
        var member = go.GetComponent<SquadMember>();
        if (member == null) member = go.AddComponent<SquadMember>();
        if (go.GetComponent<FollowController>() == null) go.AddComponent<FollowController>();
        member.RefreshReferences();
        if (unit.Health != null) unit.Health.ResetHealthToMax();
        var controller = go.GetComponent<UnitController>();
        if (controller != null) controller.ForceEnableAgent();
        _squad.RefreshSquadRoster();
        _ownedSquad = go;
        _squadCreated = true;
        return unit;
    }

    /// <summary>P6 spawn path: the manager's ambient type and SpawnZombieWave(count=1, radius=0), spawner fallback.</summary>
    private static bool SpawnZombie(Unit subject, out string why)
    {
        why = null;
        var type = _zombies.ResolveAmbientZombieTypeForSpawn();
        var forward = subject.transform.forward;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        var raw = subject.transform.position + forward * ZombieDistance;
        if (!NavMesh.SamplePosition(raw, out var hit, 2f, NavMesh.AllAreas))
        {
            why = "no NavMesh at the 1 m spawn point";
            return false;
        }

        var spawned = new List<ZombieController>(1);
        _zombies.SpawnZombieWave(type, hit.position, 1, 0f, spawned);
        _spawnApi = "ZombieManager.SpawnZombieWave(count=1, radius=0)";
        if (spawned.Count == 0)
        {
            var spawner = UnityEngine.Object.FindFirstObjectByType<ZombieSpawner>();
            if (spawner != null)
            {
                var fallback = spawner.SpawnZombie(type, hit.position);
                if (fallback != null) spawned.Add(fallback);
                _spawnApi += " + ZombieSpawner.SpawnZombie";
            }
        }
        if (spawned.Count == 0) { why = "zombie spawn produced no controller"; return false; }

        _zombieController = spawned[0];
        OwnedZombies.Add(_zombieController);
        _zombie = _zombieController.Unit;
        if (_zombie == null || !_zombie.IsAlive) { why = "spawned zombie has no live Unit"; return false; }
        Warp(_zombie, hit.position);
        subject.transform.forward = (hit.position - subject.transform.position).normalized;
        return true;
    }

    private static bool TryFindArena(Vector3 origin, out Vector3 arena)
    {
        foreach (var radius in AnchorRings)
        {
            for (var i = 0; i < AnchorBearings; i++)
            {
                var angle = (Mathf.PI * 2f / AnchorBearings) * i;
                var candidate = origin + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                if (TrySampleOutdoor(candidate, out arena)) return true;
            }
        }
        arena = origin;
        return false;
    }

    private static bool TrySampleOutdoor(Vector3 candidate, out Vector3 point)
    {
        point = candidate;
        if (!NavMesh.SamplePosition(candidate, out var hit, 2f, NavMesh.AllAreas)) return false;
        if (HomeSpawnExclusion.IsExcluded(hit.position, ArenaMargin)) return false;
        point = hit.position;
        return true;
    }

    private static void Warp(Unit unit, Vector3 position)
    {
        if (unit == null) return;
        var agent = unit.GetComponent<NavMeshAgent>();
        if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(position);
        else unit.transform.position = position;
    }
}
