// GameSimWorldHost.Playtest.cs — Partial wiring PlaytestHost (all 18 linked real Unity Core/SimCore
// systems + live Unity YAML catalog) into GameSimWorldHost's fixed-tick loop and 3D world entities.

using System;
using System.Collections.Generic;
using ZomberaOrchHub.WorldSim.Playtest;

namespace ZomberaOrchHub.WorldSim
{
    public sealed partial class GameSimWorldHost
    {
        private PlaytestHost _playtest;
        private UnityLoadedCatalog _playtestCatalog;

        public void AttachPlaytestCatalog(UnityLoadedCatalog catalog)
        {
            lock (_gate)
            {
                _playtestCatalog = catalog;
                if (_playtest == null && catalog != null)
                    _playtest = new PlaytestHost(_seedId, _scene.Seed, catalog);
            }
        }

        private PlaytestHost EnsurePlaytest()
        {
            if (_playtest != null) return _playtest;
            _playtestCatalog ??= UnityAssetCatalogLoader.Load(@"A:\Zombera");
            _playtest = new PlaytestHost(_seedId, _scene.Seed, _playtestCatalog);
            return _playtest;
        }

        private void StepPlaytestFixedTick(float dtSeconds)
        {
            if (_playtest == null) return;
            var dtGameHours = (dtSeconds / 3600f) * 30f; // 1 real min = 30 game min parity
            _playtest.StepFixedTick(_fixedTick, dtSeconds, dtGameHours, _simHours, _playerMoving);
        }

        public PlaytestStateSnapshot GetPlaytestState()
        {
            lock (_gate) return EnsurePlaytest().BuildSnapshot();
        }

        public PlaytestActionResult ExecutePlaytestAction(PlaytestActionRequest req)
        {
            lock (_gate)
            {
                var pt = EnsurePlaytest();
                var targets = BuildCombatTargets();
                var py = _scene.Terrain.Sample(_playerX, _playerZ);
                var res = pt.ExecuteAction(req, _playerX, py, _playerZ, _playerYaw, targets, ApplyZombieDamage, SpawnTargetZombieAt);
                if (!string.IsNullOrWhiteSpace(res.Summary))
                    LogEvent("playtest", res.Summary);
                return res;
            }
        }

        public PlaytestProbeResult RunPlaytestProbe(PlaytestProbeRequest req)
        {
            lock (_gate) return EnsurePlaytest().RunProbe(req);
        }

        private List<PlaytestCombatTarget> BuildCombatTargets()
        {
            var list = new List<PlaytestCombatTarget>(_zombies.Count);
            for (var i = 0; i < _zombies.Count; i++)
            {
                var z = _zombies[i];
                if (z.Health <= 0f) continue;
                list.Add(new PlaytestCombatTarget
                {
                    Id = z.Id,
                    Kind = "Zombie",
                    X = z.X,
                    Y = _scene.Terrain.Sample(z.X, z.Z),
                    Z = z.Z,
                    Health = z.Health,
                    AgilityLevel = 6f
                });
            }
            return list;
        }

        private void ApplyZombieDamage(int zombieId, float damage)
        {
            if (damage <= 0f) return;
            for (var i = _zombies.Count - 1; i >= 0; i--)
            {
                if (_zombies[i].Id != zombieId) continue;
                _zombies[i].Health = MathF.Max(0f, _zombies[i].Health - damage);
                if (_zombies[i].Health <= 0f)
                {
                    LogEvent("combat", $"Zombie #{zombieId} eliminated");
                    _zombies.RemoveAt(i);
                }
                return;
            }
        }

        private void SpawnTargetZombieAt(float x, float z)
        {
            if (_zombies.Count >= Math.Max(16, _tuning.MaxZombies + 12)) _zombies.RemoveAt(0);
            var id = _nextZombieId++;
            var yaw = MathF.Atan2(_playerX - x, _playerZ - z);
            _zombies.Add(new ActiveZombie { Id = id, X = x, Z = z, Yaw = yaw, Speed = 0f, State = "chasing", Health = 80f });
        }

        private PlaytestFrameOverlayDto BuildPlaytestOverlay()
        {
            var pt = EnsurePlaytest();
            var snap = pt.BuildSnapshot();
            return new PlaytestFrameOverlayDto
            {
                EquippedWeapon = snap.Combat.EquippedWeaponName,
                MagRounds = snap.Combat.MagRounds,
                MagCapacity = snap.Combat.MagCapacity,
                ReserveRounds = snap.Combat.ReserveRounds,
                Hp = snap.Health.Hp,
                HealthState = snap.Health.HealthState,
                WantedStars = snap.WorldMeta.WantedStars,
                Cash = snap.Inventory.Cash,
                CarryBand = snap.Inventory.CarryBand,
                PlacedPieces = snap.Base.PlacedPieces,
                PowerNodes = snap.Base.PowerNodes,
                FarmPlots = snap.Base.FarmPlots,
                Fires = snap.Base.Fires,
                RecentFx = snap.RecentFx
            };
        }

        private void AppendPlaytestSystemStatuses(List<GameSimSystemStatusDto> list)
        {
            var pt = EnsurePlaytest();
            var snap = pt.BuildSnapshot();
            list.Add(new() { Name = "Inventory & Equipment", Status = "shared", Source = "UnityCore/Inventory + .asset YAML", Detail = $"{snap.Inventory.Items.Count} stacks · {snap.Inventory.UsedWeightKg:F1}/{snap.Inventory.LimitWeightKg:F0}kg ({snap.Inventory.CarryBand}) · {snap.Catalog.ItemCount} real items" });
            list.Add(new() { Name = "Firearms & Ballistics", Status = "shared", Source = "Firearms/Core + WeaponData.asset", Detail = $"{snap.Combat.EquippedWeaponName} ({snap.Combat.MagRounds}/{snap.Combat.MagCapacity} · {snap.Catalog.WeaponCount} weapons)" });
            list.Add(new() { Name = "Health, Needs & Crafting", Status = "shared", Source = "UnityCore/{Health,Needs,Crafting}", Detail = $"HP {snap.Health.Hp:F0}/{snap.Health.MaxHp:F0} ({snap.Health.HealthState}) · {snap.Needs.WeightBand} · {snap.Crafting.TotalRecipes} recipes" });
            list.Add(new() { Name = "Building, Power, Farm & Fire", Status = "shared", Source = "UnityCore/{Building,Power,Farming,Fire}", Detail = $"{snap.Base.CatalogPieceCount} build pcs · {snap.Base.PowerProducedWatts:F0}W/{snap.Base.PowerDemandWatts:F0}W · {snap.Base.FarmPlots.Count} plots · {snap.Base.Fires.Count} fires" });
            list.Add(new() { Name = "Economy, Wanted & Prison", Status = "shared", Source = "UnityCore/{Economy,Wanted,Prison}", Detail = $"${snap.Inventory.Cash} · Wanted {snap.WorldMeta.WantedStars}★ · Prison {snap.WorldMeta.PrisonerCount}" });
            list.Add(new() { Name = "Driving, Riding, Factions & AI", Status = "shared", Source = "UnityCore/{Driving,Riding,Jobs} + SimCore", Detail = $"{snap.WorldMeta.VehicleSummary} · {snap.WorldMeta.RidingSummary} · {snap.WorldMeta.PerceptionActivePairs} perc pairs" });
        }
    }
}
