// Scope: saves every owned or dead horse and replaces them on load from RidingService's horse prefab.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Riding;
using Zombera.World.Riding;

namespace Zombera.Systems
{
    /// <summary>
    ///     World-scoped horse persistence. Mounting makes a horse owned; a dead horse is saved even when
    ///     it was never owned, and both states are restored. Load replaces the save-managed set, so a
    ///     double load cannot duplicate a horse.
    /// </summary>
    public sealed class HorseSaveProvider : MonoBehaviour, ISaveProvider, IHorseSaveRegistry
    {
        /// <summary>Below World (1000) and Player (100), above Zombie (50).</summary>
        private const int ProviderPriority = 60;

        private static bool _loggedMissingPrefab;

        private readonly List<HorseSaveData> _rows = new();
        private GameObject _prefab;

        public int Priority => ProviderPriority;

        /// <summary>True when the current save already contains this horse id; blocks a stray respawn.</summary>
        public static bool IsKnownId(string id) => HorseKnownIds.IsKnown(id);

        /// <summary>How many saved horse ids the current session knows (probe diagnostics).</summary>
        public static int KnownIdCount => HorseKnownIds.Count;

        /// <summary>Appends the saved horse ids to a caller-owned list.</summary>
        public static void CopyKnownIds(List<string> destination) => HorseKnownIds.CopyTo(destination);

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;

            _rows.Clear();
            for (var i = 0; i < RideableHorseRegistry.Count; i++)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse)) continue;
                if (!horse.Owned && !horse.IsDead) continue;

                _rows.Add(HorseSaveMapper.ToRow(horse.ToSaveState()));
            }

            // The save is authoritative for this session: every id it owns blocks its stray from coming back.
            HorseKnownIds.RestoreFromRows(_rows);

            saveData.horses ??= new List<HorseSaveData>();
            saveData.horses.Clear();
            saveData.horses.AddRange(_rows);
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null) return;

            // Restore the ids BEFORE any tile can spawn a stray, then cull any stray that beat the load.
            HorseKnownIds.RestoreFromRows(saveData.horses);
            var spawner = HorseStraySpawner.Instance;
            if (spawner != null) spawner.CullKnownStrays();

            var service = RidingService.Instance;
            _prefab = service != null ? service.HorsePrefab : null;
            if (_prefab == null)
            {
                LogMissingPrefabOnce();
                return;
            }

            HorseSaveMapper.Apply(saveData.horses, this);
        }

        public void DestroyOwnedHorses()
        {
            for (var i = RideableHorseRegistry.Count - 1; i >= 0; i--)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse)) continue;
                if (!horse.Owned && !horse.IsDead) continue;

                var service = RidingService.Instance;
                if (service != null && ReferenceEquals(service.SeatedHorse, horse)) service.TryExit(true);

                // Drop it from the registry now; Destroy is deferred to the end of the frame.
                RideableHorseRegistry.Unregister(horse);
                Destroy(horse.gameObject);
            }
        }

        public void Spawn(in HorseSaveState state)
        {
            if (_prefab == null) return;

            var instance = Instantiate(
                _prefab,
                new Vector3(state.X, state.Y, state.Z),
                Quaternion.Euler(0f, state.Yaw, 0f));

            var horse = instance.GetComponent<RideableHorse>();
            if (horse == null) horse = instance.GetComponentInChildren<RideableHorse>(true);
            if (horse == null)
            {
                Debug.LogWarning(
                    "[HorseSaveProvider] Horse prefab '" + _prefab.name +
                    "' has no RideableHorse; the saved row was skipped.",
                    this);
                Destroy(instance);
                return;
            }

            horse.RestoreFromSave(in state);
        }

        private void LogMissingPrefabOnce()
        {
            if (_loggedMissingPrefab) return;

            _loggedMissingPrefab = true;
            Debug.LogWarning(
                "[HorseSaveProvider] No horse prefab is assigned on RidingService; saved horses were skipped.",
                this);
        }
    }
}
