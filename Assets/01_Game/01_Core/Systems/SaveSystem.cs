#region

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Zombera.Systems;

#endregion

namespace Zombera.Core
{
    /// <summary>
    ///     Serializes and restores reconstruction data for player, squad, world, and simulation objects.
    /// </summary>
    public sealed partial class SaveSystem : MonoBehaviour, IGameSystem
    {
        [SerializeField] private string saveFolderName = "Saves";

        private readonly Dictionary<string, GameSaveData> _saveSlots = new();
        // Saves the player made that have not reached disk yet. _saveSlots is only a read cache.
        private readonly Dictionary<string, GameSaveData> _unwrittenSlots = new();
        private readonly Dictionary<string, Task> _activeSlotWrites = new();
        private readonly object _writeLock = new();
        private readonly object _indexLock = new();
        private string _persistentDataPath;

        private string CurrentSlotId { get; set; }
        public event Action SaveListChanged;

        /// <summary>Raised on every live instance when a slot is deleted or renamed away, whichever instance did it.</summary>
        public event Action<string> SlotRemoved;

        public bool IsInitialized { get; private set; }

        public bool IsSaving(string slotId)
        {
            if (string.IsNullOrEmpty(slotId)) return false;
            lock (_writeLock)
            {
                return _activeSlotWrites.TryGetValue(slotId, out var task) && !task.IsCompleted;
            }
        }

        public void Initialize()
        {
            if (string.IsNullOrWhiteSpace(_persistentDataPath))
                _persistentDataPath = Application.persistentDataPath;

            IsInitialized = true;
            RegisterLiveInstance();
            EnsureSaveFolderExists();
            LoadMetadataIndex();
        }

        public void Shutdown()
        {
            IsInitialized = false;

            Task[] activeTasks;
            lock (_writeLock)
            {
                activeTasks = _activeSlotWrites.Values.ToArray();
            }

            if (activeTasks.Length > 0)
            {
                Debug.Log($"[SaveSystem] Waiting for {activeTasks.Length} active writes to complete during shutdown...");
                Task.WaitAll(activeTasks);
            }

            FlushPendingWrites();
            UnregisterLiveInstance();
        }

        private void OnDestroy()
        {
            UnregisterLiveInstance();
        }

        public void LoadGame(string slotId)
        {
            CurrentSlotId = slotId;

            if (!TryLoadGameData(slotId, out var saveData))
                saveData = ReadSaveFromDisk(slotId) ?? BuildSaveData();

            ApplySaveData(saveData);
        }

        public void ApplySaveData(GameSaveData saveData)
        {
            ApplySaveData(CurrentSlotId, saveData);
        }

        public void ApplySaveData(string slotId, GameSaveData saveData)
        {
            // SaveManager handles pushing payloads to runtime managers.
            // SaveSystem caches the loaded data for downstream retrieval.
            if (saveData == null || string.IsNullOrWhiteSpace(slotId)) return;

            // A slot with no file was deleted or never saved; caching it would list a save that is not there.
            if (!SlotExistsOnDisk(slotId)) return;

            CurrentSlotId = slotId;
            var cloned = CloneSaveData(saveData);
            lock (_saveSlots)
            {
                _saveSlots[slotId] = cloned;
            }
        }
    }
}
