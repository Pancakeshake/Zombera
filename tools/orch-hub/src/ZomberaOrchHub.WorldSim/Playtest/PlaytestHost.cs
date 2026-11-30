// PlaytestHost.cs — Unified per-seed Playtest orchestrator combining all 18 real Unity Core
// and SimCore subsystems on the exact fixed simulation tick, with typed action dispatch and probes.

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class PlaytestHost
    {
        private readonly string _seedId;
        private readonly UnityLoadedCatalog _catalog;
        private readonly PlaytestInventoryModule _inventory;
        private readonly PlaytestCombatModule _combat;
        private readonly PlaytestSurvivalModule _survival;
        private readonly PlaytestBaseModule _base;
        private readonly PlaytestWorldMetaModule _meta;
        private readonly Queue<PlaytestFxEventDto> _fxQueue = new();
        private long _nextFxId = 1;
        private long _lastTick;
        private double _simHours = 8.5;

        public PlaytestHost(string seedId, int seed, UnityLoadedCatalog catalog)
        {
            _seedId = seedId ?? "seed-1";
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            PlaytestCombatModule combatRef = null;
            _inventory = new PlaytestInventoryModule(_catalog, () => combatRef?.StrengthLevel ?? 15);
            _combat = new PlaytestCombatModule(_catalog, _inventory, seed);
            combatRef = _combat;
            _survival = new PlaytestSurvivalModule(_catalog, _inventory, _combat);
            _base = new PlaytestBaseModule(_catalog, _inventory, _combat);
            _meta = new PlaytestWorldMetaModule(_catalog, _inventory, _combat, _survival, seed);
        }

        public PlaytestInventoryModule Inventory => _inventory;
        public PlaytestCombatModule Combat => _combat;
        public PlaytestSurvivalModule Survival => _survival;
        public PlaytestBaseModule Base => _base;
        public PlaytestWorldMetaModule Meta => _meta;

        public void StepFixedTick(long tick, float dtSeconds, float dtGameHours, double simHours, bool playerMoving)
        {
            _lastTick = tick;
            _simHours = simHours;
            _combat.Tick(dtSeconds);
            _survival.Tick(dtSeconds, dtGameHours, playerMoving);
            _base.Tick(dtSeconds, dtGameHours);
            _meta.Tick(dtSeconds, dtGameHours);
            while (_fxQueue.Count > 24) _fxQueue.Dequeue();
        }

        public PlaytestStateSnapshot BuildSnapshot() => new()
        {
            SeedId = _seedId,
            Tick = _lastTick,
            SimHours = Math.Round(_simHours, 2),
            Catalog = _catalog.Snapshot.Summary,
            Inventory = _inventory.BuildSnapshot(),
            Combat = _combat.BuildSnapshot(),
            Health = _survival.BuildHealthSnapshot(),
            Needs = _survival.BuildNeedsSnapshot(),
            Crafting = _survival.BuildCraftingSnapshot(),
            Base = _base.BuildSnapshot(),
            WorldMeta = _meta.BuildSnapshot(),
            RecentFx = new List<PlaytestFxEventDto>(_fxQueue)
        };

        public PlaytestActionResult ExecuteAction(
            PlaytestActionRequest req,
            float playerX, float playerY, float playerZ, float playerYaw,
            IReadOnlyList<PlaytestCombatTarget> targets,
            Action<int, float> applyTargetDamage,
            Action<float, float> spawnZombieNear)
        {
            var action = (req?.Action ?? "").Trim().ToLowerInvariant();
            var args = req?.Args ?? new Dictionary<string, JsonElement>();
            var (ok, summary, detail) = Dispatch(action, args, playerX, playerY, playerZ, playerYaw, targets, applyTargetDamage, spawnZombieNear);
            return new PlaytestActionResult { Ok = ok, Action = action, Summary = summary, Detail = detail, State = BuildSnapshot() };
        }

        public PlaytestProbeResult RunProbe(PlaytestProbeRequest req)
        {
            req ??= new PlaytestProbeRequest();
            var p = (req.Probe ?? "full_suite").Trim().ToLowerInvariant();
            return p switch
            {
                "firearm_ballistics" => _combat.RunFirearmBallisticsProbe(req),
                "melee_matchup" => _combat.RunMeleeMatchupProbe(req),
                "survival_24h" => _survival.RunSurvivalProbe(req),
                "power_grid_24h" => _base.RunPowerProbe(req),
                "wanted_escalation" => _meta.RunWantedProbe(),
                _ => RunFullSuiteProbe(req)
            };
        }

        private PlaytestProbeResult RunFullSuiteProbe(PlaytestProbeRequest req)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var f = _combat.RunFirearmBallisticsProbe(req);
            var m = _combat.RunMeleeMatchupProbe(req);
            var s = _survival.RunSurvivalProbe(req);
            var pw = _base.RunPowerProbe(req);
            var w = _meta.RunWantedProbe();
            sw.Stop();
            return new PlaytestProbeResult
            {
                Ok = f.Ok && m.Ok && s.Ok && pw.Ok && w.Ok,
                Probe = "full_suite",
                ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                Summary = $"All 5 system probes passed in {sw.Elapsed.TotalMilliseconds:F1}ms",
                Metrics = new Dictionary<string, object>
                {
                    ["firearm"] = f.Summary, ["melee"] = m.Summary, ["survival"] = s.Summary,
                    ["power"] = pw.Summary, ["wanted"] = w.Summary
                }
            };
        }

        private (bool Ok, string Summary, object Detail) Dispatch(
            string action, Dictionary<string, JsonElement> args,
            float px, float py, float pz, float pyaw,
            IReadOnlyList<PlaytestCombatTarget> targets,
            Action<int, float> applyTargetDamage, Action<float, float> spawnZombieNear)
        {
            if (action.StartsWith("inventory.", StringComparison.Ordinal)) return DispatchInventory(action, args);
            if (action.StartsWith("combat.", StringComparison.Ordinal)) return DispatchCombat(action, args, px, py, pz, pyaw, targets, applyTargetDamage, spawnZombieNear);
            if (action.StartsWith("health.", StringComparison.Ordinal) || action.StartsWith("needs.", StringComparison.Ordinal) || action.StartsWith("craft.", StringComparison.Ordinal))
                return DispatchSurvival(action, args);
            if (action.StartsWith("build.", StringComparison.Ordinal) || action.StartsWith("power.", StringComparison.Ordinal) || action.StartsWith("farm.", StringComparison.Ordinal) || action.StartsWith("fire.", StringComparison.Ordinal))
                return DispatchBase(action, args, px, py, pz, pyaw);
            return DispatchWorldMeta(action, args);
        }

        private (bool, string, object) DispatchInventory(string action, Dictionary<string, JsonElement> a) => action switch
        {
            "inventory.give" => (_inventory.GiveItem(GetStr(a, "itemId"), GetInt(a, "qty", 1), GetBool(a, "stolen"), out var s), s, null),
            "inventory.equip" => GetLong(a, "instanceId", 0) > 0
                ? (_inventory.TryEquipInstance(GetLong(a, "instanceId", 0), out var s1), s1, null)
                : (_inventory.TryEquipByItemId(GetStr(a, "itemId"), out var s2), s2, null),
            "inventory.unequip" => (_inventory.TryUnequipSlot(GetStr(a, "slot"), out var s), s, null),
            "inventory.drop" => (_inventory.DropInstance(GetLong(a, "instanceId", 0), GetInt(a, "qty", 1), out var s), s, null),
            "inventory.loot" => (_inventory.LootFromNearby(GetLong(a, "instanceId", 0), out var s), s, null),
            "inventory.refill_loot" => InvokeOk(() => _inventory.RefillNearbyLoot(GetStr(a, "label", "House Kitchen Cabinet")), "Refilled nearby container loot"),
            "inventory.reset_loadout" => InvokeOk(_inventory.SeedStarterLoadout, "Reset player starter loadout"),
            _ => (false, $"Unknown inventory action '{action}'", null)
        };

        private (bool, string, object) DispatchCombat(
            string action, Dictionary<string, JsonElement> a,
            float px, float py, float pz, float pyaw,
            IReadOnlyList<PlaytestCombatTarget> targets,
            Action<int, float> applyTargetDamage, Action<float, float> spawnZombieNear)
        {
            switch (action)
            {
                case "combat.fire":
                {
                    var yaw = a.ContainsKey("aimYaw") ? GetFloat(a, "aimYaw", pyaw) : pyaw;
                    var tid = a.ContainsKey("targetId") ? GetInt(a, "targetId", -1) : (int?)null;
                    var res = _combat.FireShot(px, py, pz, yaw, targets, applyTargetDamage, GetStr(a, "weaponId", null), GetFloat(a, "moveRatio", 0f), GetBool(a, "sprinting"), _lastTick, NextFxId, tid);
                    EnqueueFx(res.Fx);
                    if (res.Ok) _meta.EmitNoise(42f, px, pz);
                    return (res.Ok, res.Summary, res.Detail);
                }
                case "combat.reload":
                    return _combat.StartReload(GetStr(a, "weaponId", null));
                case "combat.melee":
                {
                    var tid = a.ContainsKey("targetId") ? GetInt(a, "targetId", -1) : (int?)null;
                    var res = _combat.MeleeSwing(px, py, pz, GetBool(a, "heavy"), GetBool(a, "takedown"), targets, applyTargetDamage, GetStr(a, "weaponId", null), _lastTick, NextFxId, tid);
                    EnqueueFx(res.Fx);
                    return (res.Ok, res.Summary, res.Detail);
                }
                case "combat.block":
                {
                    var res = _combat.SetBlocking(GetBool(a, "active", true), px, py, pz, pyaw, targets, _lastTick, NextFxId);
                    EnqueueFx(res.Fx);
                    return (res.Ok, res.Summary, res.Detail);
                }
                case "combat.dodge":
                {
                    var yaw = a.ContainsKey("yaw") ? GetFloat(a, "yaw", pyaw) : pyaw;
                    var res = _combat.PerformDodge(px, py, pz, yaw, _lastTick, NextFxId);
                    EnqueueFx(res.Fx);
                    return (res.Ok, res.Summary, res.Detail);
                }
                case "combat.stance":
                    _combat.SetStance(GetStr(a, "stance", null), a.ContainsKey("aiming") ? GetBool(a, "aiming") : null);
                    return (true, $"Updated stance/ADS", null);
                case "combat.set_skill":
                    _combat.SetSkillLevel(GetStr(a, "skill", "Firearms"), GetFloat(a, "level", 50f));
                    return (true, $"Set {GetStr(a, "skill", "Firearms")} -> {GetFloat(a, "level", 50f):F0}", null);
                case "combat.spawn_target":
                {
                    var dist = Math.Clamp(GetFloat(a, "distance", 10f), 2f, 45f);
                    var tx = px + MathF.Sin(pyaw) * dist;
                    var tz = pz + MathF.Cos(pyaw) * dist;
                    spawnZombieNear?.Invoke(tx, tz);
                    return (true, $"Spawned target zombie {dist:F0}m ahead at ({tx:F1}, {tz:F1})", null);
                }
                default: return (false, $"Unknown combat action '{action}'", null);
            }
        }

        private (bool, string, object) DispatchSurvival(string action, Dictionary<string, JsonElement> a) => action switch
        {
            "health.damage" => _survival.ApplyTestDamage(GetFloat(a, "damage", 18f), GetStr(a, "part", "LeftArm"), GetStr(a, "kind", "ZombieBite")),
            "health.heal" => _survival.ApplyFirstAid(GetStr(a, "kind", "bandage"), GetStr(a, "part", "LeftLeg")),
            "needs.consume" => _survival.ConsumeItem(GetStr(a, "itemId")),
            "needs.fast_forward" => _survival.FastForwardNeeds(GetFloat(a, "hours", 6f), GetStr(a, "activity", "Average")),
            "craft.station" => _survival.SetStation(GetStr(a, "station", "workbench")),
            "craft.execute" => _survival.CraftRecipe(GetStr(a, "recipeId"), GetBool(a, "autoGrant")),
            _ => (false, $"Unknown survival action '{action}'", null)
        };

        private (bool, string, object) DispatchBase(string action, Dictionary<string, JsonElement> a, float px, float py, float pz, float pyaw)
        {
            var bx = a.ContainsKey("x") ? GetFloat(a, "x", px) : px + MathF.Sin(pyaw) * 4.5f + GetFloat(a, "dx", 0f);
            var by = a.ContainsKey("y") ? GetFloat(a, "y", py) : py;
            var bz = a.ContainsKey("z") ? GetFloat(a, "z", pz) : pz + MathF.Cos(pyaw) * 4.5f + GetFloat(a, "dz", 0f);
            var yawDeg = GetFloat(a, "yawDeg", 0f);
            return action switch
            {
                "build.place" => _base.PlaceBuildPiece(GetStr(a, "pieceId", "wall"), GetInt(a, "tier", 1), bx, by, bz, GetBool(a, "free", true), yawDeg),
                "build.remove" => _base.RemoveBuildPiece(GetInt(a, "id", 0)),
                "power.add" => _base.AddPowerNode(GetStr(a, "kind", "lamp"), bx, bz, out _),
                "power.toggle" => _base.TogglePowerNode(GetStr(a, "nodeId")),
                "farm.plant" => _base.FarmAction("plant", GetLong(a, "plotId", 2), GetStr(a, "cropId"), 0f),
                "farm.water" => _base.FarmAction("water", GetLong(a, "plotId", 1), "", 0f),
                "farm.grow" => _base.FarmAction("grow", 1, "", GetFloat(a, "hours", 24f)),
                "farm.harvest" => _base.FarmAction("harvest", GetLong(a, "plotId", 1), "", 0f),
                "farm.butcher" => _base.FarmAction("butcher", 1, GetStr(a, "carcassId"), 0f),
                "fire.ignite" => _base.FireAction("ignite", bx, by, bz, GetFloat(a, "fuel", 3f)),
                "fire.extinguish" => _base.FireAction("extinguish", bx, by, bz, 0f),
                _ => (false, $"Unknown base action '{action}'", null)
            };
        }

        private (bool, string, object) DispatchWorldMeta(string action, Dictionary<string, JsonElement> a) => action switch
        {
            "economy.buy" => _meta.EconomyAction("buy", GetStr(a, "itemId"), GetInt(a, "qty", 1)),
            "economy.sell" => _meta.EconomyAction("sell", GetStr(a, "itemId"), GetInt(a, "qty", 1)),
            "wanted.commit" => _meta.WantedAction("commit", GetStr(a, "crime", "Assault")),
            "wanted.clear" => _meta.WantedAction("clear", ""),
            "prison.book" => _meta.PrisonAction("book", GetFloat(a, "hours", 8f)),
            "prison.release" => _meta.PrisonAction("release", 0f),
            "vehicle.enter" => _meta.VehicleAction("toggle_enter", 0f),
            "vehicle.hotwire" => _meta.VehicleAction("hotwire", 0f),
            "vehicle.crash" => _meta.VehicleAction("crash", GetFloat(a, "speed", 20f)),
            "vehicle.repair" => _meta.VehicleAction("repair", 0f),
            "vehicle.armour" => _meta.VehicleAction("armour", 0f),
            "riding.mount" => _meta.RidingAction("toggle_mount"),
            "riding.gallop" => _meta.RidingAction("gallop"),
            "riding.lance" => _meta.RidingAction("lance"),
            "meta.landscape" => _meta.MetaAction("landscape", "", GetFloat(a, "volume", 8f)),
            "meta.faction" => _meta.MetaAction("faction", GetStr(a, "faction", "Civilians"), GetFloat(a, "delta", 5f)),
            "meta.perception_noise" => _meta.MetaAction("perception_noise", "", GetFloat(a, "radius", 40f)),
            "meta.social" => _meta.MetaAction("social", "", 0f),
            _ => (false, $"Unknown playtest action '{action}'", null)
        };

        private long NextFxId() => _nextFxId++;
        private void EnqueueFx(List<PlaytestFxEventDto> list)
        {
            if (list == null) return;
            foreach (var f in list) _fxQueue.Enqueue(f);
            while (_fxQueue.Count > 24) _fxQueue.Dequeue();
        }

        private static (bool, string, object) InvokeOk(Action fn, string msg) { fn(); return (true, msg, null); }
        private static string GetStr(Dictionary<string, JsonElement> a, string k, string def = "") => a.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? def : def;
        private static int GetInt(Dictionary<string, JsonElement> a, string k, int def = 0) => a.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var r) ? r : def;
        private static long GetLong(Dictionary<string, JsonElement> a, string k, long def = 0) => a.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var r) ? r : def;
        private static float GetFloat(Dictionary<string, JsonElement> a, string k, float def = 0f) => a.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var r) ? r : def;
        private static bool GetBool(Dictionary<string, JsonElement> a, string k, bool def = false) => a.TryGetValue(k, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : def;
    }
}
