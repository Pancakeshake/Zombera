using System;
using System.Collections.Generic;
using UnityEngine.Serialization;
using Zombera.Farming;
using Zombera.Landscaping;
using Zombera.Wanted.Host;

namespace Zombera.Core
{
    [Serializable]
    public sealed class GameSaveData
    {
        public SaveMetadata metadata = new();
        [FormerlySerializedAs("Player")] public PlayerSaveData player = new();
        [FormerlySerializedAs("Squad")] public List<SquadMemberSaveData> squad = new();
        [FormerlySerializedAs("Inventory")] public InventorySaveData inventory = new();
        [FormerlySerializedAs("WorldChunks")] public List<WorldChunkSaveData> worldChunks = new();
        [FormerlySerializedAs("Zombies")] public List<ZombieSaveData> zombies = new();

        /// <summary>Every owned or dead horse (HorseSaveProvider). Older saves load this list empty.</summary>
        public List<HorseSaveData> horses = new();
        [FormerlySerializedAs("Bases")] public List<BaseSaveData> bases = new();

        [FormerlySerializedAs("LootContainers")]
        public List<LootContainerSaveData> lootContainers = new();

        public List<LoosePickupSaveData> loosePickups = new();
        public List<string> collectedClutter = new();

        [FormerlySerializedAs("ProceduralWorld")]
        public ProceduralWorldSaveData proceduralWorld = new();

        public EnvironmentSaveData environment = new();

        public MapSaveData map = new();
        public CraftingSaveData crafting = new();
        public JobSystemSaveData jobs = new();
        public FactionSystemSaveData factions = new();
        public HouseOwnershipSaveData houseOwnership = new();

        /// <summary>Wanted stars and police-response state (WantedSaveProvider).</summary>
        public WantedSaveData wanted = new();

        /// <summary>Owned and seated cars plus entries a load could not apply (VehicleSaveProvider).</summary>
        public VehicleSaveData vehicles = new();

        /// <summary>PopulationSavePayload document: seed + world time + one delta per city. Empty when not booted.</summary>
        public string populationState = string.Empty;

        /// <summary>NpcSocialSavePayload document: schemaVersion + one entry per NPC the player has talked to.</summary>
        public string npcSocialState = string.Empty;
        public LandscapeSaveData landscape = new();

        /// <summary>PlayerStructureSaveProvider payload: base64 of the StructureTileStore bytes. Empty in old saves.</summary>
        public string playerStructures = string.Empty;

        /// <summary>FireSaveProvider payload: base64 of the versioned fire records. Empty in old saves.</summary>
        public string fireState = string.Empty;

        /// <summary>
        ///     HouseWallBreachSaveProvider payload: one line per breached house (stable key, plan source hash,
        ///     breached edge indices). Empty in old saves and when no house wall has been blown out.
        /// </summary>
        public string houseWallBreaches = string.Empty;

        /// <summary>FarmWorldSaveProvider payload. Null in old saves, which means no plots and no water state.</summary>
        public FarmWorldSaveData farm;

        /// <summary>Squad-wide ration policy (RationPolicy as int). An old save has no key, so it keeps Normal (1).</summary>
        public int rationPolicy = 1;

        /// <summary>Economy wallet ledger and transaction id counter. Empty on old saves.</summary>
        public string economyState = string.Empty;
    }
}
