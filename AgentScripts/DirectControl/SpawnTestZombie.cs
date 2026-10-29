// Play-test helper for the direct-control live check: spawns ONE ambient zombie in front of the selected unit.
// Day 1 is pre-outbreak, so OutbreakGate refuses every spawn; this lifts the gate (_hasClock=false) for this
// single call only and always restores it. Run outside Assets via `unity command run_script`.

using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.AI;

public static class SpawnTestZombie
{
    public static string Run()
    {
        if (!Application.isPlaying) return "not playing";

        var unit = FindSelectedUnit();
        if (unit == null) return "no selected unit";

        var gateType = FindType("Zombera.Systems.OutbreakGate");
        var managerType = FindType("Zombera.Systems.ZombieManager");
        if (gateType == null || managerType == null) return "type missing: gate=" + gateType + " manager=" + managerType;

        var hasClock = gateType.GetField("_hasClock", BindingFlags.NonPublic | BindingFlags.Static);
        var manager = managerType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        if (hasClock == null || manager == null) return "gate field or ZombieManager.Instance missing";

        var forward = unit.transform.forward;
        forward.y = 0f;
        var target = unit.transform.position + forward.normalized * 2.5f;
        if (NavMesh.SamplePosition(target, out var hit, 2f, NavMesh.AllAreas)) target = hit.position;

        var saved = (bool)hasClock.GetValue(null);
        try
        {
            hasClock.SetValue(null, false);
            var type = managerType.GetMethod("ResolveAmbientZombieTypeForSpawn").Invoke(manager, null);
            // The player's own house (plus a 3 m margin) refuses zombies, so walk a bounded ring outward.
            var spawnerType = FindType("Zombera.AI.ZombieSpawner");
            var spawner = spawnerType != null ? UnityEngine.Object.FindFirstObjectByType(spawnerType) : null;
            var spawnMethod = spawnerType?.GetMethod("SpawnZombie", new[] { type.GetType(), typeof(Vector3) });
            Component spawned = null;
            var route = "ZombieSpawner(spawner=" + (spawner != null) + ")";
            var attempts = 0;
            for (var radius = 8f; radius <= 16f && spawned == null && spawnMethod != null; radius += 4f)
            for (var step = 0; step < 8 && spawned == null; step++)
            {
                attempts++;
                var angle = step * 45f * Mathf.Deg2Rad;
                var probe = unit.transform.position + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * radius;
                if (!NavMesh.SamplePosition(probe, out var ringHit, 2f, NavMesh.AllAreas)) continue;
                target = ringHit.position;
                spawned = spawnMethod.Invoke(spawner, new[] { type, (object)target }) as Component;
            }

            route += " attempts=" + attempts;

            if (spawned != null && spawned.GetComponent<NavMeshAgent>() is { } agent && agent.isOnNavMesh) agent.Warp(target);

            return route + ": " + (spawned != null
                ? "spawned '" + spawned.name + "' at " + spawned.transform.position + " dist=" +
                  Vector3.Distance(spawned.transform.position, unit.transform.position).ToString("0.00")
                : "SpawnZombie returned null (type=" + type + ", target=" + target + ")");
        }
        finally
        {
            hasClock.SetValue(null, saved);
        }
    }

    /// <summary>Warps the nearest zombie to 1.1 m along the controlled unit's facing (the unit faces the mouse aim).</summary>
    public static string WarpZombieInFront()
    {
        var unit = FindSelectedUnit();
        if (unit == null) return "no controlled unit";

        var zombieType = FindType("Zombera.AI.ZombieController");
        Component nearest = null;
        var best = float.MaxValue;
        foreach (var obj in UnityEngine.Object.FindObjectsByType(zombieType, FindObjectsSortMode.None))
        {
            var c = (Component)obj;
            var d = Vector3.Distance(c.transform.position, unit.transform.position);
            if (d < best) { best = d; nearest = c; }
        }

        if (nearest == null) return "no zombie";

        var forward = unit.transform.forward;
        forward.y = 0f;
        var target = unit.transform.position + forward.normalized * 0.8f;
        if (NavMesh.SamplePosition(target, out var hit, 1f, NavMesh.AllAreas)) target = hit.position;

        var agent = nearest.GetComponent<NavMeshAgent>();
        if (agent != null && agent.isOnNavMesh) agent.Warp(target);
        else nearest.transform.position = target;

        return "warped '" + nearest.name + "' to " + target + " dist=" +
               Vector3.Distance(nearest.transform.position, unit.transform.position).ToString("0.00") +
               " unitForward=" + forward.normalized;
    }

    /// <summary>Warps the controlled unit 1.3 m past the nearest zombie (continuing unit -> zombie), i.e. outside.</summary>
    public static string WarpUnitPastZombie()
    {
        var unit = FindSelectedUnit();
        var zombie = FindNearestZombie(unit);
        if (unit == null || zombie == null) return "unit or zombie missing";

        var dir = zombie.transform.position - unit.transform.position;
        dir.y = 0f;
        var target = zombie.transform.position + dir.normalized * 1.3f;
        if (NavMesh.SamplePosition(target, out var hit, 1.5f, NavMesh.AllAreas)) target = hit.position;

        var agent = unit.GetComponent<NavMeshAgent>();
        if (agent != null && agent.isOnNavMesh) agent.Warp(target);
        else unit.transform.position = target;

        return "warped unit to " + target + " dist=" +
               Vector3.Distance(unit.transform.position, zombie.transform.position).ToString("0.00");
    }

    /// <summary>Moves unit + nearest zombie 10 m further along (zombie -> unit), away from the window, 1.1 m apart.</summary>
    public static string MoveFightToOpenGround()
    {
        var unit = FindSelectedUnit();
        var zombie = FindNearestZombie(unit);
        if (unit == null || zombie == null) return "unit or zombie missing";

        var away = unit.transform.position - zombie.transform.position;
        away.y = 0f;
        away = away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.right;
        var zombiePoint = unit.transform.position + away * 10f;
        if (!NavMesh.SamplePosition(zombiePoint, out var zHit, 3f, NavMesh.AllAreas)) return "no NavMesh at " + zombiePoint;
        var unitPoint = zHit.position + away * 0.8f;
        if (NavMesh.SamplePosition(unitPoint, out var uHit, 1.5f, NavMesh.AllAreas)) unitPoint = uHit.position;

        Warp(zombie, zHit.position);
        Warp(unit, unitPoint);
        var blocked = Physics.Linecast(unitPoint + Vector3.up * 1.2f, zHit.position + Vector3.up * 1.2f);
        return "zombie->" + zHit.position + " unit->" + unitPoint + " dist=" +
               Vector3.Distance(unit.transform.position, zombie.transform.position).ToString("0.00") +
               " linecastBlocked=" + blocked;
    }

    private static void Warp(Component c, Vector3 point)
    {
        var agent = c.GetComponent<NavMeshAgent>();
        if (agent != null && agent.isOnNavMesh) agent.Warp(point);
        else c.transform.position = point;
    }

    /// <summary>Moves the VIRTUAL mouse (Input System state, not the OS cursor) onto the nearest zombie.</summary>
    public static string AimMouseAtZombie()
    {
        var unit = FindSelectedUnit();
        var zombie = FindNearestZombie(unit);
        var camera = Camera.main;
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (zombie == null || camera == null || mouse == null) return "zombie/camera/mouse missing";

        var screen = camera.WorldToScreenPoint(zombie.transform.position + Vector3.up * 1f);
        UnityEngine.InputSystem.LowLevel.InputState.Change(mouse.position, new Vector2(screen.x, screen.y));
        return "virtual mouse -> " + screen + " (camera '" + camera.name + "')";
    }

    private static float _aimLockUntil;
    private static Component _aimLockZombie;

    /// <summary>For 10 s, re-points the virtual mouse at the nearest zombie after every input update (real mouse loses).</summary>
    public static string AimLock()
    {
        var unit = FindSelectedUnit();
        _aimLockZombie = FindNearestZombie(unit);
        if (_aimLockZombie == null) return "no zombie";

        _aimLockUntil = Time.realtimeSinceStartup + 10f;
        UnityEngine.InputSystem.InputSystem.onAfterUpdate -= PushAim;
        UnityEngine.InputSystem.InputSystem.onAfterUpdate += PushAim;
        return "aim lock on '" + _aimLockZombie.name + "' for 10 s";
    }

    private static void PushAim()
    {
        var mouse = UnityEngine.InputSystem.Mouse.current;
        var camera = Camera.main;
        if (Time.realtimeSinceStartup > _aimLockUntil || _aimLockZombie == null || mouse == null || camera == null)
        {
            UnityEngine.InputSystem.InputSystem.onAfterUpdate -= PushAim;
            return;
        }

        var screen = camera.WorldToScreenPoint(_aimLockZombie.transform.position + Vector3.up);
        UnityEngine.InputSystem.LowLevel.InputState.Change(mouse.position, new Vector2(screen.x, screen.y));
    }

    private static Component FindNearestZombie(Component unit)
    {
        if (unit == null) return null;

        var zombieType = FindType("Zombera.AI.ZombieController");
        Component nearest = null;
        var best = float.MaxValue;
        foreach (var obj in UnityEngine.Object.FindObjectsByType(zombieType, FindObjectsSortMode.None))
        {
            var c = (Component)obj;
            var d = Vector3.Distance(c.transform.position, unit.transform.position);
            if (d < best) { best = d; nearest = c; }
        }

        return nearest;
    }

    /// <summary>Runs PlayerInputController's own direct-attack targeting steps by reflection and reports each.</summary>
    public static string DiagnoseController()
    {
        var unit = FindSelectedUnit() as Zombera.Characters.Unit;
        var pic = UnityEngine.Object.FindFirstObjectByType<Zombera.Systems.PlayerInputController>();
        if (unit == null || pic == null) return "unit or PlayerInputController missing";

        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        var t = pic.GetType();
        var sb = new System.Text.StringBuilder();

        var groundArgs = new object[] { Vector3.zero };
        var gotGround = (bool)t.GetMethod("TryGetGroundPoint", F).Invoke(pic, groundArgs);
        sb.Append("ground=").Append(gotGround).Append(' ').Append(groundArgs[0]);

        var healthArgs = new object[] { null };
        var gotHealth = (bool)t.GetMethod("TryGetUnitHealthUnderCursor", F).Invoke(pic, healthArgs);
        sb.Append(" | hostileUnderCursor=").Append(gotHealth).Append(' ').Append(healthArgs[0] is Component hc ? hc.name : "-");

        var anyArgs = new object[] { null };
        var gotAny = (bool)t.GetMethod("TryGetAnyUnitHealthUnderCursor", F).Invoke(pic, anyArgs);
        sb.Append(" | anyUnderCursor=").Append(gotAny).Append(' ').Append(anyArgs[0] is Component ac ? ac.name : "-");

        var count = (int)t.GetMethod("CollectDirectAttackCandidates", F).Invoke(pic, new object[] { unit });
        var aim = (Vector3)t.GetMethod("ResolveDirectAimForward", F).Invoke(pic, new object[] { unit });
        var picked = t.GetMethod("PickDirectConeTarget", F).Invoke(pic, new object[] { unit }) as Component;
        sb.Append(" | candidates=").Append(count).Append(" aimFwd=").Append(aim).Append(" unitFwd=").Append(unit.transform.forward)
          .Append(" coneTarget=").Append(picked != null ? picked.name : "-");

        var mouse = UnityEngine.InputSystem.Mouse.current;
        sb.Append(" | mousePos=").Append(mouse != null ? mouse.position.ReadValue().ToString() : "-")
          .Append(" screen=").Append(Screen.width).Append('x').Append(Screen.height);
        var worldCamera = t.GetField("worldCamera", F)?.GetValue(pic) as Camera;
        sb.Append(" worldCamera=").Append(worldCamera != null ? worldCamera.name : "null");
        return sb.ToString();
    }

    /// <summary>Reports each UnitCombat.Attack gate for the controlled unit against the nearest zombie.</summary>
    public static string DiagnoseCombat()
    {
        var unit = FindSelectedUnit() as Zombera.Characters.Unit;
        var zombie = FindNearestZombie(unit);
        if (unit == null || zombie == null) return "unit or zombie missing";

        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
        var combat = unit.Combat;
        var ct = combat.GetType();
        var target = zombie.GetComponent<Zombera.Characters.UnitHealth>();
        var weapon = ct.GetField("weaponSystem", F)?.GetValue(combat);
        var sb = new System.Text.StringBuilder();
        sb.Append("cooldown=").Append(ct.GetProperty("IsAttackOnCooldown", F)?.GetValue(combat));
        sb.Append(" swinging=").Append(Zombera.Combat.CombatEncounterManager.Instance?.IsUnitSwinging(unit));
        sb.Append(" requireLOS=").Append(ct.GetField("requireLineOfSight", F)?.GetValue(combat));
        sb.Append(" LOS=").Append(ct.GetMethod("HasLineOfSightTo", F)?.Invoke(combat, new object[] { target }));
        sb.Append(" ranged=").Append(weapon?.GetType().GetProperty("IsRangedWeaponEquipped", F)?.GetValue(weapon));
        sb.Append(" armedMelee=").Append(ct.GetMethod("IsArmedMelee", F)?.Invoke(combat, null));
        sb.Append(" targetDead=").Append(target != null && target.IsDead);
        sb.Append(" dist=").Append(Vector3.Distance(unit.transform.position, zombie.transform.position).ToString("0.00"));
        return sb.ToString();
    }

    /// <summary>Why does the direct-control cone not see the zombie? Reports each filter step.</summary>
    public static string DiagnoseTarget()
    {
        var unit = FindSelectedUnit() as Zombera.Characters.Unit;
        if (unit == null) return "no controlled unit";

        var sb = new System.Text.StringBuilder();
        var manager = Zombera.Systems.UnitManager.Instance;
        sb.Append("unitManager=").Append(manager != null);
        if (manager == null) return sb.ToString();

        var near = manager.FindNearbyUnits(unit.transform.position, 3f, new System.Collections.Generic.List<Zombera.Characters.Unit>());
        sb.Append(" nearbyUnits(3m)=").Append(near.Count);
        foreach (var u in near)
        {
            if (u == null || u == unit) continue;
            var to = u.transform.position - unit.transform.position;
            to.y = 0f;
            var angle = Vector3.Angle(unit.transform.forward, to);
            sb.Append(" | ").Append(u.name).Append(" d=").Append(to.magnitude.ToString("0.00"))
              .Append(" angle=").Append(angle.ToString("0")).Append(" hostile=")
              .Append(Zombera.Factions.FactionManager.AreUnitsHostile(unit, u)).Append(" faction=").Append(u.Faction);
        }

        var enemies = manager.FindNearbyEnemies(unit, 2f, new System.Collections.Generic.List<Zombera.Characters.Unit>());
        sb.Append(" || enemies(2m)=").Append(enemies.Count).Append(" unitFaction=").Append(unit.Faction)
          .Append(" forward=").Append(unit.transform.forward);
        return sb.ToString();
    }

    private static Component FindSelectedUnit()
    {
        var registry = FindType("Zombera.Characters.DirectControl.DirectControlRegistry");
        var current = registry?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as Component;
        return current;
    }

    private static Type FindType(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(fullName);
            if (type != null) return type;
        }

        return null;
    }
}
