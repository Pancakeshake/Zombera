// GodotWorldLootSystem.cs — Milestone G27 real Tier-1 Zombera.Inventory & Zombera.Economy
// world loot manager: lazily generates deterministic seeded container contents via
// ContainerLootGenerator + CorpseLootPlanner, enforces TheftRules & LootTheftRules,
// transfers items into live GameSimWorldHost player inventory, and persists via LootContainerSaveDataV1.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Economy;
using Zombera.Inventory;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed class WorldLootContainer
    {
        public string Id = "";
        public string DisplayName = "";
        public string RoomType = "";
        public string ArchetypeKey = "";
        public ContainerKind Kind = ContainerKind.Crate;
        public Vector3 WorldPos;
        public int BuildingIndex = -1;
        public ItemOwner Owner = ItemOwner.None;
        public TheftDecision TheftDecision = TheftDecision.NotTheft;
        public ItemContainer Container;
        public bool LootGenerated;
        public bool IsCorpse;
        public bool CorpseIsMilitary;
        public int CorpseVictimPersonId = -1;
    }

    public sealed partial class GodotWorldLootSystem
    {
        public const float DefaultInteractRadiusM = 2.6f;

        private readonly Dictionary<string, WorldLootContainer> _byId = new(StringComparer.Ordinal);
        private readonly List<WorldLootContainer> _containers = new(64);
        private readonly ItemInstanceIdAllocator _ids = new(50000);
        private readonly List<ItemInstance> _scratchRemoved = new(16);
        private readonly List<string> _scratchGarments = new(8);
        private readonly GodotLootContainerVisuals _visuals = new();

        private ZomberaMain _host;
        private ItemCatalog _catalog;
        private ItemFactory _factory;
        private LootTableSet _tables;
        private string _openContainerId;
        private uint _worldSeed = 1u;
        private int _lastSyncedBuildingIdx = -2;
        private int _lastSyncedPropCount = -1;

        public ItemCatalog Catalog => _catalog;
        public GodotLootContainerVisuals Visuals => _visuals;
        public int ContainerCount => _containers.Count;
        public IReadOnlyList<WorldLootContainer> Containers => _containers;
        public WorldLootContainer OpenContainer =>
            !string.IsNullOrEmpty(_openContainerId) && _byId.TryGetValue(_openContainerId, out var c) ? c : null;

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            _worldSeed = unchecked((uint)(host?.WorldScene?.Seed ?? 1));
            var repoRoot = host?.AssetPaths?.RepoRoot ?? @"A:\Zombera";
            var loaded = UnityAssetCatalogLoader.Load(repoRoot);
            _catalog = loaded.ItemCatalog;
            GodotLootTableCatalog.EnsureLootItemsRegistered(_catalog);
            host?.SimHost?.AttachPlaytestCatalog(loaded);

            _factory = new ItemFactory(_catalog, _ids);
            _tables = GodotLootTableCatalog.BuildLootTableSet();
            _visuals.Initialize(host);
            SeedRoadsideAndDistrictContainers();
            // R3-8 (#16 Box 1): Remove meshless roadside containers around CityCenter that floated in backyard grass/trees.
            RemoveContainer("world:alley_crate_01");
            RemoveContainer("world:clinic_locker_01");
            RemoveContainer("world:trader_crate_01");
        }

        public void Update(float dt)
        {
            var p = _host?.LastFrame?.Player;
            var fx = p?.X ?? _host?.CameraController?.TargetXZ.X ?? _host?.CityCenter.X ?? 0f;
            var fz = p?.Z ?? _host?.CameraController?.TargetXZ.Y ?? _host?.CityCenter.Y ?? 0f;
            var fy = p?.Y ?? _host?.WorldScene?.Terrain?.Sample(fx, fz) ?? 0f;
            _visuals.Update(dt, new Vector3(fx, fy, fz), _containers, _openContainerId);

            if (_host?.Subsystems?.InteriorSystem is not GodotInteriorDresser dresser) return;
            var bldgIdx = dresser.ActiveCutawayBuildingIndex;
            var props = dresser.ActiveProps;
            if (bldgIdx < 0 || props == null || props.Count == 0) return;
            if (bldgIdx == _lastSyncedBuildingIdx && props.Count == _lastSyncedPropCount) return;

            _lastSyncedBuildingIdx = bldgIdx;
            _lastSyncedPropCount = props.Count;
            SyncInteriorBuildingProps(bldgIdx, props);
        }

        public WorldLootContainer FindNearestContainer(Vector3 playerPos, float maxDist = DefaultInteractRadiusM)
        {
            WorldLootContainer best = null;
            var bestSq = maxDist * maxDist;
            for (var i = 0; i < _containers.Count; i++)
            {
                var c = _containers[i];
                if (MathF.Abs(c.WorldPos.Y - playerPos.Y) > 2.4f) continue;
                var dx = c.WorldPos.X - playerPos.X;
                var dz = c.WorldPos.Z - playerPos.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq <= bestSq) { bestSq = dSq; best = c; }
            }
            return best;
        }

        public WorldLootContainer FindNearestPromptableContainer(Vector3 fallbackPos, float maxDist = DefaultInteractRadiusM)
        {
            if (_host?.HideHud == true) return null;
            if (_host?.Subsystems?.GameplaySystem is GodotPlaytestController pt
                && (pt.IsMenuActive || pt.IsBuildModeActive || pt.DriveController?.IsActive == true
                    || pt.CrimsonUi?.ActivePanelIndex >= 0 || pt.DiagHelp?.IsControlsOpen == true || pt.RedPen?.IsOpen == true))
                return null;
            var livePos = _host?.LastFrame?.Player is { } pl ? new Vector3(pl.X, pl.Y, pl.Z) : fallbackPos;
            if (_host?.CameraController is { } cam)
            {
                float cdx = cam.TargetXZ.X - livePos.X, cdz = cam.TargetXZ.Y - livePos.Z;
                if (cdx * cdx + cdz * cdz > 22f * 22f) return null;
            }
            return FindNearestContainer(livePos, MathF.Min(maxDist, DefaultInteractRadiusM));
        }

        public WorldLootContainer OpenNearestContainer(Vector3 playerPos, float maxDist = DefaultInteractRadiusM)
        {
            var nearest = FindNearestContainer(playerPos, maxDist);
            return nearest != null ? OpenContainerById(nearest.Id) : null;
        }

        public WorldLootContainer OpenContainerById(string containerId)
        {
            if (string.IsNullOrWhiteSpace(containerId) || !_byId.TryGetValue(containerId, out var entry)) return null;
            EnsureGenerated(entry);
            _openContainerId = entry.Id;
            _visuals.MarkContainerOpened(entry.Id);
            PlayAudioCue("loot_open", entry.WorldPos);
            return entry;
        }

        public void CloseOpenContainer() => _openContainerId = null;

        public bool TakeItem(string containerId, int itemIndex, out string toast)
        {
            toast = "";
            if (string.IsNullOrWhiteSpace(containerId) || !_byId.TryGetValue(containerId, out var entry))
            { toast = "Container not found"; return false; }

            EnsureGenerated(entry);
            var contents = entry.Container.Contents;
            if (itemIndex < 0 || itemIndex >= contents.Count)
            { toast = "Item slot empty"; return false; }

            var inst = contents[itemIndex];
            var defName = _catalog.TryGet(inst.DefId, out var def) ? def.DisplayName : inst.DefId;
            if (!TryTransferItemToPlayer(entry, inst, out var transferErr))
            { toast = transferErr; return false; }

            _scratchRemoved.Clear();
            entry.Container.TryRemoveInstance(inst.InstanceId, inst.Quantity, _scratchRemoved);
            var prefix = entry.TheftDecision.IsTheft ? "[STOLEN] " : "";
            toast = $"{prefix}+{inst.Quantity} {defName}";
            EmitLootFeedback(entry.WorldPos, $"+{inst.Quantity} {defName}");
            PlayAudioCue("ui_click", entry.WorldPos);
            return true;
        }

        public int TakeAll(string containerId, out string toast)
        {
            toast = "";
            if (string.IsNullOrWhiteSpace(containerId) || !_byId.TryGetValue(containerId, out var entry))
            { toast = "Container not found"; return 0; }

            EnsureGenerated(entry);
            var takenCount = 0;
            var totalQty = 0;
            for (var i = entry.Container.Contents.Count - 1; i >= 0; i--)
            {
                var inst = entry.Container.Contents[i];
                if (!TryTransferItemToPlayer(entry, inst, out _)) continue;
                _scratchRemoved.Clear();
                if (entry.Container.TryRemoveInstance(inst.InstanceId, inst.Quantity, _scratchRemoved))
                {
                    takenCount++;
                    totalQty += inst.Quantity;
                }
            }

            if (takenCount <= 0)
            {
                toast = entry.Container.Contents.Count == 0 ? $"{entry.DisplayName} is empty" : "Inventory full";
                return 0;
            }
            var tag = entry.TheftDecision.IsTheft ? "[STOLEN] " : "";
            toast = $"{tag}Looted {takenCount} stack(s) ({totalQty} items) from {entry.DisplayName}";
            EmitLootFeedback(entry.WorldPos, $"+{totalQty} LOOTED");
            PlayAudioCue("loot_open", entry.WorldPos);
            return takenCount;
        }

        public WorldLootContainer SpawnCorpseLoot(int entityId, Vector3 pos, bool isMilitary = false, bool ownerDeadOrTurned = true)
        {
            var id = $"corpse:{entityId}";
            if (_byId.TryGetValue(id, out var existing)) return existing;
            var theft = LootTheftRules.Decide(entityId, "", ownerDeadOrTurned);
            var owner = ownerDeadOrTurned ? ItemOwner.None : ItemOwner.Person(entityId);
            return RegisterContainer(
                id, isMilitary ? "Military Corpse" : "Zombie Corpse",
                ContainerKind.Corpse, "corpse", isMilitary ? "police" : "zombie",
                pos, -1, owner, theft, isCorpse: true, isMilitary: isMilitary, victimPersonId: entityId);
        }

        public List<LootContainerSaveDataV1> CaptureSaveData()
        {
            var list = new List<LootContainerSaveDataV1>();
            for (var i = 0; i < _containers.Count; i++)
            {
                var c = _containers[i];
                if (!c.LootGenerated) continue;
                var rec = new LootContainerSaveDataV1
                {
                    containerId = c.Id,
                    position = new V1Position { x = c.WorldPos.X, y = c.WorldPos.Y, z = c.WorldPos.Z },
                    lootGenerated = true,
                    itemIds = new List<string>(c.Container.Contents.Count),
                    quantities = new List<int>(c.Container.Contents.Count)
                };
                for (var j = 0; j < c.Container.Contents.Count; j++)
                {
                    rec.itemIds.Add(c.Container.Contents[j].DefId);
                    rec.quantities.Add(c.Container.Contents[j].Quantity);
                }
                list.Add(rec);
            }
            return list;
        }

        public void RestoreSaveData(List<LootContainerSaveDataV1> saved)
        {
            if (saved == null) return;
            for (var i = 0; i < saved.Count; i++)
            {
                var rec = saved[i];
                if (rec == null || string.IsNullOrWhiteSpace(rec.containerId)) continue;
                if (!_byId.TryGetValue(rec.containerId, out var entry))
                {
                    if (rec.position == null) continue;
                    var pos = new Vector3(rec.position.x, rec.position.y, rec.position.z);
                    var isSelfTest = rec.containerId.StartsWith("st_", StringComparison.Ordinal);
                    if (!isSelfTest && MathF.Abs(pos.X) < 0.01f && MathF.Abs(pos.Z) < 0.01f) continue;
                    if (!TryRegisterRestoredContainer(rec.containerId, pos, out entry)) continue;
                }

                _scratchRemoved.Clear();
                entry.Container.RemoveAll(_scratchRemoved);
                entry.LootGenerated = rec.lootGenerated;
                if (!rec.lootGenerated || rec.itemIds == null) continue;

                var count = Math.Min(rec.itemIds.Count, rec.quantities?.Count ?? 0);
                for (var j = 0; j < count; j++)
                {
                    var itemId = rec.itemIds[j];
                    var qty = Math.Max(1, rec.quantities[j]);
                    if (!_catalog.TryGet(itemId, out _)) continue;
                    entry.Container.TryAdd(_factory.Create(itemId, qty), out _);
                }
            }
        }

        private void EnsureGenerated(WorldLootContainer entry)
        {
            if (entry == null || entry.LootGenerated) return;
            var stage = ResolveOutbreakStage();
            var ctx = new LootRollContext(
                entry.Id, entry.Kind, entry.RoomType, "", entry.ArchetypeKey,
                stage, wealthTier: entry.Kind == ContainerKind.Locker ? 3 : 2, _worldSeed);
            ContainerLootGenerator.Generate(entry.Container, in ctx, _tables, _factory, null);
            if (entry.IsCorpse)
            {
                _scratchGarments.Clear();
                CorpseLootPlanner.CopyGarmentDefIds(
                    _catalog, GodotLootTableCatalog.BuildCorpseOutfit(entry.CorpseIsMilitary),
                    entry.Container.Contents, _scratchGarments);
                for (var i = 0; i < _scratchGarments.Count; i++)
                    entry.Container.TryAdd(_factory.Create(_scratchGarments[i], 1), out _);
            }
            entry.LootGenerated = true;
        }

        private void SyncInteriorBuildingProps(int bldgIdx, IReadOnlyList<GodotResolvedInteriorProp> props)
        {
            var bldgs = _host?.WorldScene?.Buildings;
            var b = (bldgs != null && bldgIdx >= 0 && bldgIdx < bldgs.Count) ? bldgs[bldgIdx] : null;
            var use = b?.Use ?? "";
            var halfW = b != null ? Math.Clamp(b.Width, 4.5f, 24f) * 0.5f - 0.35f : 10f;
            var halfD = b != null ? Math.Clamp(b.Depth, 4.5f, 24f) * 0.5f - 0.35f : 10f;
            var cs = b != null ? MathF.Cos(b.YawRad) : 1f;
            var sn = b != null ? MathF.Sin(b.YawRad) : 0f;

            for (var i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (!GodotLootTableCatalog.TryClassifyInteriorProp(p, use, out var spec)) continue;
                var worldPos = p.WorldPosition;
                if (b != null)
                {
                    // Unified +b.YawRad rotation: world = b + (c*lx + s*lz, -s*lx + c*lz); clamp strictly inside building walls!
                    var dx = worldPos.X - b.X; var dz = worldPos.Z - b.Z;
                    var lx = cs * dx - sn * dz; var lz = sn * dx + cs * dz;
                    if (MathF.Abs(lx) > halfW + 0.50f || MathF.Abs(lz) > halfD + 0.50f) continue;
                    lx = Math.Clamp(lx, -halfW, halfW); lz = Math.Clamp(lz, -halfD, halfD);
                    worldPos = new Vector3(b.X + cs * lx + sn * lz, worldPos.Y, b.Z - sn * lx + cs * lz);
                }
                var id = $"bldg:{bldgIdx}:prop:{p.Id}:{i}";
                if (_byId.ContainsKey(id) || HasBuildingContainerNear(bldgIdx, worldPos, 0.85f)) continue;
                var (owner, theft) = EvaluateBuildingOwnership(bldgIdx, spec.IsShopOwned);
                RegisterContainer(id, spec.DisplayName, spec.Kind, spec.RoomType, spec.ArchetypeKey, worldPos, bldgIdx, owner, theft);
            }
        }

        private bool HasBuildingContainerNear(int bldgIdx, Vector3 pos, float radiusM)
        {
            var rSq = radiusM * radiusM;
            for (var i = 0; i < _containers.Count; i++)
            {
                var c = _containers[i];
                if (c.BuildingIndex != bldgIdx) continue;
                var dx = c.WorldPos.X - pos.X; var dz = c.WorldPos.Z - pos.Z;
                if (dx * dx + dz * dz <= rSq) return true;
            }
            return false;
        }

        private (ItemOwner Owner, TheftDecision Theft) EvaluateBuildingOwnership(int bldgIdx, bool isShop)
        {
            var activeStart = _host?.GameStartApplier?.ActiveGameStart;
            if (activeStart != null && activeStart.OwnsHome && activeStart.OwnedBuildingIndex == bldgIdx)
                return (ItemOwner.Player, TheftRules.Decide(ItemOwner.Player, false));

            var stage = ResolveOutbreakStage();
            var abandoned = stage == OutbreakStage.Collapse;
            if (isShop)
            {
                var owner = abandoned ? ItemOwner.None : ItemOwner.Faction("traders");
                return (owner, TheftRules.Decide(owner, abandoned));
            }
            var houseOwner = ItemOwner.Household($"house:{bldgIdx}");
            return (houseOwner, TheftRules.Decide(houseOwner, residentsAllDeadOrTurned: stage != OutbreakStage.PreOutbreak));
        }

        private OutbreakStage ResolveOutbreakStage()
        {
            var phase = (_host?.LastFrame?.OutbreakPhase ?? "outbreak").ToLowerInvariant();
            if (phase.Contains("collapse") || phase.Contains("apocalypse") || phase.Contains("overrun")) return OutbreakStage.Collapse;
            if (phase.Contains("pre") || phase.Contains("incipient")) return OutbreakStage.PreOutbreak;
            return OutbreakStage.Outbreak;
        }

        private bool TryTransferItemToPlayer(WorldLootContainer entry, ItemInstance inst, out string error)
        {
            error = "";
            var sim = _host?.SimHost;
            if (sim == null) return true;
            var res = sim.ExecutePlaytestAction(new PlaytestActionRequest
            {
                Action = "inventory.give",
                Args = new Dictionary<string, JsonElement>
                {
                    ["itemId"] = JsonSerializer.SerializeToElement(inst.DefId),
                    ["qty"] = JsonSerializer.SerializeToElement(inst.Quantity),
                    ["stolen"] = JsonSerializer.SerializeToElement(entry.TheftDecision.IsTheft)
                }
            });
            if (res == null || !res.Ok) { error = res?.Summary ?? "Carry weight limit reached"; return false; }
            return true;
        }

        private bool TryRegisterRestoredContainer(string containerId, Vector3 pos, out WorldLootContainer entry)
        {
            entry = null;
            if (containerId.StartsWith("enterable:", StringComparison.OrdinalIgnoreCase))
            {
                var parts = containerId.Split(':');
                if (parts.Length >= 2 && int.TryParse(parts[1], out var bIdx))
                {
                    if (HasBuildingContainerNear(bIdx, pos, 1.8f)) return false;
                    var bldgs = _host?.WorldScene?.Buildings;
                    var use = (bldgs != null && bIdx >= 0 && bIdx < bldgs.Count) ? bldgs[bIdx].Use : "";
                    var spec = GodotLootTableCatalog.ClassifyBuildingFallback(use);
                    var (owner, theft) = EvaluateBuildingOwnership(bIdx, spec.IsShopOwned);
                    entry = RegisterContainer(containerId, spec.DisplayName, spec.Kind, spec.RoomType, spec.ArchetypeKey, pos, bIdx, owner, theft);
                    return true;
                }
            }
            entry = RegisterContainer(containerId, "Supply Crate", ContainerKind.Crate, "stockroom", "warehouse", pos, -1, ItemOwner.None, TheftDecision.NotTheft);
            return true;
        }

        private WorldLootContainer RegisterContainer(
            string id, string displayName, ContainerKind kind, string roomType, string archetypeKey,
            Vector3 worldPos, int bldgIdx, ItemOwner owner, TheftDecision theft,
            bool isCorpse = false, bool isMilitary = false, int victimPersonId = -1)
        {
            var c = new ItemContainer(id, owner, new WeightCapacity(() => 120f), _ids, _catalog);
            var entry = new WorldLootContainer
            {
                Id = id, DisplayName = displayName, Kind = kind, RoomType = roomType, ArchetypeKey = archetypeKey,
                WorldPos = worldPos, BuildingIndex = bldgIdx, Owner = owner, TheftDecision = theft,
                Container = c, IsCorpse = isCorpse, CorpseIsMilitary = isMilitary, CorpseVictimPersonId = victimPersonId
            };
            _byId[id] = entry;
            _containers.Add(entry);
            return entry;
        }

        private void RemoveContainer(string id)
        {
            if (!_byId.Remove(id, out var entry)) return;
            _containers.Remove(entry);
            _visuals.ClearContainerState(id);
            if (_openContainerId == id) _openContainerId = null;
        }

        private void PlayAudioCue(string cue, Vector3 pos) =>
            (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.PlaySpatialCue(cue, pos);

        private void EmitLootFeedback(Vector3 pos, string text) =>
            (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.CombatFeedback?.SpawnLootOrCraft(pos + new Vector3(0f, 1.35f, 0f), text);
    }
}
