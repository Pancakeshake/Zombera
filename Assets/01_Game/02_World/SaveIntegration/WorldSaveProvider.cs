using UnityEngine;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;
using Zombera.World.Population;
using Zombera.Environment;

namespace Zombera.Systems
{
    public sealed partial class WorldSaveProvider : MonoBehaviour, ICriticalSaveProvider
    {
        [SerializeField] private WorldManager worldManager;
        [SerializeField] private ChunkLoader chunkLoader;

        private WorldBuilderService _worldBuilderService;
        private bool _loggedMissingEnvironmentDay;
        private readonly System.Collections.Generic.List<string> _doorKeys = new(32);
        private readonly System.Collections.Generic.List<int> _doorIndices = new(32);

        public int Priority => 1000;

        public void OnSave(GameSaveData saveData)
        {
            EnsureReferences();
            PopulateChunkData(saveData);
            PopulateProceduralWorldData(saveData);
            PopulateEnvironmentData(saveData);
            PopulatePlayerHomeData(saveData);
        }

        public void OnLoad(GameSaveData saveData)
        {
            EnsureReferences();
            _loadedLootContainers = saveData.lootContainers;
            RestoreProceduralWorldData(saveData);
            RestoreEnvironmentData(saveData);
            RestorePlayerHomeData(saveData);
        }

        private void EnsureReferences()
        {
            if (worldManager == null) worldManager = Object.FindFirstObjectByType<WorldManager>();
            if (chunkLoader == null) chunkLoader = Object.FindFirstObjectByType<ChunkLoader>();
            if (_worldBuilderService == null)
                _worldBuilderService = ResolveWorldBuilderService();
        }

        private void PopulateChunkData(GameSaveData saveData)
        {
            if (chunkLoader == null) return;

            foreach (var entry in chunkLoader.LoadedChunks)
            {
                var chunk = entry.Value;
                if (chunk == null) continue;

                saveData.worldChunks.Add(new WorldChunkSaveData
                {
                    coordinates = chunk.Coordinates,
                    seed = chunk.Seed,
                    regionId = chunk.RegionId
                });
            }
        }

        private void PopulateProceduralWorldData(GameSaveData saveData)
        {
            saveData.proceduralWorld ??= new ProceduralWorldSaveData();
            saveData.proceduralWorld.outbreakStartDay = OutbreakGate.OutbreakStartDay;

            if (worldManager == null) worldManager = Object.FindFirstObjectByType<WorldManager>();

            if (worldManager is not { UseProceduralStreamingWorld: true } || !ProceduralWorldSession.IsActive)
            {
                saveData.proceduralWorld.hasData = false;
                return;
            }

            if (chunkLoader != null)
            {
                foreach (var entry in chunkLoader.LoadedChunks)
                {
                    var chunk = entry.Value;
                    if (chunk is { IsDirty: true })
                        StreamedWorldChunkState.CaptureChunkState(chunk, "autosave_loaded");
                }
            }

            var data = saveData.proceduralWorld;
            data.hasData = true;
            data.worldSeed = ProceduralWorldSession.WorldSeed;
            data.graphVersion = ProceduralWorldSession.GraphVersion ?? string.Empty;
            data.formatVersion = 3;
            data.mapSizeTier = ProceduralWorldSession.MapSizeTier;
            data.tilesPerSide = ProceduralWorldSession.TilesPerSide;
            data.originTileX = ProceduralWorldSession.OriginTileX;
            data.originTileZ = ProceduralWorldSession.OriginTileZ;
            data.profileVersion = ProceduralWorldSession.ProfileVersion;
            data.planFingerprint = ProceduralWorldSession.PlanFingerprint;
            StreamedWorldChunkState.MergeIntoSave(saveData);
            PopulateWorldStatePayload(data);
        }

        private void PopulateWorldStatePayload(ProceduralWorldSaveData data)
        {
            data.worldState = new WorldStatePayloadSaveData();
            if (!ProceduralWorldSession.IsFirstPartySession())
                return;

            var stateManager = _worldBuilderService != null ? _worldBuilderService.StateManager : null;
            if (stateManager != null && stateManager.Availability == WorldStateAvailability.LegacyNoWorldState)
                return;
            if (stateManager == null || !stateManager.HasState)
                throw new System.InvalidOperationException("First-party procedural session has no authoritative WorldState to save.");

            var state = stateManager.CaptureCanonicalCopy();
            var payload = WorldStatePayloadCodec.Encode(state);
            var header = state.header ?? new WorldStateHeader();

            data.worldState.hasData = true;
            data.worldState.schemaVersion = payload.schemaVersion;
            data.worldState.canonicalFormatVersion = payload.canonicalFormatVersion;
            data.worldState.idAlgorithmVersion = WorldStateSchema.IdAlgorithmVersion;
            data.worldState.canonicalHash = payload.hashSha256;
            data.worldState.uncompressedByteCount = payload.uncompressedByteCount;
            data.worldState.compressedByteCount = payload.compressedByteCount;
            data.worldState.worldSeed = header.worldSeed;
            data.worldState.profileVersion = header.profileVersion;
            data.worldState.graphVersion = ProceduralWorldSession.FirstPartyGraphVersion;
            data.worldState.profileFingerprint = header.profileFingerprint ?? string.Empty;
            data.worldState.planFingerprint = header.planFingerprint ?? string.Empty;
            data.worldState.payloadBase64 = payload.payloadBase64;
        }

        private void PopulateEnvironmentData(GameSaveData saveData)
        {
            saveData.environment ??= new EnvironmentSaveData();
            var dayNight = Object.FindFirstObjectByType<DayNightController>();
            var env = saveData.environment;
            if (dayNight != null)
            {
                env.hour = dayNight.CurrentHour;
                env.dayNumber = dayNight.DayNumber;
                saveData.metadata.dayNumber = dayNight.DayNumber;
            }
            else
            {
                saveData.metadata.dayNumber = 1;
            }

            var weather = Object.FindFirstObjectByType<WorldWeatherDirector>();
            if (weather == null) return;

            var snapshot = weather.CaptureSnapshot();
            env.weatherId = snapshot.WeatherId ?? env.weatherId;
            env.transitionProgress = snapshot.TransitionProgress;
            env.weatherRngState = snapshot.RngState;
            env.weatherRngStream = snapshot.RngStream;
            env.hoursUntilNextChange = snapshot.HoursUntilNextChange;
            env.environmentProfileVersion = snapshot.ProfileVersion;
        }

        private void PopulatePlayerHomeData(GameSaveData saveData)
        {
            var data = saveData.houseOwnership ??= new HouseOwnershipSaveData();
            data.version = HouseOwnershipSaveData.CurrentVersion;
            data.playerHomeKey = HouseRegistry.TryGetPlayerHomeKey(out var key) ? key : string.Empty;
            data.migratedFrom = _migratedFrom;
            data.migratedAt = _migratedAt;
            PopulateDoorData(data);
            PopulateBarricadeData(data);
        }

        private void PopulateDoorData(HouseOwnershipSaveData data)
        {
            data.doors ??= new System.Collections.Generic.List<HouseDoorSaveEntry>();
            data.doors.Clear();
            _doorKeys.Clear();
            _doorIndices.Clear();
            HouseRegistry.CopyOpenDoors(_doorKeys, _doorIndices);

            for (var i = 0; i < _doorKeys.Count; i++)
            {
                data.doors.Add(new HouseDoorSaveEntry
                {
                    houseKey = _doorKeys[i],
                    doorIndex = _doorIndices[i],
                    open = true,
                });
            }
        }

        private void PopulateBarricadeData(HouseOwnershipSaveData data)
        {
            data.barricades ??= new System.Collections.Generic.List<HouseDoorSaveEntry>();
            data.barricades.Clear();
            _doorKeys.Clear();
            _doorIndices.Clear();
            HouseRegistry.CopyBarricadedDoors(_doorKeys, _doorIndices);

            for (var i = 0; i < _doorKeys.Count; i++)
            {
                data.barricades.Add(new HouseDoorSaveEntry
                {
                    houseKey = _doorKeys[i],
                    doorIndex = _doorIndices[i],
                });
            }
        }

        /// <summary>Queues saved doors by stable key; each applies when its house registers or its chunk binds.</summary>
        private void RestoreDoorData(GameSaveData saveData)
        {
            var data = saveData.houseOwnership;
            if (data == null || data.doors == null || data.doors.Count == 0) return;

            var applied = 0;
            for (var i = 0; i < data.doors.Count; i++)
            {
                var entry = data.doors[i];
                if (entry == null || string.IsNullOrEmpty(entry.houseKey) || entry.doorIndex < 0) continue;

                HouseRegistry.SetPendingDoorState(entry.houseKey, entry.doorIndex, entry.open);
                applied++;
            }

            Debug.Log("[WorldSaveProvider] pending doors=" + applied, this);
        }

        /// <summary>Queues saved barricades by stable key; v2 saves have no list, so nothing is queued.</summary>
        private void RestoreBarricadeData(HouseOwnershipSaveData data)
        {
            if (data?.barricades == null || data.barricades.Count == 0) return;

            var applied = 0;
            for (var i = 0; i < data.barricades.Count; i++)
            {
                var entry = data.barricades[i];
                if (entry == null || string.IsNullOrEmpty(entry.houseKey) || entry.doorIndex < 0) continue;

                HouseRegistry.SetPendingDoorBarricade(entry.houseKey, entry.doorIndex, true);
                applied++;
            }

            Debug.Log("[WorldSaveProvider] pending barricades=" + applied, this);
        }

        /// <summary>Queues the saved home; the owner applies when that house streams in. Old saves have no key.</summary>
        private void RestorePlayerHomeData(GameSaveData saveData)
        {
            var data = saveData.houseOwnership;
            _loadedHouseOwnership = data;
            if (data != null)
            {
                _migratedFrom = data.migratedFrom ?? string.Empty;
                _migratedAt = data.migratedAt ?? string.Empty;
            }

            RestoreDoorData(saveData);
            RestoreBarricadeData(data);
            if (data == null || !data.TryGetPlayerHomeKey(out var key)) return;

            HouseRegistry.SetPendingPlayerHome(key);
            Debug.Log("[WorldSaveProvider] pending player home key=" + key, this);
            if (HomeKeyMigrationRules.IsLegacyFormat(key)) StartHomeKeyMigration(key);
        }

        private void RestoreProceduralWorldData(GameSaveData saveData)
        {
            if (saveData.proceduralWorld is not { hasData: true }) return;
            if (worldManager == null) worldManager = Object.FindFirstObjectByType<WorldManager>();
            if (worldManager == null && saveData.proceduralWorld.worldState is { hasData: true })
                throw new System.InvalidOperationException("WorldManager is required to restore procedural world data.");
            if (worldManager == null)
                return;
            worldManager.ApplyLoadedProceduralWorld(saveData.proceduralWorld);
        }

        private WorldBuilderService ResolveWorldBuilderService()
        {
            if (worldManager != null && worldManager.WorldGenerationBackend is WorldBuilderService service)
                return service;
            return Object.FindFirstObjectByType<WorldBuilderService>(FindObjectsInactive.Include);
        }

        private void RestoreEnvironmentData(GameSaveData saveData)
        {
            if (saveData.environment == null)
            {
                RestoreDayNumberFromMetadata(saveData);
                return;
            }

            var weather = Object.FindFirstObjectByType<WorldWeatherDirector>();
            weather?.RestoreFromSave(saveData.environment);

            var dayNight = Object.FindFirstObjectByType<DayNightController>();
            if (dayNight == null) return;
            dayNight.SetDayNumber(saveData.environment.dayNumber);
            dayNight.SetHour(saveData.environment.hour);

            // The loaded (day, hour) must be the LAST write, after the weather backend's own restore.
            dayNight.ForceEnviroResync();
        }

        /// <summary>
        ///     Restores the day from <c>metadata.dayNumber</c> when a save has no environment block.
        /// </summary>
        /// <remarks>
        ///     <c>SaveManager.PopulateMetadata</c> always writes the day into the metadata, so an absent or
        ///     legacy environment payload no longer loads the slot dormant on day 1. Logged once because every
        ///     load of such a slot would otherwise repeat the same warning.
        /// </remarks>
        private void RestoreDayNumberFromMetadata(GameSaveData saveData)
        {
            var dayNight = Object.FindFirstObjectByType<DayNightController>();
            if (dayNight == null) return;

            if (!_loggedMissingEnvironmentDay)
            {
                _loggedMissingEnvironmentDay = true;
                Debug.LogWarning(
                    "[WorldSaveProvider] Save has no environment block; restoring day " +
                    saveData.metadata.dayNumber + " from metadata.dayNumber. The saved hour is unavailable, " +
                    "so the clock keeps its current hour.", this);
            }

            dayNight.SetDayNumber(saveData.metadata.dayNumber);
        }
    }
}
