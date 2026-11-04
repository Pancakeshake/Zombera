// CraftedItemsProbe.Setup.cs - the p6 spawn/arena/placement helpers plus the p6e attacker survival block.
// The zombie is spawned by the same manager path p6 used and its AI is disabled so every swing is forced
// through CombatEncounterManager. A dead body is replaced through that same path (max 5), so an earlier
// item's hits cannot cost the run its later items or the unarmed control.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Data;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.Systems;

public static partial class CraftedItemsProbe
{
    private const int MaxAttackerReplacements = 5;

    private sealed class RecipeIngredientRead
    {
        public string Kind = "", Value = "";
        public int Qty;
        public bool Resolves;
    }

    private sealed class RecipeOutputRead
    {
        public string DefId = "";
        public int Qty;
        public bool Resolves, IsAuthoredItem;
    }

    private sealed class RecipeRead
    {
        public string ItemId = "", Status = "notExercised", Why = "", RecipeId = "";
        public bool Present;
        public readonly List<RecipeIngredientRead> Ingredients = new List<RecipeIngredientRead>(4);
        public readonly List<RecipeOutputRead> Outputs = new List<RecipeOutputRead>(2);
    }

    private static readonly List<RecipeRead> RecipeReads = new List<RecipeRead>(3);
    private static bool _recipeCatalogRead;
    private static string _recipeCatalogSource = "(not read)";

    /// <summary>
    ///     Read-only recipe block. The live world must already be up; this reads the catalog
    ///     CraftingService loaded from Assets/Resources/Zombera/Crafting/recipes.json through its
    ///     public API and never crafts, borrows a station, saves, opens UI or changes state.
    /// </summary>
    private static void CaptureRecipes()
    {
        RecipeReads.Clear();
        _recipeCatalogRead = false;
        _recipeCatalogSource = "(not read)";
        var host = UnityEngine.Object.FindFirstObjectByType<CraftingService>();
        if (host == null)
        {
            AddRecipeGap("no CraftingService host in the loaded world; CraftingService.Instance would self-create one");
            return;
        }

        var catalog = host.Catalog;
        if (catalog == null)
        {
            AddRecipeGap("CraftingService.Catalog returned null");
            return;
        }

        _recipeCatalogRead = true;
        _recipeCatalogSource = "CraftingService.Catalog (" + catalog.Count + " recipes)";
        var items = InventoryRuntime.Catalog;
        for (var i = 0; i < ItemIds.Length; i++) RecipeReads.Add(ReadRecipe(catalog, items, ItemIds[i]));
    }

    private static void AddRecipeGap(string why)
    {
        for (var i = 0; i < ItemIds.Length; i++) RecipeReads.Add(new RecipeRead { ItemId = ItemIds[i], Why = why });
    }

    private static RecipeRead ReadRecipe(RecipeCatalog catalog, ItemCatalog items, string itemId)
    {
        var read = new RecipeRead { ItemId = itemId, Status = "read" };
        if (!catalog.TryGet(itemId, out var recipe) || recipe == null)
        {
            read.Status = "absent";
            read.Why = "RecipeCatalog.TryGet('" + itemId + "') returned false";
            return read;
        }

        read.Present = true;
        read.RecipeId = recipe.Id;
        var authored = InventoryRuntime.TryGetDefinition(itemId, out var authoredItem) ? authoredItem : null;
        for (var i = 0; i < recipe.Outputs.Count; i++)
        {
            var line = recipe.Outputs[i];
            var resolves = InventoryRuntime.TryGetDefinition(line.DefId, out var outItem) && outItem != null;
            read.Outputs.Add(new RecipeOutputRead
            {
                DefId = line.DefId ?? "", Qty = line.Qty, Resolves = resolves,
                IsAuthoredItem = resolves && authored != null && outItem == authored
            });
        }

        for (var i = 0; i < recipe.Inputs.Count; i++)
        {
            var line = recipe.Inputs[i];
            var ingredient = new RecipeIngredientRead { Qty = line.Qty };
            if (line.UsesTag)
            {
                ingredient.Kind = "tag";
                ingredient.Value = line.Tag ?? "";
                ingredient.Resolves = items != null && items.ByTag(ingredient.Value).Count > 0;
            }
            else
            {
                ingredient.Kind = "defId";
                ingredient.Value = line.DefId ?? "";
                ingredient.Resolves = InventoryRuntime.TryGetDefinition(ingredient.Value, out _);
            }
            read.Ingredients.Add(ingredient);
        }
        return read;
    }

    private static ZombieType _zombieType;
    private static int _attackerReplacements;
    private static bool _attackerHooked;
    private static float _lastDamageAt, _lastDamageAmount, _damageTotal;
    private static string _lastDamageSource = "", _lastDamageSourceRole = "";
    private static string _stopReason = "";

    private static bool SpawnZombie(out string why)
    {
        why = null;
        _zombieType = _zombies.ResolveAmbientZombieTypeForSpawn();
        var forward = _player.transform.forward;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        var raw = _arena + forward * ZombieDistance;
        if (!NavMesh.SamplePosition(raw, out var hit, 2f, NavMesh.AllAreas)) { why = "no NavMesh at the 1 m spawn point"; return false; }
        var spawned = new List<ZombieController>(1);
        _zombies.SpawnZombieWave(_zombieType, hit.position, 1, 0f, spawned);
        _spawnApi = "ZombieManager.SpawnZombieWave(count=1, radius=0)";
        if (spawned.Count == 0)
        {
            // p6 SpawnFallback: the manager can also refuse via _runtimeSpawnSuppressed,
            // GetRuntimeZombieSpawner()==null or TryResolveValidatedSpawnPosition; the spawner's own
            // OutbreakGate backstop and prefab check are the last word either way.
            var spawner = UnityEngine.Object.FindFirstObjectByType<ZombieSpawner>();
            if (spawner != null)
            {
                var fallback = spawner.SpawnZombie(_zombieType, hit.position);
                if (fallback != null) spawned.Add(fallback);
                _spawnApi += " + ZombieSpawner.SpawnZombie";
            }
        }
        if (spawned.Count == 0) { why = "zombie spawn produced no controller (gate open=" + OutbreakGate.AllowsSpawning + ")"; return false; }
        _zombieController = spawned[0];
        OwnedZombies.Add(_zombieController);
        _zombie = _zombieController.Unit;
        if (_zombie == null || !_zombie.IsAlive) { why = "spawned zombie has no live Unit"; return false; }
        _zombieController.enabled = false; // p6: force every swing through the manager
        Warp(_zombie, hit.position);
        Warp(_player, _arena);
        _player.Controller?.Stop();
        _player.transform.forward = (hit.position - _player.transform.position).normalized;
        HookAttacker();
        return true;
    }

    /// <summary>p6e: record the last damage on this body, so a death has a source and a role.</summary>
    private static void HookAttacker()
    {
        UnhookAttacker();
        if (_zombie == null || _zombie.Health == null) return;
        _zombie.Health.Died += OnAttackerDied;
        _lastDamageAt = _lastDamageAmount = _damageTotal = 0f;
        _lastDamageSource = _lastDamageSourceRole = "";
        _attackerHooked = true;
    }

    private static void UnhookAttacker()
    {
        if (!_attackerHooked) return;
        if (_zombie != null && _zombie.Health != null) _zombie.Health.Died -= OnAttackerDied;
        _attackerHooked = false;
    }

    private static void OnAttackerDamaged(UnitDamagedEvent e)
    {
        if (_zombie == null || e.UnitObject != _zombie.gameObject) return;
        _lastDamageAt = Time.time;
        _lastDamageAmount = e.Amount;
        _damageTotal += e.Amount;
        var source = e.DamageSource;
        _lastDamageSource = source != null ? source.name : "<none>";
        var unit = source != null ? source.GetComponent<Unit>() : null;
        _lastDamageSourceRole = unit != null ? unit.Role.ToString() : (source != null ? "non-unit" : "<none>");
    }

    /// <summary>UnitHealth.Died for the probe's body: the death record exists even if the bus is quiet.</summary>
    private static void OnAttackerDied()
    {
        if (_zombie == null) return;
        if (Deaths.Count > 0 && Deaths[Deaths.Count - 1].Unit.StartsWith("attacker:", System.StringComparison.Ordinal) &&
            Deaths[Deaths.Count - 1].At >= Time.time - 0.5f) return;
        Deaths.Add(new DeathRecord
        {
            Unit = "attacker:" + _zombie.name,
            Source = _lastDamageSource,
            SourceRole = _lastDamageSourceRole,
            Health = CurrentZombieHealth(),
            DamageTotal = _damageTotal,
            LastDamageAt = _lastDamageAt,
            At = Time.time
        });
    }

    /// <summary>
    ///     Called before every item and whenever the body dies. A live body is kept; a dead/missing/pooled one
    ///     is destroyed and re-spawned through the SAME SpawnZombieWave path, bounded at 5 and reported.
    /// </summary>
    private static bool EnsureAttackerAvailable(out string reason)
    {
        reason = null;
        if (_zombie != null && _zombieController != null && _zombieController.gameObject.activeInHierarchy &&
            _zombie.IsAlive) return true;

        if (_attackerReplacements >= MaxAttackerReplacements)
        {
            _stopReason = "attacker unavailable after " + _attackerReplacements + " replacement(s); not replacing again";
            reason = _stopReason;
            return false;
        }

        var source = DeathSourceFor("attacker");
        DestroyOldAttacker();
        if (!SpawnZombie(out var why))
        {
            _stopReason = "attacker replacement " + (_attackerReplacements + 1) + " failed: " + why;
            reason = _stopReason;
            return false;
        }

        _attackerReplacements++;
        _stopReason = "";
        Gaps.Add("attacker replaced (" + _attackerReplacements + "/" + MaxAttackerReplacements +
                 ") after death source " + source + "; health read back " + F(CurrentZombieHealth()));
        return true;
    }

    private static void DestroyOldAttacker()
    {
        if (_manager != null && _zombie != null) _manager.TryDisengageUnit(_zombie, "p9-probe-attacker-replaced");
        UnhookAttacker();
        if (_zombieController != null) UnityEngine.Object.Destroy(_zombieController.gameObject);
        else if (_zombie != null) UnityEngine.Object.Destroy(_zombie.gameObject);
        _zombieController = null;
        _zombie = null;
    }

    private static float CurrentZombieHealth() =>
        _zombie != null && _zombie.Health != null ? _zombie.Health.CurrentHealth : 0f;

    private static bool TryFindArena(Vector3 origin, out Vector3 arena)
    {
        var rings = new[] { 8f, 12f, 16f, 24f, 32f };
        foreach (var radius in rings)
            for (var i = 0; i < 12; i++)
            {
                var angle = (Mathf.PI * 2f / 12) * i;
                var candidate = origin + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                if (!NavMesh.SamplePosition(candidate, out var hit, 2f, NavMesh.AllAreas)) continue;
                arena = hit.position;
                return true;
            }
        arena = origin;
        return false;
    }

    private static void Warp(Unit unit, Vector3 position)
    {
        if (unit == null) return;
        var agent = unit.GetComponent<NavMeshAgent>();
        if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(position);
        else unit.transform.position = position;
    }
}
